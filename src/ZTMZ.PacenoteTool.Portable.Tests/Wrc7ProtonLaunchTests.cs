using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Wrc7ProtonLaunchTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ztmz-wrc7-launch-test-").FullName;

    [Fact]
    public void DiscoveryWaitsForActualGameAndFollowsProtonVersionOnNextLaunch()
    {
        var proc = Path.Combine(root, "proc");
        Directory.CreateDirectory(Path.Combine(proc, "41"));
        Directory.CreateDirectory(Path.Combine(proc, "42"));
        var prefix = Directory.CreateDirectory(Path.Combine(root, "prefix")).FullName;
        var first = CreateProton("Proton Experimental", "wine");
        var second = CreateProton("Proton Stable", "wine64");
        File.WriteAllText(Path.Combine(proc, "42", "cmdline"), $"python3\0{first}\0run\0WRC7.exe\0");
        File.WriteAllText(Path.Combine(proc, "42", "comm"), "python3");
        File.WriteAllText(Path.Combine(proc, "42", "status"), "PPid:\t41\n");
        File.WriteAllText(Path.Combine(proc, "42", "environ"), $"STEAM_COMPAT_DATA_PATH={prefix}\0SteamAppId=621830\0");
        File.WriteAllText(Path.Combine(proc, "41", "cmdline"), $"python3\0{first}\0run\0WRC7.exe\0");
        Assert.Null(ProtonGameProcess.Find(proc, KtProtonGame.Wrc7));
        File.WriteAllText(Path.Combine(proc, "42", "comm"), "WRC7.exe");
        File.WriteAllText(Path.Combine(proc, "42", "cmdline"), "Z:\\Games\\WRC7.exe\0");
        var found = ProtonGameProcess.Find(proc, KtProtonGame.Wrc7)!;
        Assert.Equal(first, found.Proton);
        Assert.Equal(42, found.ProcessId);
        File.WriteAllText(Path.Combine(proc, "41", "cmdline"), $"python3\0{second}\0run\0WRC7.exe\0");
        Assert.Equal(second, ProtonGameProcess.Find(proc, KtProtonGame.Wrc7)!.Proton);
        File.WriteAllText(Path.Combine(proc, "42", "environ"), $"STEAM_COMPAT_DATA_PATH={prefix}\0SteamAppId=3917090\0");
        Assert.Null(ProtonGameProcess.Find(proc, KtProtonGame.Wrc7));
    }

    [Theory]
    [InlineData("wine", true)]
    [InlineData("wine64", true)]
    [InlineData("wine", false)]
    public void UsesActiveWineAndRemovesInheritedProcessHandles(string loader, bool container)
    {
        if (!OperatingSystem.IsLinux()) return;
        var proc = Path.Combine(root, "proc");
        Directory.CreateDirectory(Path.Combine(proc, "42", "ns"));
        Directory.CreateDirectory(Path.Combine(proc, "self", "ns"));
        foreach (var ns in new[] { "mnt", "user" })
        {
            File.CreateSymbolicLink(Path.Combine(proc, "self", "ns", ns), ns + ":[1]");
            File.CreateSymbolicLink(Path.Combine(proc, "42", "ns", ns), ns + (container ? ":[2]" : ":[1]"));
        }
        var proton = CreateProton("Selected Proton", loader);
        var context = new ProtonGameProcess(proton, "/prefix", new Dictionary<string, string>
        {
            ["WINESERVERSOCKET"] = "33", ["WINELOADERNOEXEC"] = "1", ["WINEPREFIX"] = "/prefix/pfx",
            ["LD_PRELOAD"] = "/game/overlay.so"
        }, 42, proc) { Game = KtProtonGame.Wrc7 };
        var start = context.CreateStartInfo("/tmp/relay app.exe", 1234, "secret");
        Assert.DoesNotContain("run", start.ArgumentList);
        Assert.DoesNotContain("waitforexitandrun", start.ArgumentList);
        Assert.False(start.Environment.ContainsKey("WINESERVERSOCKET"));
        Assert.False(start.Environment.ContainsKey("WINELOADERNOEXEC"));
        Assert.False(start.Environment.ContainsKey("LD_PRELOAD"));
        if (container)
        {
            Assert.Equal("nsenter", start.FileName);
            Assert.Contains("--mount", start.ArgumentList);
            Assert.Contains("--env", start.ArgumentList);
            Assert.Contains("--preserve-credentials", start.ArgumentList);
            Assert.Contains("--unset=WINESERVERSOCKET", start.ArgumentList);
            Assert.Contains(Path.Combine(Path.GetDirectoryName(proton)!, "files/bin", loader), start.ArgumentList);
        }
        else
        {
            Assert.Equal(Path.Combine(Path.GetDirectoryName(proton)!, "files/bin", loader), start.FileName);
            Assert.Equal("/prefix/pfx", start.Environment["WINEPREFIX"]);
        }
        Assert.Equal(new[] { "/tmp/relay app.exe", "wrc7", "1234", "secret" }, start.ArgumentList.TakeLast(4));

        // The ACR reader relay has its own port/token command line, but must
        // join the same active Wine runtime as the managed game relays.
        var acr = (context with { Game = new("acr", "acr", 3917090) })
            .CreateStartInfo("/tmp/ZTMZ.Acr.ProtonRelay.exe", ["1234", "secret"]);
        Assert.Equal(start.FileName, acr.FileName);
        Assert.Equal(start.ArgumentList.SkipLast(4), acr.ArgumentList.SkipLast(3));
        Assert.Equal(new[] { "/tmp/ZTMZ.Acr.ProtonRelay.exe", "1234", "secret" }, acr.ArgumentList.TakeLast(3));
    }

    [Fact]
    public void HiddenAppPayloadIsStagedWithInjectorAndDependenciesAndCleanedUp()
    {
        if (!OperatingSystem.IsLinux()) return;
        var gameRoot = Directory.CreateDirectory(Path.Combine(root, "game-root")).FullName;
        // The container exposes its shared /tmp, but not the simulated app disk.
        var tmp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
        var exposed = Path.Combine(gameRoot, tmp.TrimStart(Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(exposed)!);
        Directory.CreateSymbolicLink(exposed, tmp);
        var source = Path.Combine(root, "app", "bridge");
        Directory.CreateDirectory(Path.Combine(source, "relay"));
        var relay = Path.Combine(source, "relay", "relay.exe");
        File.WriteAllText(relay, "relay");
        File.WriteAllText(Path.Combine(source, "relay", "dependency.dll"), "runtime");
        File.WriteAllText(Path.Combine(source, "injector.exe"), "injector");
        var hiddenRelay = "/proc/self/root" + relay;
        string staged;
        using (var payload = ProtonRelayPayload.Prepare(hiddenRelay, gameRoot))
        {
            staged = payload.RelayPath;
            Assert.NotEqual(hiddenRelay, staged);
            Assert.Equal("relay", File.ReadAllText(staged));
            Assert.Equal("runtime", File.ReadAllText(Path.Combine(Path.GetDirectoryName(staged)!, "dependency.dll")));
            Assert.Equal("injector", File.ReadAllText(Path.Combine(Path.GetDirectoryName(staged)!, "..", "injector.exe")));
        }
        Assert.False(File.Exists(staged));
        Assert.True(File.Exists(relay));
        using var visible = ProtonRelayPayload.Prepare(relay, "/");
        Assert.Equal(relay, visible.RelayPath);
    }

    private string CreateProton(string name, string loader)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(path, "files/bin"));
        File.WriteAllText(Path.Combine(path, "files/bin", loader), "");
        File.WriteAllText(Path.Combine(path, "proton"), "");
        return Path.Combine(path, "proton");

    }
    public void Dispose() => Directory.Delete(root, true);
}
