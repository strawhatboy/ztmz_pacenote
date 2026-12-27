using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace ZTMZ.PacenoteTool.KT;

internal static class KtGameStartup
{
    public static bool CanOpen(KtProtonGame game, IReadOnlySet<string> modules, Func<bool> supportsVoice)
    {
        if (modules.Contains(game == KtProtonGame.Wrc7 ? "fmodstudio64.dll" : "fmodstudio.dll")) return true;
        // A telemetry-only edition does not need an audio component to start.
        return game != KtProtonGame.Generations && modules.Contains("physx64_s.dll") && !supportsVoice();
    }
}

// A missing physics component can still load after audio. Once it is present
// its compatibility is checked once, including a negative result.
internal sealed class KtPhysicsSource(Func<ulong?> resolve)
{
    private ulong? resolved;
    private long retryAfter;

    internal ulong Get(long now)
    {
        if (resolved.HasValue) return resolved.Value;
        if (now < retryAfter) return 0;
        retryAfter = now + 5000;
        try { resolved = resolve(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            NLog.LogManager.GetCurrentClassLogger().Debug(ex, "Optional KT physics data unavailable");
        }
        return resolved ?? 0;
    }

    [SupportedOSPlatform("windows")]
    public static KtPhysicsSource Create(Process process, string expectedHash)
    {
        var source = new KtPhysicsSource(() =>
        {
            process.Refresh();
            foreach (ProcessModule module in process.Modules)
            {
                if (!module.ModuleName.Equals("PhysX64_s.dll", StringComparison.OrdinalIgnoreCase)) continue;
                using var binary = File.OpenRead(module.FileName);
                return Convert.ToHexString(SHA256.HashData(binary)) == expectedHash ? (ulong)module.BaseAddress.ToInt64() : 0UL;
            }
            return null;
        });
        source.Get(Environment.TickCount64);
        return source;
    }
}

// Only an optional telemetry reader can fail here. Catalog and live interface
// failures are handled separately, before starting a receiver.
internal static class KtTelemetry
{
    internal static T? Open<T>(KtGameImage image, string? metadataError, Func<T> open) where T : class
    {
        var log = NLog.LogManager.GetCurrentClassLogger();
        if (!image.Telemetry || metadataError != null)
        {
            log.Warn("{0} telemetry unavailable: {1}", Path.GetFileName(image.Path),
                metadataError ?? "incompatible session layout");
            return null;
        }
        try { return open(); }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or Win32Exception { NativeErrorCode: not (299 or 6 or 87) })
        {
            log.Warn(error, "{0} telemetry unavailable", Path.GetFileName(image.Path));
            return null;
        }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class Wrc7GameSession : IDisposable
{
    private readonly Wrc7MemorySession? memory;
    public Wrc7PacenoteCatalog? Pacenotes { get; }
    [MemberNotNullWhen(true, nameof(Pacenotes))]
    public bool LiveAudioSupported => Pacenotes != null;
    public KtVoiceFailure VoiceFailure { get; }
    public bool HasTelemetry => memory != null;

    public Wrc7GameSession(Process process)
    {
        var image = KtGameImage.Inspect(process, KtProtonGame.Wrc7);
        var resources = KtGameResources.LoadWrc7(Path.GetDirectoryName(image.Path)!, image.LiveAudio, image.Telemetry);
        Pacenotes = resources.Pacenotes;
        VoiceFailure = !image.LiveAudio ? KtVoiceFailure.Unsupported :
            Pacenotes == null ? KtVoiceFailure.Definitions : KtVoiceFailure.None;
        memory = KtTelemetry.Open(image, resources.TelemetryError, () => new Wrc7MemorySession(process, resources));
    }

    public Wrc7Snapshot? Read() => memory?.Read();
    public Wrc7PacenoteModes ReadPacenoteModes() => memory?.ReadPacenoteModes() ?? Wrc7PacenoteModes.Unknown;
    public void Dispose() => memory?.Dispose();
}

[SupportedOSPlatform("windows")]
internal sealed class Wrc9GameSession : IDisposable
{
    private readonly Wrc9MemorySession? memory;
    public WrcGenerationsPacenoteCatalog? Pacenotes { get; }
    [MemberNotNullWhen(true, nameof(Pacenotes))]
    public bool LiveAudioSupported => Pacenotes != null;
    public KtVoiceFailure VoiceFailure { get; }
    public bool HasTelemetry => memory != null;

    public Wrc9GameSession(Process process)
    {
        var image = KtGameImage.Inspect(process, KtProtonGame.Wrc9);
        var resources = KtGameResources.LoadWrc9(Path.GetDirectoryName(image.Path)!, image.LiveAudio, image.Telemetry);
        Pacenotes = resources.Pacenotes;
        VoiceFailure = !image.LiveAudio ? KtVoiceFailure.Unsupported :
            Pacenotes == null ? KtVoiceFailure.Definitions : KtVoiceFailure.None;
        memory = KtTelemetry.Open(image, resources.TelemetryError, () => new Wrc9MemorySession(process, resources));
    }

    public Wrc9Snapshot? Read() => memory?.Read();
    public void Dispose() => memory?.Dispose();
}
