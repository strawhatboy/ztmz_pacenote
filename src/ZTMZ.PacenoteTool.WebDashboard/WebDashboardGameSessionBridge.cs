#nullable enable

using System;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WebDashboard;

public sealed class WebDashboardGameSessionBridge : IDisposable
{
    private readonly ZTMZPacenoteTool _tool;
    private readonly WebDashboardRuntime _dashboard;
    private IGame? _contextGame;
    private bool _disposed;

    public WebDashboardGameSessionBridge(
        ZTMZPacenoteTool tool,
        WebDashboardRuntime dashboard)
    {
        _tool = tool ?? throw new ArgumentNullException(nameof(tool));
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        _tool.onTrackAndCarChanged += OnTrackAndCarChanged;
        _tool.onGameStateChanged += OnGameStateChanged;
        _tool.onPacenoteDispatched += OnPacenoteDispatched;
        _tool.onRaceBegined += OnRaceBegined;
        _tool.onRaceEnd += OnRaceEnd;
        _tool.onNewGameData += OnNewGameData;
        _tool.onGameInitialized += SynchronizeSession;
        _tool.onGameUninitialized += OnGameUninitialized;
        // Dashboards can start/reload after the core has already announced the
        // stage. Subscribe first, then seed from the current reader and profile.
        if (_tool.CurrentGame is { IsInitialized: true } game)
            SynchronizeSession(game);
    }

    public GameContext Context { get; } = new();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tool.onTrackAndCarChanged -= OnTrackAndCarChanged;
        _tool.onGameStateChanged -= OnGameStateChanged;
        _tool.onPacenoteDispatched -= OnPacenoteDispatched;
        _tool.onRaceBegined -= OnRaceBegined;
        _tool.onRaceEnd -= OnRaceEnd;
        _tool.onNewGameData -= OnNewGameData;
        _tool.onGameInitialized -= SynchronizeSession;
        _tool.onGameUninitialized -= OnGameUninitialized;
    }

    private void SynchronizeSession(IGame game)
    {
        _contextGame = game;
        var reader = game.GameDataReader;
        OnTrackAndCarChanged(game, reader.TrackName, reader.CarName, reader.CarClass);
        Context.GameState = Context.LastGameState = (int)reader.GameState;
        Context.GameStateChangedParameters = [];
        RefreshProfileContext();
        _dashboard.PublishTelemetry(reader.CurrentGameData, Context);
    }

    private void RefreshProfileContext()
    {
        Context.AudioPackage = _tool.ProfileManager?.CurrentCoDriverSoundPackageInfo?.name ?? string.Empty;
        Context.ScriptAuthor = _tool.CurrentScriptAuthor;
    }

    private void OnGameUninitialized(IGame game)
    {
        if (!ReferenceEquals(_contextGame, game)) return;
        _contextGame = null;
        Context.TrackName = Context.CarName = Context.CarClass = Context.ScriptAuthor = Context.AudioPackage = string.Empty;
        Context.GameState = Context.LastGameState = (int)GameState.Unknown;
        Context.GameStateChangedParameters = [];
        OnRaceEnd(game);
    }

    private void OnTrackAndCarChanged(
        IGame game,
        string trackName,
        string carName,
        string carClass)
    {
        Context.TrackName = trackName;
        Context.CarName = carName;
        Context.CarClass = carClass;
        RefreshProfileContext();
    }

    private void OnGameStateChanged(IGame game, GameStateChangeEvent state)
    {
        Context.LastGameState = (int)state.LastGameState;
        Context.GameState = (int)state.NewGameState;
        Context.GameStateChangedParameters = state.Parameters ?? [];
        if (!GameStateStageActivity.IsActive(state.NewGameState))
        {
            Context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
            Context.LocalReplayComparison = ReplayComparisonSnapshot.Unavailable;
        }
    }

    private void OnPacenoteDispatched(PacenotePlaybackSnapshot snapshot) =>
        Context.CurrentPacenote = snapshot;

    private void OnRaceBegined(IGame game) =>
        Context.ScriptAuthor = _tool.CurrentScriptAuthor;

    private void OnRaceEnd(IGame game)
    {
        Context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
        Context.LocalReplayComparison = ReplayComparisonSnapshot.Unavailable;
    }

    private void OnNewGameData(IGame game, GameData data)
    {
        if (!ReferenceEquals(_contextGame, game)) SynchronizeSession(game);
        // Script loading and voice-package selection can finish after stage metadata.
        RefreshProfileContext();
        _dashboard.PublishTelemetry(data, Context);
    }
}
