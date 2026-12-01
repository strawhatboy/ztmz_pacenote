using System;
using System.Collections.Generic;
using System.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal readonly record struct DirtStageMetadata(float? Length, string? Track, string? Car, string? Class);

public abstract class DirtMemoryGameDataReader : IGameDataReader, IGameStageMetadataSource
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
            onGameStateChanged?.Invoke(new() { LastGameState = previous, NewGameState = value });
        }
    }
    public string TrackName => _trackName ?? "UnknownTrack";
    public string CarName => _carName ?? "UnknownCar";
    public string CarClass => _carClass ?? "UnknownCarClass";
    public bool IsTrackPending => _trackName is null;
    public event Action? StageMetadataChanged;
    public event Action<GameData, GameData>? onNewGameData;
    public event Action<GameStateChangeEvent>? onGameStateChanged;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action<CarDamageEvent>? onCarDamaged;
    public event Action? onCarReset;
    private bool _available, _consecutiveRacingFrames;
    private IDisposable? _source;
    private int _memoryInterval;
    private string? _carName, _carClass;
    private readonly Dr2Countdown _countdown = new();
    private bool _stageStarted;
    private ulong _stageRecord;
    private bool _onGrid;
    private long _lastNativeRead;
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

    private void UpdateStageIdentity(bool notify = true)
    {
        if (_trackName is not null && _carName is not null && _stageLength > 0) return;
        if (ReadMetadata(_stageRecord) is not { } identity) return;
        var previousTrack = _trackName;
        var previousCar = _carName;
        _carName ??= identity.Car;
        _carClass ??= identity.Class;
        _trackName ??= identity.Track;
        if (identity.Length is > 0 and var length)
        {
            _stageLength = length;
            _currentGameData.TrackLength = length;
        }
        if (_trackName != previousTrack || _carName != previousCar)
        {
            Logger.Info("{0}: {1}, car {2} ({3})", GetType().Name, TrackName, CarName, CarClass);
            if (notify && GameStateStageActivity.IsActive(GameState)) StageMetadataChanged?.Invoke();
        }
    }

    protected internal void PollSession()
    {
        var race = ReadRaceState();
        if (race is null)
        {
            _consecutiveRacingFrames = false;
            // Scene changes can tear a read. Expire only after sustained loss of native data.
            if (_available && Environment.TickCount64 - _lastNativeRead >= Math.Max(2000, 3 * _memoryInterval))
            {
                ClearSession();
                SetAvailable(false);
            }
            return;
        }

        SetAvailable(true);
        _lastNativeRead = Environment.TickCount64;
        var current = race.Value;
        if (current.RecordAddress != _stageRecord)
        {
            ClearSession();
            _stageRecord = current.RecordAddress;
        }

        if (current.State != Dr2RaceState.Racing)
        {
            _consecutiveRacingFrames = false;
            var result = _raceResult.Observe(current, _stageStarted);
            if (result.HasValue)
            {
                var parameters = new Dictionary<string, object> { [GameStateRaceEndProperty.FINISH_STATE] = result.Value };
                if (result == GameStateRaceEnd.Normal && current.FinishSeconds is > 0)
                    parameters[GameStateRaceEndProperty.FINISH_TIME] = current.FinishSeconds.Value;
                var previous = _gameState;
                _gameState = GameState.RaceEnd;
                onGameStateChanged?.Invoke(new() { LastGameState = previous, NewGameState = _gameState, Parameters = parameters });
                _stageStarted = _onGrid = false;
                _countdown.Reset();
            }
            else if (current.State is Dr2RaceState.None or Dr2RaceState.Spectated or Dr2RaceState.Disconnected
                or Dr2RaceState.Griefing or Dr2RaceState.Eliminated)
                ClearSession();
            return;
        }

        var lights = ReadStartLights();
        var enteringGrid = lights is { Phase: >= 0 and < 6 } && !_onGrid;
        if (enteringGrid)
        {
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
        UpdateStageIdentity(notify: !enteringGrid);
        UpdateRacePhase(current, lights);
        if (current.Progress.HasValue && GameStateStageActivity.IsActive(GameState))
        {
            if (current.Timing.Completion is null)
                _currentGameData.CompletionRate = _stageLength > 0 ? Math.Clamp(_currentGameData.LapDistance / _stageLength, 0, 1) : 0;
            if (_consecutiveRacingFrames && GameState == GameState.Racing)
            {
                if (CarEventDetector.IsCarReset(_lastGameData, _currentGameData)) onCarReset?.Invoke();
                else if (Config.Instance.PlayCollisionSound && _currentGameData.Speed != 0 &&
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

    private void UpdateRacePhase(Dr2RaceStateSnapshot current, Dr2StartLightsSnapshot? lights)
    {
        if (lights is { Phase: >= 0 and < 6 })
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
            if (!_onGrid) GameState = GameState.AdHocRaceBegin;
            else if (GameState == GameState.Paused) SetCountdownState(null);
            _stageStarted = true;
            _onGrid = false;
        }
        _raceResult.Observe(current, true);
        if (current.Paused == true) GameState = GameState.Paused;
        else if (current.Paused == false || GameState != GameState.Paused) GameState = GameState.Racing;
    }

    private void ClearSession()
    {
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
