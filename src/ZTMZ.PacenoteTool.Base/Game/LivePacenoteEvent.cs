using System;

namespace ZTMZ.PacenoteTool.Base.Game;

/// <summary>
/// A pacenote call emitted by a game at the point its built-in co-driver calls it.
/// </summary>
public sealed class LivePacenoteEvent
{
    public string Id { get; init; } = string.Empty;
    public string StageId { get; init; } = string.Empty;
    public PacenoteRecord Record { get; init; } = new();
    public PacenoteRecord? DisplayRecord { get; init; }
    public string DisplayGroupId { get; init; } = string.Empty;
    public string SourceResourceName { get; init; } = string.Empty;
    public string SourceToken { get; init; } = string.Empty;
    public string SourcePlacement { get; init; } = string.Empty;
    public string SourceVariant { get; init; } = string.Empty;
    public string SystemSoundToken { get; init; } = string.Empty;
    public bool SystemSoundSequential { get; init; }
}

public interface IGameLivePacenoteSource
{
    event Action<LivePacenoteEvent> onLivePacenote;
}

/// <summary>
/// A reader may opt in while its live voice source is connected and enabled but
/// stage telemetry is unavailable. An unknown game state alone is insufficient.
/// </summary>
public interface ILivePacenoteAvailability : IGameLivePacenoteSource
{
    /// <summary>
    /// Stable identity of the current enabled connection, or null while disabled or
    /// disconnected. A reconnect must supply a new instance even in the same stage.
    /// </summary>
    object? LivePacenoteSession { get; }
    bool CanPlayWithoutTelemetry { get; }
}

/// <summary>Explicit source selection, independent of whether a bridge is currently connected.</summary>
public interface IGamePacenoteSourcePolicy
{
    bool UseLivePacenotesOnly { get; }
    bool AllowLivePacenotesBeforeGo => false;
    bool UseTelemetryGoSound => true;
    bool UseRaceBeginStartSound => true;
    bool UseImmediateRaceCues => false;
}

public static class GamePacenoteSourcePolicy
{
    public static bool AllowsLivePlayback(IGame game, GameState state) =>
        state == GameState.Racing ||
        (state == GameState.Unknown && game is IGamePacenoteSourcePolicy { UseLivePacenotesOnly: true } &&
            game.GameDataReader is ILivePacenoteAvailability { CanPlayWithoutTelemetry: true }) ||
        (game is IGamePacenoteSourcePolicy { AllowLivePacenotesBeforeGo: true } &&
            state is GameState.RaceBegin or GameState.CountingDown or GameState.AdHocRaceBegin);

    public static bool AllowsDistancePlayback(IGame game) =>
        game != null && game is not IGamePacenoteSourcePolicy { UseLivePacenotesOnly: true };
}
