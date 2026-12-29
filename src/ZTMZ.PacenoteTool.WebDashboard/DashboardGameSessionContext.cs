#nullable enable

using System;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ScriptResource = ZTMZ.PacenoteTool.Base.Script.ScriptResource;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WebDashboard;

public sealed class DashboardGameSessionContext : IDisposable
{
    private readonly ZTMZPacenoteTool _tool;
    private readonly Action<IGame, GameData> _publish;
    private readonly Func<IGame, bool> _accepts;
    private IGame? _contextGame;
    private bool _disposed;

    public DashboardGameSessionContext(ZTMZPacenoteTool tool, GameContext context,
        Action<IGame, GameData> publish, Func<IGame, bool>? accepts = null)
    {
        _tool = tool ?? throw new ArgumentNullException(nameof(tool));
        Context = context ?? throw new ArgumentNullException(nameof(context));
        _publish = publish ?? throw new ArgumentNullException(nameof(publish));
        _accepts = accepts ?? (game => ReferenceEquals(_tool.CurrentGame, game));
        Context.GetDelta = tool.GetDelta;
        Context.GetDeltaByDistanceAndTime = tool.GetDeltaByDistanceAndTime;
        Context.GetDeltaByCheckpoint = tool.GetDeltaByCheckpoint;
        Context.GetTimeByDistance = tool.GetTimeByDistance;
        Context.GetBestTimeByDistance = tool.GetBestTimeByDistance;
        Context.GetBestDistanceByTime = tool.GetBestDistanceByTime;
        _tool.onRaceBegin += OnRaceEnd;
        _tool.onLocalReplayLoaded += OnLocalReplayLoaded;
        _tool.onGameEnded += OnGameUninitialized;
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

    public GameContext Context { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tool.onRaceBegin -= OnRaceEnd;
        _tool.onLocalReplayLoaded -= OnLocalReplayLoaded;
        _tool.onGameEnded -= OnGameUninitialized;
        _tool.onTrackAndCarChanged -= OnTrackAndCarChanged;
        _tool.onGameStateChanged -= OnGameStateChanged;
        _tool.onPacenoteDispatched -= OnPacenoteDispatched;
        _tool.onRaceBegined -= OnRaceBegined;
        _tool.onRaceEnd -= OnRaceEnd;
        _tool.onNewGameData -= OnNewGameData;
        _tool.onGameInitialized -= SynchronizeSession;
        _tool.onGameUninitialized -= OnGameUninitialized;
    }

    public void SynchronizeSession(IGame game)
    {
        if (_disposed || !_accepts(game)) return;
        if (!ReferenceEquals(_contextGame, game)) ClearStage();
        _contextGame = game;
        var reader = game.GameDataReader;
        OnTrackAndCarChanged(game, reader.TrackName, reader.CarName, reader.CarClass);
        Context.GameState = Context.LastGameState = (int)reader.GameState;
        Context.GameStateChangedParameters = [];
        RefreshProfileContext();
        OnLocalReplayLoaded(_tool.BestLocalReplay != null &&
            _tool.BestLocalReplayDetailsPerCheckpoints.Count > 0 && _tool.BestLocalReplayDetailsPerTimes.Count > 0);
        Publish(game, reader.CurrentGameData);
    }

    private void RefreshProfileContext()
    {
        Context.AudioPackage = _tool.ProfileManager?.CurrentCoDriverSoundPackageInfo?.name ?? string.Empty;
        Context.ScriptAuthor = _tool.CurrentScriptAuthor;
        Context.PacenoteSourceWarning = _tool.PreStartPacenoteWarning;
    }

    private void OnGameUninitialized(IGame game)
    {
        if (!ReferenceEquals(_contextGame, game)) return;
        _contextGame = null;
        Context.TrackName = Context.CarName = Context.CarClass = Context.ScriptAuthor = Context.AudioPackage = string.Empty;
        Context.GameState = Context.LastGameState = (int)GameState.Unknown;
        Context.GameStateChangedParameters = [];
        ClearStage();
        ClearReplay();
    }

    private void OnTrackAndCarChanged(
        IGame game,
        string trackName,
        string carName,
        string carClass)
    {
        if (!_accepts(game)) return;
        Context.TrackName = trackName;
        Context.CarName = carName;
        Context.CarClass = carClass;
        RefreshProfileContext();
    }

    private void OnGameStateChanged(IGame game, GameStateChangeEvent state)
    {
        if (!_accepts(game)) return;
        Context.LastGameState = (int)state.LastGameState;
        Context.GameState = (int)state.NewGameState;
        Context.GameStateChangedParameters = state.Parameters ?? [];
        if (state.NewGameState is not (GameState.RaceBegin or GameState.CountingDown))
            Context.PacenoteSourceWarning = string.Empty;
        if (!GameStateStageActivity.IsActive(state.NewGameState))
        {
            Context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
            Context.LocalReplayComparison = ReplayComparisonSnapshot.Unavailable;
        }
    }

    private void OnPacenoteDispatched(PacenotePlaybackSnapshot snapshot)
    {
        if (_tool.CurrentGame is { } game && _accepts(game))
            Context.DispatchPacenote(snapshot, Config.Instance.RemoveIntoAndOnto, ScriptResource.LoadedInstance?.FilenameToIdDict);
    }

    private void OnRaceBegined(IGame game)
    {
        if (_accepts(game)) RefreshProfileContext();
    }

    private void OnRaceEnd(IGame game)
    {
        if (_accepts(game)) ClearStage();
    }

    private void ClearStage()
    {
        Context.PacenoteSourceWarning = string.Empty;
        Context.CurrentPacenote = PacenotePlaybackSnapshot.Empty;
        Context.LocalReplayComparison = ReplayComparisonSnapshot.Unavailable;
    }

    private void ClearReplay()
    {
        Context.LocalReplayValid = false;
        Context.LocalReplay = null!;
        Context.LocalReplayDetailsPerCheckpoints = [];
        Context.LocalReplayDetailsPerTimes = [];
        Context.LocalReplayDetailsPerTimesDict = [];
        Context.LocalReplayFinishTime = 0;
        Context.LocalReplayComparison = ReplayComparisonSnapshot.Unavailable;
    }

    private void OnLocalReplayLoaded(bool loaded)
    {
        // An asynchronous replay lookup may finish after uninitialization while
        // CurrentGame still identifies the stopped game selected in the UI.
        if (_disposed || _tool.CurrentGame is not { } game ||
            !ReferenceEquals(_contextGame, game) || !_accepts(game)) return;
        ClearReplay();
        if (!loaded || _tool.BestLocalReplay == null) return;
        Context.LocalReplayValid = true;
        Context.LocalReplay = _tool.BestLocalReplay;
        Context.LocalReplayDetailsPerCheckpoints = _tool.BestLocalReplayDetailsPerCheckpoints.ToList();
        Context.LocalReplayDetailsPerTimes = _tool.BestLocalReplayDetailsPerTimes.ToList();
        Context.LocalReplayDetailsPerTimesDict = Context.LocalReplayDetailsPerTimes
            .GroupBy(item => item.time).ToDictionary(group => group.Key, group => group.First().distance);
        Context.LocalReplayFinishTime = _tool.BestLocalReplay.finish_time;
    }

    private void Publish(IGame game, GameData data)
    {
        Context.LocalReplayComparison = Context.LocalReplayValid && GameStateStageActivity.IsActive((GameState)Context.GameState)
            ? _tool.GetReplayComparison(data) : ReplayComparisonSnapshot.Unavailable;
        _publish(game, data);
    }

    private void OnNewGameData(IGame game, GameData data)
    {
        if (!_accepts(game)) return;
        if (!ReferenceEquals(_contextGame, game)) SynchronizeSession(game);
        RefreshProfileContext();
        Publish(game, data);
    }
}
