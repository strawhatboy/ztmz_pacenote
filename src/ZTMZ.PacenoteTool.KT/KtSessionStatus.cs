using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal enum KtVoiceFailure { None, Unsupported, Definitions, Receiver }

// These capabilities belong to one game process. A missing frame after a
// valid stage (e.g. during pause or teardown) is not a voice-only session.
internal sealed class KtSessionStatus(KtProtonGame game)
{
    private volatile bool observedTelemetry;
    private volatile KtVoiceFailure voiceFailure;
    private volatile bool telemetryUnavailable;

    public static string? FailureKey(KtProtonGame game, KtVoiceFailure failure) => failure switch
    {
        KtVoiceFailure.None => null,
        KtVoiceFailure.Unsupported => game.Status("unsupportedVoice"),
        KtVoiceFailure.Definitions => game.Status("voiceDefinitions"),
        _ => game.Status("voiceReceiver")
    };

    public void SetCapabilities(KtVoiceFailure failure, bool noTelemetry)
    {
        voiceFailure = failure;
        telemetryUnavailable = noTelemetry;
    }

    public KtVoiceFailure VoiceFailure => voiceFailure;
    public void ObserveTelemetry() => observedTelemetry = true;

    public void Reset()
    {
        observedTelemetry = false;
        SetCapabilities(KtVoiceFailure.None, false);
    }

    public bool CanPlayWithoutTelemetry(bool enabled, bool connected, GameState state) =>
        enabled && connected && voiceFailure == KtVoiceFailure.None && !observedTelemetry && state == GameState.Unknown;

    public string StatusKey(bool connected, string? relayStatus)
    {
        if (FailureKey(game, voiceFailure) is { } key) return key;
        if (connected) return game.Status(telemetryUnavailable ? "voiceOnly" : "connected");
        return relayStatus ?? game.Status("disconnected");
    }
}
