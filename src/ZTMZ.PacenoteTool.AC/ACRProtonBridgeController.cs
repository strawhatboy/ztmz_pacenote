using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

internal static class ACRProtonBridgeController
{
    private const string RelayFileName = "ZTMZ.Acr.ProtonRelay.exe";
    private const string BridgeFileName = "ACRFmodLivePacenoteBridge.dll";
    private const string ManifestFileName = "acr-live-bridge.manifest.json";
    private const string FmodStudioRelativePath = "Engine/Plugins/fmod/FMODStudio/Binaries/Win64/fmodstudio.dll";
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly object ProcessLock = new();
    private static Process? _relayProcess;

    public static ACRExperimentalBridgeStatus Inspect()
    {
        var bundle = GetBundlePaths();
        if (!File.Exists(bundle.RelayPath) || !File.Exists(bundle.BridgePath) || !File.Exists(bundle.ManifestPath))
        {
            return new ACRExperimentalBridgeStatus(false, false, false,
                ACRExperimentalBridgeStatusKind.BundleUnavailable);
        }

        var context = ACRProtonProcessLocator.Find();
        if (context is null)
        {
            return new ACRExperimentalBridgeStatus(true, false, false,
                ACRExperimentalBridgeStatusKind.GameNotRunning);
        }

        var relayStatus = ACRProtonBridgeRuntime.GetStatus();
        return relayStatus.Connected && relayStatus.Injected
            ? new ACRExperimentalBridgeStatus(true, true, true, ACRExperimentalBridgeStatusKind.AlreadyInjected)
            : new ACRExperimentalBridgeStatus(true, true, false, ACRExperimentalBridgeStatusKind.Ready);
    }

    public static async Task<ACRExperimentalBridgeResult> StartAsync(string? approvedBuild = null)
    {
        var endpoint = ACRProtonBridgeRuntime.GetEndpoint();
        if (endpoint is null)
        {
            return new ACRExperimentalBridgeResult(false,
                "The ACR Proton relay listener is not active. Wait until the game is detected, then try again.");
        }

        var existingStatus = ACRProtonBridgeRuntime.GetStatus();
        if (existingStatus.Connected && existingStatus.Injected)
        {
            return new ACRExperimentalBridgeResult(true, "The ACR Proton bridge is already connected.");
        }

        var context = ACRProtonProcessLocator.Find();
        if (context is null)
        {
            return new ACRExperimentalBridgeResult(false, "Assetto Corsa Rally is not running under Proton.");
        }
        if (string.IsNullOrWhiteSpace(context.ProtonPath) || !File.Exists(context.ProtonPath))
        {
            return new ACRExperimentalBridgeResult(false,
                "The Proton runner used by Assetto Corsa Rally could not be located from the running process.");
        }
        if (string.IsNullOrWhiteSpace(context.CompatDataPath) || !Directory.Exists(context.CompatDataPath))
        {
            return new ACRExperimentalBridgeResult(false,
                "The STEAM_COMPAT_DATA_PATH used by Assetto Corsa Rally could not be located.");
        }

        var bundle = GetBundlePaths();
        var compatibility = await ValidateCompatibilityAsync(context, bundle.ManifestPath).ConfigureAwait(false);
        if (compatibility.UnverifiedBuild is { } build && build != approvedBuild)
            return compatibility with { ConfirmAndRetry = () => StartAsync(build) };
        if (!compatibility.Succeeded && compatibility.UnverifiedBuild is null)
        {
            return compatibility;
        }

        try
        {
            lock (ProcessLock)
            {
                if (_relayProcess is { HasExited: false })
                {
                    return new ACRExperimentalBridgeResult(false,
                        "The ACR Proton relay is already starting. Wait a moment and refresh its status.");
                }
                _relayProcess?.Dispose();
                _relayProcess = StartRelay(context, bundle.RelayPath, endpoint, approvedBuild);
            }

            var timeoutAt = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < timeoutAt)
            {
                var status = ACRProtonBridgeRuntime.GetStatus();
                if (status.Connected && status.Injected)
                {
                    return new ACRExperimentalBridgeResult(true, "The ACR Proton bridge is connected and injected.");
                }

                Process? relay;
                lock (ProcessLock)
                {
                    relay = _relayProcess;
                }
                if (relay is { HasExited: true })
                {
                    return new ACRExperimentalBridgeResult(false,
                        $"The ACR Proton relay exited with code {relay.ExitCode}. {status.Detail}".Trim());
                }
                await Task.Delay(100).ConfigureAwait(false);
            }

            var finalStatus = ACRProtonBridgeRuntime.GetStatus();
            return new ACRExperimentalBridgeResult(false,
                string.IsNullOrWhiteSpace(finalStatus.Detail)
                    ? "The ACR Proton relay did not connect within 10 seconds."
                    : $"The ACR Proton relay did not become ready: {finalStatus.Detail}");
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Unable to launch the ACR Proton relay.");
            return new ACRExperimentalBridgeResult(false, $"Unable to launch the ACR Proton relay: {exception.Message}");
        }
    }

    private static Process StartRelay(
        ACRProtonProcessContext context,
        string relayPath,
        ACRProtonEndpoint endpoint,
        string? approvedBuild)
    {
        var payload = ProtonRelayPayload.Prepare(relayPath, context.Session.GameRoot, Path.GetDirectoryName(relayPath));
        try
        {
            var arguments = new List<string> { endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), endpoint.Token };
            if (approvedBuild is not null) arguments.Add(approvedBuild);
            var process = context.Session.Start(payload.RelayPath, arguments);
            // Keep staged DLLs beside the relay until its session has ended.
            process.Exited += (_, _) => payload.Dispose();
            process.EnableRaisingEvents = true;
            return process;
        }
        catch
        {
            payload.Dispose();
            throw;
        }
    }

    private static async Task<ACRExperimentalBridgeResult> ValidateCompatibilityAsync(
        ACRProtonProcessContext context,
        string manifestPath)
    {
        if (string.IsNullOrWhiteSpace(context.ExecutablePath) || !File.Exists(context.ExecutablePath))
        {
            return new ACRExperimentalBridgeResult(false,
                "The running ACR executable path could not be resolved to a Linux file path.");
        }

        ACRBridgeManifest? manifest;
        try
        {
            await using var stream = File.OpenRead(manifestPath);
            manifest = await JsonSerializer.DeserializeAsync<ACRBridgeManifest>(stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return new ACRExperimentalBridgeResult(false, $"Cannot read the ACR bridge manifest: {exception.Message}");
        }

        if (manifest is null || manifest.SchemaVersion != 1 ||
            string.IsNullOrWhiteSpace(manifest.AcrExecutableSha256) ||
            string.IsNullOrWhiteSpace(manifest.FmodStudioSha256))
        {
            return new ACRExperimentalBridgeResult(false, "The ACR bridge manifest is invalid.");
        }

        var executable = new FileInfo(context.ExecutablePath);
        var gameRoot = executable.Directory?.Parent?.Parent?.Parent?.FullName;
        var fmodPath = gameRoot is null
            ? string.Empty
            : Path.Combine(gameRoot, FmodStudioRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fmodPath))
        {
            return new ACRExperimentalBridgeResult(false,
                "ACR's FMOD Studio library was not found at the expected location.");
        }

        try
        {
            if (!await Task.Run(() => ACRBridgeCompatibility.HasRequiredExport(fmodPath)).ConfigureAwait(false))
                return new ACRExperimentalBridgeResult(false, ZTMZ.PacenoteTool.Base.I18NLoader.Instance["game.acr.experimental.interfaceMissing"]);
            var executableHash = CalculateSha256Async(context.ExecutablePath);
            var fmodHash = CalculateSha256Async(fmodPath);
            await Task.WhenAll(executableHash, fmodHash).ConfigureAwait(false);
            if (!string.Equals(await executableHash, manifest.AcrExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(await fmodHash, manifest.FmodStudioSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new ACRExperimentalBridgeResult(false,
                    ZTMZ.PacenoteTool.Base.I18NLoader.Instance["game.acr.experimental.unverifiedBuild"],
                    $"{await executableHash}:{await fmodHash}");
            }
        }
        catch (Exception exception)
        {
            return new ACRExperimentalBridgeResult(false, $"Cannot validate the running ACR build: {exception.Message}");
        }

        return new ACRExperimentalBridgeResult(true, string.Empty);
    }

    private static async Task<string> CalculateSha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false));
    }

    private static (string RelayPath, string BridgePath, string ManifestPath) GetBundlePaths()
    {
        var assemblyDirectory = Path.GetDirectoryName(typeof(ACRProtonBridgeController).Assembly.Location)
            ?? throw new InvalidOperationException("Cannot locate the ACR game provider directory.");
        var bridgeDirectory = Path.Combine(assemblyDirectory, "ACRExperimentalBridge");
        return (
            Path.Combine(assemblyDirectory, "ACRProton", RelayFileName),
            Path.Combine(bridgeDirectory, BridgeFileName),
            Path.Combine(bridgeDirectory, ManifestFileName));
    }

    private sealed class ACRBridgeManifest
    {
        public int SchemaVersion { get; init; }
        public string AcrExecutableSha256 { get; init; } = string.Empty;
        public string FmodStudioSha256 { get; init; } = string.Empty;
    }
}

internal sealed record ACRProtonProcessContext(ProtonGameProcess Session, string ExecutablePath)
{
    public int ProcessId => Session.ProcessId;
    public string ProtonPath => Session.Proton;
    public string CompatDataPath => Session.CompatData;
}

internal static class ACRProtonProcessLocator
{
    private static readonly ProtonGameIdentity Game = new("acr", "acr", 3917090);

    public static ACRProtonProcessContext? Find(string procRoot = "/proc")
    {
        if (!Directory.Exists(procRoot)) return null;
        var session = ProtonGameProcess.Find(procRoot, Game);
        if (session is null) return null;
        try
        {
            var arguments = File.ReadAllText(Path.Combine(procRoot, session.ProcessId.ToString(), "cmdline"))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries);
            return new(session, FindAcrExecutable(arguments, session.Environment));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string FindAcrExecutable(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment)
    {
        foreach (var argument in arguments.Where(Game.MatchesExecutable))
        {
            var direct = ConvertWinePath(argument);
            if (File.Exists(direct))
            {
                return Path.GetFullPath(direct);
            }
        }

        if (environment.TryGetValue("STEAM_COMPAT_INSTALL_PATH", out var installPath))
        {
            // Steam depots can use lowercase "acr" on a case-sensitive disk;
            // the Windows command line may also refer to Steam's S: drive.
            var candidate = installPath;
            foreach (var component in new[] { "acr", "Binaries", "Win64", "acr.exe" })
            {
                if (!Directory.Exists(candidate)) return string.Empty;
                candidate = Directory.EnumerateFileSystemEntries(candidate)
                    .FirstOrDefault(path => string.Equals(Path.GetFileName(path), component, StringComparison.OrdinalIgnoreCase));
                if (candidate is null) return string.Empty;
            }
            if (File.Exists(candidate)) return candidate;
        }
        return string.Empty;
    }

    private static string ConvertWinePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.StartsWith("Z:/", StringComparison.OrdinalIgnoreCase)
            ? normalized[2..]
            : path;
    }
}
