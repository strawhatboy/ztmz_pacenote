#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;

namespace ZTMZ.PacenoteTool.Base.Game;

public sealed record ProtonGameProcess(string Proton, string CompatData, IReadOnlyDictionary<string, string> Environment, int ProcessId, string ProcRoot = "/proc")
{
    public required ProtonGameIdentity Game { get; init; }

    public static ProtonGameProcess? Find(string procRoot = "/proc", ProtonGameIdentity? game = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        foreach (var directory in Directory.EnumerateDirectories(procRoot))
        {
            if (!int.TryParse(Path.GetFileName(directory), out var processId)) continue;
            try
            {
                var arguments = ReadArguments(Path.Combine(directory, "cmdline"));
                var name = File.ReadAllText(Path.Combine(directory, "comm")).Trim();
                // Games can rename their main thread (WRCG uses "Kt-Main" during
                // a stage), which also changes /proc/PID/comm. Wine retains the
                // executable in argv[0]. Do not match later launcher arguments.
                if (!game.MatchesExecutable(name) &&
                    !(arguments.Length > 0 && game.MatchesExecutable(arguments[0]))) continue;
                var environment = ReadArguments(Path.Combine(directory, "environ"))
                    .Select(value => value.Split('=', 2)).Where(parts => parts.Length == 2)
                    .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
                // Reject another Steam game's process even if its name matches.
                if (new[] { "STEAM_COMPAT_APP_ID", "SteamAppId", "SteamGameId" }.Any(key =>
                    environment.TryGetValue(key, out var id) && id.Length > 0 && id != game.SteamId.ToString(System.Globalization.CultureInfo.InvariantCulture))) continue;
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
                if (proton is not null) return new(proton, compatData, environment, processId, procRoot) { Game = game };
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    private static bool IsProton(string path) => Path.IsPathRooted(path) && Path.GetFileName(path) == "proton" && File.Exists(path);
    private static string[] ReadArguments(string path) => File.ReadAllText(path).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static readonly string[] ProcessLocalVariables =
    [
        "WINESERVERSOCKET", "WINELOADERNOEXEC", "WINEPRELOADRESERVE", "WINE_LD_PRELOAD",
        "LD_PRELOAD", "LD_AUDIT", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_X86"
    ];

    public string GameRoot => Path.Combine(ProcRoot, ProcessId.ToString(), "root");

    public ProtonRelayPayload PrepareRelay(string relay) => ProtonRelayPayload.Prepare(relay, GameRoot);

    public ProcessStartInfo CreateStartInfo(string relay, int port, string token)
        => CreateStartInfo(relay, [Game.Id, port.ToString(System.Globalization.CultureInfo.InvariantCulture), token]);

    public ProcessStartInfo CreateStartInfo(string relay, IReadOnlyList<string> arguments)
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
            if (target is null || current is null) throw new IOException("The game exited or its Steam runtime is inaccessible.");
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
            info.ArgumentList.Add("WINEDEBUG=-all");
            info.ArgumentList.Add(wine);
        }
        else
        {
            foreach (var pair in Environment) info.Environment[pair.Key] = pair.Value;
        }
        // Use the already-running Wine server. Running the Proton setup script
        // again can rewrite the prefix while Steam is still starting the game.
        info.ArgumentList.Add(relay);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        foreach (var name in ProcessLocalVariables) info.Environment.Remove(name);
        if (enterMount || enterUser) info.Environment.Remove("LD_LIBRARY_PATH");
        info.Environment["WINEDEBUG"] = "-all";
        return info;
    }

    public Process Start(string relay, int port, string token)
        => Start(relay, [Game.Id, port.ToString(System.Globalization.CultureInfo.InvariantCulture), token]);

    public Process Start(string relay, IReadOnlyList<string> arguments)
    {
        var info = CreateStartInfo(relay, arguments);
        var process = Process.Start(info) ?? throw new IOException("Unable to start Proton relay.");
        var logger = NLog.LogManager.GetCurrentClassLogger();
        logger.Info("Starting {0} relay for game PID {1} using {2} in prefix {3}.", Game.Executable, ProcessId, Proton, CompatData);
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Debug("{0} relay: {1}", Game.Executable, e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Warn("{0} relay: {1}", Game.Executable, e.Data); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }
}

public sealed class ProtonRelayPayload(string relayPath, string? temporaryDirectory = null) : IDisposable
{
    public string RelayPath { get; } = relayPath;

    public static ProtonRelayPayload Prepare(string relay, string gameRoot, string? bundleDirectory = null)
    {
        bool Visible(string path) => File.Exists(Path.Combine(gameRoot, path.TrimStart(Path.DirectorySeparatorChar)));
        if (Visible(relay)) return new(relay);

        // Steam exposes /tmp, but may not expose the disk containing the native
        // app. Keep the entire bridge together because the injector uses relative paths.
        var staging = Directory.CreateTempSubdirectory("ztmz-proton-relay-").FullName;
        try
        {
            var source = bundleDirectory ?? Directory.GetParent(Path.GetDirectoryName(relay)!)!.FullName;
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(staging, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var stagedRelay = Path.Combine(staging, Path.GetRelativePath(source, relay));
            if (!Visible(stagedRelay)) throw new IOException("Steam cannot access the Proton relay's temporary directory.");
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
