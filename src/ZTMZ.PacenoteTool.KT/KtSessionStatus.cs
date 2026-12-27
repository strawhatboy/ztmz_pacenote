using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

// These capabilities belong to one game process. A missing frame after a
// valid stage (e.g. during pause or teardown) is not a voice-only session.
internal sealed class KtSessionStatus(KtProtonGame game)
{
    private volatile bool observedTelemetry;
    private volatile bool voiceUnavailable;
    private volatile bool telemetryUnavailable;

    public bool VoiceUnavailable => voiceUnavailable;

    public void SetCapabilities(bool noVoice, bool noTelemetry)
    {
        voiceUnavailable = noVoice;
        telemetryUnavailable = noTelemetry;
    }

    public void ObserveTelemetry() => observedTelemetry = true;

    public void Reset()
    {
        observedTelemetry = false;
        SetCapabilities(false, false);
    }

    public bool CanPlayWithoutTelemetry(bool enabled, bool connected, GameState state) =>
        enabled && connected && !voiceUnavailable && !observedTelemetry && state == GameState.Unknown;

    public string StatusKey(bool connected, string? relayStatus)
    {
        if (voiceUnavailable) return game.Status("unsupportedVoice");
        if (connected) return game.Status(telemetryUnavailable ? "voiceOnly" : "connected");
        return relayStatus ?? game.Status("disconnected");
    }
}
