using System;
using System.Collections.Generic;
using System.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal readonly record struct DirtStageMetadata(float? Length, string? Track, string? Car, string? Class, ulong StageAddress);

public abstract class DirtMemoryGameDataReader : IGameDataReader, IGameStageMetadataSource, IGamePacenoteTimeline
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    public bool RequiresRunningGame => true;
    private GameState _gameState;
    private GameData _currentGameData, _lastGameData;
    public GameData CurrentGameData { get => _currentGameData; set => _currentGameData = value; }
    public GameData LastGameData { get => _lastGameData; set => _lastGameData = value; }
    public GameState GameState
    {
        get => _gameState;
        set
        {
            if (_gameState == value) return;
            var previous = _gameState;
            _gameState = value;
            var change = new GameStateChangeEvent { LastGameState = previous, NewGameState = value };
            _visit.MarkStart(change);
            onGameStateChanged?.Invoke(change);
        }
    }
    public string TrackName => _trackName ?? "UnknownTrack";
    public string CarName => _carName ?? "UnknownCar";
    public string CarClass => _carClass ?? "UnknownCarClass";
    public bool IsTrackPending => _trackName is null;
    public bool IsPlaybackPending => IsTrackPending || _awaitingJoinDistance;
    private bool _awaitingJoinDistance;
    public bool IsStageRestart => _visit.IsRestart;
    public bool IsOnGrid => _onGrid;
    public bool IsSeeking => _timeline.IsSeeking;
    private DirtPlaybackTimeline _timeline;
    private bool _wrappedStart;
    private protected const float GridLength = DirtPlaybackTimeline.CarLength;
    public event Action? StageMetadataChanged;
    public event Action<GameData, GameData>? onNewGameData;
    public event Action<GameStateChangeEvent>? onGameStateChanged;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action<CarDamageEvent>? onCarDamaged;
    public event Action? onCarReset;
    private bool _available, _consecutiveRacingFrames;
    private IDisposable? _source;
    internal DirtProcessFailure? ProcessFailure => (_source as IDirtProcessStatus)?.ProcessFailure;
    private int _memoryInterval;
    private string? _carName, _carClass;
    private readonly Dr2Countdown _countdown = new();
    private readonly GameStageVisit _visit = new();
    private bool _stageStarted;
    private ulong _stageRecord;
    private bool _onGrid;
    private long _lastNativeRead;
    private long? _finishDeadline;
    private Dr2RaceState? _postFinishState;
    private System.Threading.Timer? _raceTimer;
    private string? _trackName;
    private float _stageLength;
    private readonly object _stateGate = new();
    private readonly Dr2RaceResultTracker _raceResult = new();
    private long _readerGeneration;


    public bool Initialize(IGame game)
    {
        lock (_stateGate)
        {
            if (_raceTimer is not null) return false;
            _memoryInterval = MemoryGameConfig.PollIntervalMilliseconds(game, DirtRally2.DefaultMemoryRate);
            _source = OpenSource(_memoryInterval);
            if (_source is null) return false;
            var generation = ++_readerGeneration;
            _raceTimer = new Timer(_ =>
            {
                if (!Monitor.TryEnter(_stateGate)) return;
                try { if (generation == _readerGeneration) PollSession(); }
                catch (Exception error) { Logger.Debug(error, "{0} memory poll failed.", game.Name); }
                finally { Monitor.Exit(_stateGate); }
            }, null, 0, _memoryInterval);
            return true;
        }
    }

    public void Uninitialize(IGame game)
    {
        lock (_stateGate)
        {
            _readerGeneration++;
            _raceTimer?.Dispose();
            _raceTimer = null;
            _source?.Dispose();
            _source = null;
            ClearSession();
            SetAvailable(false);
        }
    }
    private void SetAvailable(bool value)
    {
        if (_available == value) return;
        _available = value;
        onGameDataAvailabilityChanged?.Invoke(value);
    }
    private protected abstract IDisposable? OpenSource(int interval);
    protected abstract Dr2StartLightsSnapshot? ReadStartLights();
    protected abstract Dr2RaceStateSnapshot? ReadRaceState();
    private protected abstract DirtStageMetadata? ReadMetadata(ulong record);
    private protected abstract GameData ConvertMotion(DirtRawData raw, Dr2VehicleTelemetry? vehicle);
    private protected virtual void ObserveStartPosition(Dr2RaceStateSnapshot? waiting) { }

    private bool UpdateStageIdentity(bool enteringGrid)
    {
        // A new grid can briefly expose the complete previous scene. Recheck
        // through the transition to GO, then stop querying a resolved route.
        if (!enteringGrid && !_onGrid && _trackName is not null && _carName is not null && _stageLength > 0) return false;
        if (ReadMetadata(_stageRecord) is not { } identity) return false;
        var changedStage = _visit.Observe(identity.StageAddress, identity.Track == "UnknownTrack" ? null : identity.Track,
            attemptInProgress: !enteringGrid && GameStateStageActivity.IsActive(GameState));
        var previousTrack = _trackName;
        var previousCar = _carName;
        var previousClass = _carClass;
        // Route, vehicle and length can resolve on separate polls during loading.
        // Never fill in a new stage's missing fields from the preceding scene.
        if (changedStage)
        {
            _trackName = _carName = _carClass = null;
            _stageLength = _currentGameData.TrackLength = 0;
            _consecutiveRacingFrames = false;
        }
        if (identity.Car != null && identity.Car != _carName)
        {
            _carName = identity.Car;
            _carClass = identity.Class;
        }
        else _carClass ??= identity.Class;
        _trackName ??= identity.Track;
        if (identity.Length is > 0 and var length)
        {
            _stageLength = length;
            _currentGameData.TrackLength = length;
        }
        if (_trackName != previousTrack || _carName != previousCar || _carClass != previousClass)
        {
            Logger.Info("{0}: {1}, car {2} ({3})", GetType().Name, TrackName, CarName, CarClass);
            return true;
        }
        return false;
    }

    protected internal void PollSession() => PollSession(Environment.TickCount64);

    internal void PollSession(long now)
    {
        var race = ReadRaceState();
        var readTimeout = Math.Max(2000, 3 * _memoryInterval);
        if (_finishDeadline is { } deadline)
        {
            // The result flag and last-lap clock can become readable on different polls.
            var sameFinish = race is { State: Dr2RaceState.Finished } result && result.RecordAddress == _stageRecord;
            var finishTime = sameFinish ? race?.FinishSeconds : null;
            if (finishTime is > 0 and < float.PositiveInfinity || now >= deadline || (race.HasValue && !sameFinish))
                PublishResult(GameStateRaceEnd.Normal, finishTime);
        }
        if (race is null)
        {
            ObserveStartPosition(null);
            _consecutiveRacingFrames = false;
            // Scene changes can tear a read. Expire only after sustained loss of native data.
            if (_available && now - _lastNativeRead >= readTimeout)
            {
                ClearSession();
                SetAvailable(false);
            }
            return;
        }

        SetAvailable(true);
        _lastNativeRead = now;
        var current = race.Value;
        if (GameState == GameState.RaceEnd && (_postFinishState != current.State || current.RecordAddress != _stageRecord))
        {
            _postFinishState = current.State;
            Logger.Debug("{0} after finish: state={1}, sameRecord={2}, paused={3}, stageSeconds={4}, distance={5}",
                GetType().Name, current.State, current.RecordAddress == _stageRecord, current.Paused,
                current.StageSeconds, current.Progress?.Distance);
        }
        if (current.RecordAddress != _stageRecord)
        {
            // A retry may allocate a new race record inside the same loaded stage.
            ClearSession(leaveStage: false);
            _stageRecord = current.RecordAddress;
        }

        if (current.State != Dr2RaceState.Racing)
        {
            ObserveStartPosition(null);
            _consecutiveRacingFrames = false;
            var result = _raceResult.Observe(current, _stageStarted);
            if (result == GameStateRaceEnd.Normal && current.FinishSeconds is not (> 0 and < float.PositiveInfinity))
                _finishDeadline = now + readTimeout;
            else if (result.HasValue)
                PublishResult(result.Value, current.FinishSeconds);
            else if (_onGrid || current.State is Dr2RaceState.None or Dr2RaceState.Spectated or Dr2RaceState.Disconnected
                or Dr2RaceState.Griefing or Dr2RaceState.Eliminated)
                ClearSession();
            return;
        }

        var lights = ReadStartLights();
        // Some layouts have no numbered rally lights. A zero stage clock and the
        // local car on the grid still establish pre-start. Closed routes can wrap
        // a negative grid distance to the far end of lap zero.
        var onGrid = lights is { Phase: >= 0 and < 6 } ||
            (lights is null && current.StageSeconds == 0 && current.Progress is { } position &&
             (!_stageStarted || (_currentGameData.LapTime > 0 && current.Timing.Lap == 0 && !(current.FinishSeconds > 0))) &&
             (position.Distance <= 0 || (current.Timing.Lap == 0 && MathF.Abs(position.SpeedKmh) < 1)));
        var enteringGrid = onGrid && !_onGrid;
        if (enteringGrid)
        {
            // Lights can arrive before the first vehicle sample. Anchor the
            // start so a first sample far into the stage still causes a seek.
            _timeline.Observe(now, 0, 0, 0, onGrid: true, paused: false);
            _wrappedStart = false;
            _awaitingJoinDistance = false;
            _stageLength = 0;
            _carClass = _carName = _trackName = null;
            _consecutiveRacingFrames = false;
            _lastGameData = _currentGameData = default;
        }
        if (current.Progress is { } progress)
        {
            var raw = progress.Motion;
            raw.TimeStamp = DateTime.UtcNow;
            raw.LapDistance = progress.Distance;
            raw.LapTime = current.StageSeconds ?? 0;
            raw.Time = current.Timing.SessionSeconds ?? raw.LapTime;
            raw.Speed = progress.SpeedKmh;
            raw.PosX = progress.X;
            raw.PosY = progress.Y;
            raw.PosZ = progress.Z;
            raw.TrackLength = _stageLength;
            raw.CarPos = current.Timing.Position;
            raw.CurrentLap = raw.LapsComplete = current.Timing.Lap;
            raw.TotalLaps = current.Timing.TotalLaps;
            raw.LastLapTime = current.FinishSeconds ?? 0;
            raw.Sector = current.Timing.Sector;
            raw.Sector1Time = current.Timing.Split1;
            raw.Sector2Time = current.Timing.Split2;
            raw.CompletionRate = current.Timing.Completion ?? 0;
            _currentGameData = ConvertMotion(raw, current.Vehicle);
        }
        // The race record can be available before the vehicle. Release a pending
        // mid-stage seek only after publishing the first actual distance.
        var distanceReady = _awaitingJoinDistance && current.Progress.HasValue;
        if (distanceReady) _awaitingJoinDistance = false;
        var identityChanged = UpdateStageIdentity(enteringGrid);
        if (current.Progress is { } car)
        {
            // The same wrapped coordinate can persist for several frames after GO.
            // Only a confirmed grid can establish this as the approach to zero.
            _wrappedStart = (onGrid || _onGrid || _wrappedStart) && current.Timing.Lap == 0 &&
                _stageLength > GridLength && car.Distance >= _stageLength - GridLength && car.Distance <= _stageLength;
            if (_wrappedStart) _currentGameData.LapDistance -= _stageLength;
        }
        // Publish the current frame's readiness before either metadata or state
        // callbacks. A resume can emit CountingDown without a numbered light.
        ObserveStartPosition(onGrid && (lights is null or { Phase: 0 }) ? current : null);
        if (!enteringGrid && (identityChanged || distanceReady) && GameStateStageActivity.IsActive(GameState))
            StageMetadataChanged?.Invoke();
        UpdateRacePhase(current, lights, onGrid);
        if (current.Progress.HasValue && GameStateStageActivity.IsActive(GameState))
        {
            if (current.Timing.Completion is null)
                _currentGameData.CompletionRate = _stageLength > 0 ? Math.Clamp(_currentGameData.LapDistance / _stageLength, 0, 1) : 0;
            _timeline.Observe(now, current.StageSeconds, _currentGameData.LapDistance, _currentGameData.Speed,
                onGrid, current.Paused == true);
            if (_consecutiveRacingFrames && GameState == GameState.Racing)
            {
                if (CarEventDetector.IsCarReset(_lastGameData, _currentGameData)) onCarReset?.Invoke();
                else if (!IsSeeking && Config.Instance.PlayCollisionSound && _currentGameData.Speed != 0 &&
                    CarEventDetector.DetectCollision(_lastGameData, _currentGameData) is var severity && severity != CollisionSeverity.None)
                    onCarDamaged?.Invoke(new() { DamageType = CarDamage.Collision,
                        Parameters = new() { [CarDamageConstants.SEVERITY] = severity } });
            }
            _consecutiveRacingFrames = GameState == GameState.Racing;
            onNewGameData?.Invoke(_lastGameData, _currentGameData);
            _lastGameData = _currentGameData;
        }
        else _consecutiveRacingFrames = false;
    }

    private void PublishResult(GameStateRaceEnd result, float? finishSeconds)
    {
        _postFinishState = null;
        _finishDeadline = null;
        _stageStarted = _onGrid = false;
        _countdown.Reset();
        var parameters = new Dictionary<string, object> { [GameStateRaceEndProperty.FINISH_STATE] = result };
        if (result == GameStateRaceEnd.Normal && finishSeconds is > 0 and < float.PositiveInfinity)
            parameters[GameStateRaceEndProperty.FINISH_TIME] = finishSeconds.Value;
        var previous = _gameState;
        _gameState = GameState.RaceEnd;
        onGameStateChanged?.Invoke(new() { LastGameState = previous, NewGameState = _gameState, Parameters = parameters });
    }

    private void UpdateRacePhase(Dr2RaceStateSnapshot current, Dr2StartLightsSnapshot? lights, bool onGrid)
    {
        if (onGrid)
        {
            if (!_onGrid)
            {
                _stageStarted = false;
                _raceResult.Reset();
                _countdown.Reset();
                _onGrid = true;
                GameState = GameState.RaceBegin;
            }
            if (current.Paused == true) { GameState = GameState.Paused; return; }
            if (GameState == GameState.Paused && current.Paused != false) return;
            if (_countdown.Update(lights) is { } number) SetCountdownState(number);
            else if (GameState == GameState.Paused) SetCountdownState(null);
            return;
        }

        if (!_stageStarted)
        {
            if (lights?.Phase != 6 && !(current.StageSeconds > 0)) return;
            if (GameState == GameState.RaceEnd) return;
            if (!_onGrid)
            {
                _awaitingJoinDistance = !current.Progress.HasValue;
                GameState = GameState.AdHocRaceBegin;
            }
            else if (GameState == GameState.Paused) SetCountdownState(null);
            _stageStarted = true;
            _onGrid = false;
        }
        _raceResult.Observe(current, true);
        if (current.Paused == true) GameState = GameState.Paused;
        else if (current.Paused == false || GameState != GameState.Paused) GameState = GameState.Racing;
    }

    private void ClearSession(bool leaveStage = true)
    {
        _timeline = default;
        _wrappedStart = false;
        ObserveStartPosition(null);
        if (leaveStage) _visit.Reset();
        _awaitingJoinDistance = false;
        _finishDeadline = null;
        _stageStarted = _onGrid = false;
        _stageRecord = 0;
        _carClass = _carName = _trackName = null;
        _stageLength = 0;
        _consecutiveRacingFrames = false;
        _currentGameData = _lastGameData = default;
        _countdown.Reset();
        _raceResult.Reset();
        GameState = GameState.Unknown;
    }

    private void SetCountdownState(int? number)
    {
        var last = _gameState;
        _gameState = GameState.CountingDown;
        onGameStateChanged?.Invoke(new GameStateChangeEvent
        {
            LastGameState = last,
            NewGameState = GameState.CountingDown,
            Parameters = number.HasValue ? new Dictionary<string, object> { ["number"] = number.Value } : null
        });
    }

}
