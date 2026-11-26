using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class WrcPakManagerTest
{
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    [Fact]
    public async Task InterruptedUpdateKeepsOldPakAndReusesVerifiedVolume()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            byte[] old = "old voice"u8.ToArray(), next = "updated voice"u8.ToArray();
            using var buffer = new MemoryStream();
            using (var encoder = new BrotliStream(buffer, CompressionLevel.Fastest, true)) encoder.Write(next);
            var encoded = buffer.ToArray();
            byte[][] parts = [encoded[..3], encoded[3..]];
            var handler = new PartsHandler(parts);
            using var client = new HttpClient(handler);
            var manager = new WrcPakManager(() => root.FullName, () => Path.Combine(root.FullName, "cache"), client);
            var game = new WRC();
            var volumes = parts.Select((bytes, i) => new PakVolume(new Uri("https://example.test/" + i),
                bytes.Length, Hash(bytes))).ToArray();
            var previous = new PreviousPak("old_P.pak", Hash(old));
            var mod = new GameModDefinition("voice", new Dictionary<string,string>(), new Dictionary<string,string>(),
                "test", "2", volumes[0].Url, volumes[0].Url, Hash(next), "",
                Pak: new("new_P.pak", next.Length, volumes, [previous], []));
            string oldPath = Path.Combine(root.FullName, previous.FileName);
            string newPath = Path.Combine(root.FullName, mod.Pak!.FileName);
            await File.WriteAllBytesAsync(oldPath, old);
            Task<GameModOperationResult> Run(GameModActionKind action) =>
                manager.ExecuteActionAsync(mod, [mod], action, game, null, default);
            Assert.Equal(GameModInstallState.UpdateAvailable, (await manager.GetStatusAsync(mod, [mod], game, default)).State);
            Assert.False((await Run(GameModActionKind.Update)).Succeeded);
            Assert.Equal(old, await File.ReadAllBytesAsync(oldPath));
            Assert.False(File.Exists(newPath));
            handler.FailSecond = false;
            Assert.True((await Run(GameModActionKind.Update)).Succeeded);
            Assert.Equal(1, handler.FirstRequests);
            Assert.False(File.Exists(oldPath));
            Assert.Equal(next, await File.ReadAllBytesAsync(newPath));
            game.IsRunning = true;
            Assert.False((await Run(GameModActionKind.Uninstall)).Succeeded);
            game.IsRunning = false;
            await File.WriteAllBytesAsync(newPath, old);
            Assert.False((await Run(GameModActionKind.Uninstall)).Succeeded);
            Assert.Equal(old, await File.ReadAllBytesAsync(newPath));
            await File.WriteAllBytesAsync(newPath, next);
            Assert.True((await Run(GameModActionKind.Uninstall)).Succeeded);
            Assert.True((await Run(GameModActionKind.Install)).Succeeded);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void LaunchOptionKeepsOtherAccountsAppsAndExistingArguments()
    {
        const string config = """ "Apps" { "1" { "LaunchOptions" "-fileopenlog" } "1849250" { "LaunchOptions" "mangohud %command% -dx11" } } """;
        var updated = WrcSteamSetup.WithLaunchOption(config);
        Assert.Equal(config.Replace("-dx11", "-dx11 -fileopenlog"), updated);
        Assert.Equal(updated, WrcSteamSetup.WithLaunchOption(updated!));
        Assert.Null(WrcSteamSetup.WithLaunchOption(config.Replace("1849250", "2")));
    }

    private sealed class PartsHandler(byte[][] parts) : HttpMessageHandler
    {
        public bool FailSecond { get; set; } = true;
        public int FirstRequests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var part = int.Parse(request.RequestUri!.Segments.Last());
            if (part == 0) FirstRequests++;
            return Task.FromResult(new HttpResponseMessage(part == 1 && FailSecond ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(parts[part])
            });
        }
    }
}
