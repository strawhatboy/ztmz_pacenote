using System.Diagnostics;

namespace ZTMZ.PacenoteTool.KT;

internal sealed record Wrc7ProtonProcess(string Proton, string CompatData, IReadOnlyDictionary<string, string> Environment)
{
    public static Wrc7ProtonProcess? Find(string procRoot = "/proc")
    {
        foreach (var directory in Directory.EnumerateDirectories(procRoot))
        {
            if (!int.TryParse(Path.GetFileName(directory), out _)) continue;
            try
            {
                var arguments = ReadArguments(Path.Combine(directory, "cmdline"));
                var name = File.ReadAllText(Path.Combine(directory, "comm")).Trim();
                if (!IsGame(name) && !arguments.Any(IsGame)) continue;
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
                if (proton is not null) return new(proton, compatData, environment);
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

    public Process Start(string relay, int port, string token)
    {
        var info = new ProcessStartInfo(Proton) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(relay)!, RedirectStandardError = true, RedirectStandardOutput = true };
        info.ArgumentList.Add("run");
        info.ArgumentList.Add(relay);
        info.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.ArgumentList.Add(token);
        foreach (var pair in Environment)
            if (pair.Key.StartsWith("STEAM_COMPAT_") || pair.Key.StartsWith("PROTON_") || pair.Key.StartsWith("WINE") ||
                pair.Key.StartsWith("DXVK_") || pair.Key.StartsWith("VKD3D_")) info.Environment[pair.Key] = pair.Value;
        info.Environment["STEAM_COMPAT_DATA_PATH"] = CompatData;
        info.Environment["STEAM_COMPAT_APP_ID"] = "621830";
        info.Environment["SteamAppId"] = "621830";
        info.Environment["SteamGameId"] = "621830";
        // AppImage/native .NET settings must not leak into the Windows runtime.
        info.Environment.Remove("DOTNET_ROOT");
        info.Environment.Remove("LD_LIBRARY_PATH");
        var process = Process.Start(info) ?? throw new IOException("Unable to start WRC7 Proton relay.");
        var logger = NLog.LogManager.GetCurrentClassLogger();
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Debug("WRC7 relay: {0}", e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) logger.Warn("WRC7 relay: {0}", e.Data); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
        return process;
    }
}
