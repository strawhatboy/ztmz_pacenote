using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.AC;

internal sealed record ACRExperimentalBridgeStatus(
    bool BundleAvailable,
    bool GameRunning,
    bool AlreadyInjected,
    ACRExperimentalBridgeStatusKind Kind);

internal enum ACRExperimentalBridgeStatusKind
{
    BundleUnavailable,
    GameNotRunning,
    AlreadyInjected,
    Ready
}

internal sealed record ACRExperimentalBridgeResult(bool Succeeded, string Message,
    string? UnverifiedBuild = null, Func<Task<ACRExperimentalBridgeResult>>? ConfirmAndRetry = null);

internal static class ACRExperimentalBridgeController
{
    private const string BridgeDirectoryName = "ACRExperimentalBridge";
    private const string InjectorFileName = "ACRPacenoteTraceInjector.exe";
    private const string BridgeFileName = "ACRFmodLivePacenoteBridge.dll";
    private const string ManifestFileName = "acr-live-bridge.manifest.json";
    private const string FmodStudioRelativePath = "Engine\\Plugins\\fmod\\FMODStudio\\Binaries\\Win64\\fmodstudio.dll";
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static ACRExperimentalBridgeStatus Inspect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return ACRProtonBridgeController.Inspect();
        }

        var bundle = GetBundlePaths();
        if (!File.Exists(bundle.InjectorPath) || !File.Exists(bundle.BridgePath) || !File.Exists(bundle.ManifestPath))
        {
            return new ACRExperimentalBridgeStatus(false, false, false,
                ACRExperimentalBridgeStatusKind.BundleUnavailable);
        }

        using var process = FindRunningAcr();
        if (process is null)
        {
            return new ACRExperimentalBridgeStatus(true, false, false,
                ACRExperimentalBridgeStatusKind.GameNotRunning);
        }

        return IsBridgeLoaded(process)
            ? new ACRExperimentalBridgeStatus(true, true, true,
                ACRExperimentalBridgeStatusKind.AlreadyInjected)
            : new ACRExperimentalBridgeStatus(true, true, false,
                ACRExperimentalBridgeStatusKind.Ready);
    }

    public static string FormatStatus(ACRExperimentalBridgeStatus status)
    {
        var key = status.Kind switch
        {
            ACRExperimentalBridgeStatusKind.BundleUnavailable => "game.acr.experimental.statusBundleUnavailable",
            ACRExperimentalBridgeStatusKind.GameNotRunning => "game.acr.experimental.statusGameNotRunning",
            ACRExperimentalBridgeStatusKind.AlreadyInjected => "game.acr.experimental.statusInjected",
            _ => "game.acr.experimental.statusReady"
        };
        return I18NLoader.Instance[key];
    }

    public static async Task<ACRExperimentalBridgeResult> InjectAsync(string? approvedBuild = null, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return await ACRProtonBridgeController.StartAsync(approvedBuild);
        }

        var status = Inspect();
        if (status.AlreadyInjected)
        {
            return new ACRExperimentalBridgeResult(true, FormatStatus(status));
        }

        if (!status.BundleAvailable || !status.GameRunning)
        {
            return new ACRExperimentalBridgeResult(false, FormatStatus(status));
        }

        using var process = FindRunningAcr();
        if (process is null)
        {
            return new ACRExperimentalBridgeResult(false, "Assetto Corsa Rally is no longer running.");
        }

        var bundle = GetBundlePaths();
        var compatibility = await ValidateCompatibilityAsync(process, bundle.ManifestPath);
        if (compatibility.UnverifiedBuild is { } build && build != approvedBuild)
            return compatibility with { ConfirmAndRetry = () => InjectAsync(build) };
        if (!compatibility.Succeeded && compatibility.UnverifiedBuild is null)
        {
            return compatibility;
        }

        try
        {
            using var injector = Process.Start(new ProcessStartInfo
            {
                FileName = bundle.InjectorPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = bundle.DirectoryPath
            }.WithArguments(process.Id, bundle.BridgePath));

            if (injector is null)
            {
                return new ACRExperimentalBridgeResult(false, "Unable to start the internal bridge injector.");
            }

            var stdoutTask = injector.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = injector.StandardError.ReadToEndAsync(cancellationToken);
            try { await injector.WaitForExitAsync(cancellationToken); }
            finally
            {
                if (!injector.HasExited)
                    try { injector.Kill(); } catch (InvalidOperationException) { }
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (injector.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                return new ACRExperimentalBridgeResult(false,
                    $"Bridge injection failed (exit code {injector.ExitCode}): {detail.Trim()}");
            }

            return new ACRExperimentalBridgeResult(true,
                string.IsNullOrWhiteSpace(stdout) ? "Experimental bridge injected. Drive through a pacenote to test it." : stdout.Trim());
        }
        catch (Exception exception)
        {
            return new ACRExperimentalBridgeResult(false, $"Bridge injection failed: {exception.Message}");
        }
    }

    private static async Task<ACRExperimentalBridgeResult> ValidateCompatibilityAsync(Process process, string manifestPath)
    {
        ACRExperimentalBridgeManifest? manifest;
        try
        {
            await using var manifestStream = File.OpenRead(manifestPath);
            manifest = await JsonSerializer.DeserializeAsync<ACRExperimentalBridgeManifest>(manifestStream, ManifestJsonOptions);
        }
        catch (Exception exception)
        {
            return new ACRExperimentalBridgeResult(false, $"Cannot read the internal bridge manifest: {exception.Message}");
        }

        var executablePath = TryGetExecutablePath(process);
        if (manifest is null || string.IsNullOrWhiteSpace(executablePath) ||
            manifest.SchemaVersion != 1 || string.IsNullOrWhiteSpace(manifest.AcrExecutableSha256) ||
            string.IsNullOrWhiteSpace(manifest.FmodStudioSha256))
        {
            return new ACRExperimentalBridgeResult(false, "The internal bridge manifest is invalid or the ACR executable cannot be inspected.");
        }

        var gameRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executablePath)!, "..", "..", ".."));
        var fmodPath = Path.Combine(gameRoot, FmodStudioRelativePath);
        if (!File.Exists(fmodPath))
        {
            return new ACRExperimentalBridgeResult(false, "ACR's FMOD Studio library was not found at the expected location.");
        }

        try
        {
            if (!await Task.Run(() => ACRBridgeCompatibility.HasRequiredExport(fmodPath)))
                return new ACRExperimentalBridgeResult(false, I18NLoader.Instance["game.acr.experimental.interfaceMissing"]);
            var executableHashTask = CalculateSha256Async(executablePath);
            var fmodHashTask = CalculateSha256Async(fmodPath);
            await Task.WhenAll(executableHashTask, fmodHashTask);
            if (!string.Equals(await executableHashTask, manifest.AcrExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(await fmodHashTask, manifest.FmodStudioSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new ACRExperimentalBridgeResult(false,
                    I18NLoader.Instance["game.acr.experimental.unverifiedBuild"],
                    $"{await executableHashTask}:{await fmodHashTask}");
            }
        }
        catch (Exception exception)
        {
            return new ACRExperimentalBridgeResult(false, $"Cannot validate the running ACR build: {exception.Message}");
        }

        return new ACRExperimentalBridgeResult(true, string.Empty);
    }

    private static Task<string> CalculateSha256Async(string path) => Task.Run(() =>
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    });

    private static Process? FindRunningAcr()
    {
        var processes = Process.GetProcessesByName("acr");
        if (processes.Length == 1) return processes[0];
        foreach (var process in processes) process.Dispose();
        return null;
    }

    private static bool IsBridgeLoaded(Process process)
    {
        try
        {
            return process.Modules.Cast<ProcessModule>().Any(module =>
                string.Equals(Path.GetFileName(module.FileName), BridgeFileName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static string? TryGetExecutablePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static (string DirectoryPath, string InjectorPath, string BridgePath, string ManifestPath) GetBundlePaths()
    {
        var assemblyDirectory = Path.GetDirectoryName(typeof(ACRExperimentalBridgeController).Assembly.Location)
            ?? throw new InvalidOperationException("Cannot locate the ACR game provider directory.");
        var directoryPath = Path.Combine(assemblyDirectory, BridgeDirectoryName);
        return (directoryPath,
            Path.Combine(directoryPath, InjectorFileName),
            Path.Combine(directoryPath, BridgeFileName),
            Path.Combine(directoryPath, ManifestFileName));
    }

    private sealed class ACRExperimentalBridgeManifest
    {
        public int SchemaVersion { get; init; }
        public string AcrExecutableSha256 { get; init; } = string.Empty;
        public string FmodStudioSha256 { get; init; } = string.Empty;
    }
}

internal static class ProcessStartInfoExtensions
{
    public static ProcessStartInfo WithArguments(this ProcessStartInfo startInfo, int processId, string bridgePath)
    {
        startInfo.ArgumentList.Add(processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(bridgePath);
        return startInfo;
    }
}
