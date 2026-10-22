using System.Diagnostics;

namespace ZTMZ.PacenoteTool.KT;

internal sealed record Wrc7ProtonProcess(string Proton, string CompatData, IReadOnlyDictionary<string, string> Environment, int ProcessId, string ProcRoot = "/proc")
{
    public static Wrc7ProtonProcess? Find(string procRoot = "/proc")
    {
        foreach (var directory in Directory.EnumerateDirectories(procRoot))
        {
            if (!int.TryParse(Path.GetFileName(directory), out var processId)) continue;
            try
            {
                var arguments = ReadArguments(Path.Combine(directory, "cmdline"));
                var name = File.ReadAllText(Path.Combine(directory, "comm")).Trim();
                // Launchers also contain WRC7.exe in their arguments. Wait for the actual
                // Wine game process before joining its runtime or offering injection.
                if (!IsGame(name)) continue;
                var environment = ReadArguments(Path.Combine(directory, "environ"))
                    .Select(value => value.Split('=', 2)).Where(parts => parts.Length == 2)
                    .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
                // Reject another Steam game's process even if its name matches.
                if (new[] { "STEAM_COMPAT_APP_ID", "SteamAppId", "SteamGameId" }.Any(key =>
                    environment.TryGetValue(key, out var id) && id.Length > 0 && id != "621830")) continue;
                if (!environment.TryGetValue("STEAM_COMPAT_DATA_PATH", out var compatData) || !Directory.Exists(compatData)) continue;
                var proton = arguments.FirstOrDefault(IsProton);
                if (proton is null && environment.TryGetValue("STEAM_COMPAT_TOOL_PATHS", out var paths))
                    proton = paths.Split(':').Select(path => Path.Combine(path, "proton")).FirstOrDefault(IsProton);
                var parent = directory;
                for (var depth = 0; proton is null && depth < 12; depth++)
                {
                    var parentLine = File.ReadLines(Path.Combine(parent, "status")).FirstOrDefault(line => line.StartsWith("PPid:"));
                    if (parentLine is null || !int.TryParse(parentLine[5..].Trim(), out var pid) || pid <= 0) break;
                    parent = Path.Combine(procRoot, pid.ToString());
                    proton = ReadArguments(Path.Combine(parent, "cmdline")).FirstOrDefault(IsProton);
                }
                if (proton is not null) return new(proton, compatData, environment, processId, procRoot);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static bool IsGame(string value) => Path.GetFileName(value.Replace('\\', '/')) is var leaf &&
        (leaf.Equals("WRC7.exe", StringComparison.OrdinalIgnoreCase) || leaf.Equals("WRC7", StringComparison.OrdinalIgnoreCase));
    private static bool IsProton(string path) => Path.IsPathRooted(path) && Path.GetFileName(path) == "proton" && File.Exists(path);
    private static string[] ReadArguments(string path) => File.ReadAllText(path).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static readonly string[] ProcessLocalVariables =
    [
        "WINESERVERSOCKET", "WINELOADERNOEXEC", "WINEPRELOADRESERVE", "WINE_LD_PRELOAD",
        "LD_PRELOAD", "LD_AUDIT", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_X86"
    ];

    internal string GameRoot => Path.Combine(ProcRoot, ProcessId.ToString(), "root");

    internal Wrc7RelayPayload PrepareRelay(string relay) => Wrc7RelayPayload.Prepare(relay, GameRoot);

    internal ProcessStartInfo CreateStartInfo(string relay, int port, string token)
    {
        var protonDirectory = Path.GetDirectoryName(Proton)!;
        var wine = new[] { "files/bin/wine64", "files/bin/wine", "dist/bin/wine64", "dist/bin/wine" }
            .Select(relative => Path.Combine(protonDirectory, relative))
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("The running game's Proton Wine loader is missing.");
        var gameDirectory = Path.Combine(ProcRoot, ProcessId.ToString());
        bool DifferentNamespace(string name)
        {
            var target = new FileInfo(Path.Combine(gameDirectory, "ns", name)).LinkTarget;
            var current = new FileInfo(Path.Combine(ProcRoot, "self", "ns", name)).LinkTarget;
            if (target is null || current is null) throw new IOException("WRC7 exited or its Steam runtime is inaccessible.");
            return target != current;
        }
        var enterMount = DifferentNamespace("mnt");
        var enterUser = DifferentNamespace("user");
        var info = new ProcessStartInfo(enterMount || enterUser ? "nsenter" : wine)
        {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(relay)!,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        if (enterMount || enterUser)
        {
            info.ArgumentList.Add("--target");
            info.ArgumentList.Add(ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (enterUser) info.ArgumentList.Add("--user");
            if (enterMount) info.ArgumentList.Add("--mount");
            info.ArgumentList.Add("--preserve-credentials");
            info.ArgumentList.Add("--root");
            info.ArgumentList.Add("--wd=" + info.WorkingDirectory);
            // Inherit runtime library paths only AFTER entering the game's container.
            info.ArgumentList.Add("--env");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add("/usr/bin/env");
            foreach (var name in ProcessLocalVariables) info.ArgumentList.Add("--unset=" + name);
            info.ArgumentList.Add(wine);
        }
        else
        {
            foreach (var pair in Environment) info.Environment[pair.Key] = pair.Value;
        }
        // Use the already-running Wine server. Running the Proton setup script
        // again can rewrite the prefix while Steam is still starting the game.
        info.ArgumentList.Add(relay);
        info.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.ArgumentList.Add(token);
        foreach (var name in ProcessLocalVariables) info.Environment.Remove(name);
        if (enterMount || enterUser) info.Environment.Remove("LD_LIBRARY_PATH");
        return info;
    }

    public Process Start(string relay, int port, string token)
    {
        var info = CreateStartInfo(relay, port, token);
        var process = Process.Start(info) ?? throw new IOException("Unable to start WRC7 Proton relay.");
        var logger = NLog.LogManager.GetCurrentClassLogger();
        logger.Info("Starting WRC7 relay for game PID {0} using {1} in prefix {2}.", ProcessId, Proton, CompatData);
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Debug("WRC7 relay: {0}", e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Warn("WRC7 relay: {0}", e.Data); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }
}

internal sealed class Wrc7RelayPayload(string relayPath, string? temporaryDirectory = null) : IDisposable
{
    public string RelayPath { get; } = relayPath;

    internal static Wrc7RelayPayload Prepare(string relay, string gameRoot)
    {
        bool Visible(string path) => File.Exists(Path.Combine(gameRoot, path.TrimStart(Path.DirectorySeparatorChar)));
        if (Visible(relay)) return new(relay);

        // Steam exposes /tmp, but may not expose the disk containing the native
        // app. Keep the entire bridge together because the injector uses relative paths.
        var staging = Directory.CreateTempSubdirectory("ztmz-wrc7-relay-").FullName;
        try
        {
            var source = Directory.GetParent(Path.GetDirectoryName(relay)!)!.FullName;
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(staging, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var stagedRelay = Path.Combine(staging, Path.GetRelativePath(source, relay));
            if (!Visible(stagedRelay)) throw new IOException("Steam cannot access the WRC7 relay's temporary directory.");
            return new(stagedRelay, staging);
        }
        catch { Directory.Delete(staging, true); throw; }
    }

    public void Dispose()
    {
        if (temporaryDirectory is null) return;
        try { Directory.Delete(temporaryDirectory, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
