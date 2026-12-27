using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;

namespace ZTMZ.PacenoteTool.KT;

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
    public bool HasTelemetry => memory != null;

    public Wrc7GameSession(Process process)
    {
        var image = KtGameImage.Inspect(process, KtProtonGame.Wrc7);
        var resources = KtGameResources.LoadWrc7(Path.GetDirectoryName(image.Path)!, image.LiveAudio, image.Telemetry);
        Pacenotes = resources.Pacenotes;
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
    public bool HasTelemetry => memory != null;

    public Wrc9GameSession(Process process)
    {
        var image = KtGameImage.Inspect(process, KtProtonGame.Wrc9);
        var resources = KtGameResources.LoadWrc9(Path.GetDirectoryName(image.Path)!, image.LiveAudio, image.Telemetry);
        Pacenotes = resources.Pacenotes;
        memory = KtTelemetry.Open(image, resources.TelemetryError, () => new Wrc9MemorySession(process, resources));
    }

    public Wrc9Snapshot? Read() => memory?.Read();
    public void Dispose() => memory?.Dispose();
}
