using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using System.Threading.Tasks;
using System.Threading;
using System.Diagnostics;

namespace ZTMZ.PacenoteTool.Core;

public sealed record ZtmzPacenoteToolInitializationOptions(
    ZtmzRuntimeOptions Runtime,
    bool InitializeProcessWatcher = true,
    bool EnableObsIntegration = true,
    bool EnableReplayIntegration = true);

public class ZTMZPacenoteTool : IDisposable, IGameSessionActivator {
    private readonly IAudioOutputDeviceEnumerator _audioOutputDeviceEnumerator;
    private readonly IAudioPlaybackEngineFactory _audioPlaybackEngineFactory;
    private readonly ZtmzRuntime _runtime;
    private readonly object _audioDeviceSync = new();
    private CancellationTokenSource _audioDeviceMonitorCancellation;
    private Task _audioDeviceMonitorTask;
    private bool _audioOutputRequested;
    
    private ProfileManager _profileManager;
    private ProcessWatcher _processWatcher;
    private bool _enableObsIntegration = true;
    private bool _enableReplayIntegration = true;
    private bool _disposed;
    private string _trackName;
    private string _carName;
    private string _carClass;
    private float _currentReplayTrackLength;
    private Int64 _obsStartTimestamp;
    private Int64 _obsStopTimestamp;
    private bool _isReplaySession;
    private double _scriptTiming = 0;
    private int _playpointAdjust = 0;
    private float _playbackSpd = 1.0f;
    private NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    private IGame _currentGame;
    private static readonly TimeSpan CollisionSoundCooldown = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan MechanicalDamageSoundCooldown = TimeSpan.FromSeconds(3);
    private readonly object _damageSoundCooldownLock = new();
    private readonly Dictionary<string, DateTime> _lastDamageSoundUtc = new(StringComparer.Ordinal);
    private DamageSoundPlaybackQueue _damageSoundPlaybackQueue;
    // A car reset changes which audio is relevant without changing the loaded route.
    private long _audioSession;
    private float? _pendingTimelineDistance;
    private readonly ExternalPacenoteSession _externalPacenotes = new();
    private bool _recheckStageWelcome;
    private sealed class GridAudio(bool welcome)
    {
        public bool Welcome { get; } = welcome;
        public volatile bool Started;
    }
    private volatile GridAudio _gridAudio;

    public IGame CurrentGame => _currentGame;
    public ProfileManager ProfileManager => _profileManager;
    private List<IGame> _games = new();

    public List<IGame> Games => _games;
    private List<string> _profiles = new();
    public List<string> Profiles => _profiles;
    private List<CoDriverPackage> _codriverPackages = new();
    private readonly object _codriverSelectionLock = new();
    private readonly SemaphoreSlim _codriverRefresh = new(1, 1);
    private string _uninstallingCoDriver;
    public List<CoDriverPackage> CoDriverPackages => _codriverPackages;
    private List<AudioOutputDeviceInfo> _outputDevices = new();
    public List<AudioOutputDeviceInfo> OutputDevices => _outputDevices;

    public event Action<string> onStatusReport;

    public event Action onToolInitialized;

    public event Action onCodriversRefreshed;

    public event Action onOutputDevicesChanged;

    public event Action<IGame> onGameInitialized;
    public event Action<IGame> onGameUninitialized;

    public event Action<IGame, Process> onGameStarted;

    /// <summary>Raised for every watched game exit, even after selecting a different game.</summary>
    public event Action<IGame> onGameProcessExited;

    public event Action<IGame> onGameEnded;

    public event Action<IGame, PrerequisitesCheckResultCode, List<object>> onGameInitializeFailed;

    public event Action<IGame, GameStateChangeEvent> onGameStateChanged;

    public event Action<IGame, string, string, string> onTrackAndCarChanged;

    public event Action<IGame, GameData> onNewGameData;
    public event Action<PacenotePlaybackSnapshot>? onPacenoteDispatched;

    public event Action<IGame> onRaceBegin;
    public event Action<IGame> onRaceBegined;

    public event Action<IGame> onRaceEnd;

    /// <summary>
    /// The event raised when a local replay is loaded.
    /// </summary>
    /// <param name="success">Whether the local replay is loaded successfully.</param>
    public event Action<bool> onLocalReplayLoaded;

    public event Action<bool> onOnlineReplayLoaded;

    public ZTMZPacenoteTool()
        : this(
            AudioPlatformServices.CreateDefaultDeviceEnumerator(),
            AudioPlatformServices.CreateDefaultPlaybackEngineFactory())
    {
    }

    public ZTMZPacenoteTool(
        IAudioOutputDeviceEnumerator audioOutputDeviceEnumerator,
        IAudioPlaybackEngineFactory audioPlaybackEngineFactory)
    {
        _audioOutputDeviceEnumerator = audioOutputDeviceEnumerator ??
            throw new ArgumentNullException(nameof(audioOutputDeviceEnumerator));
        _audioPlaybackEngineFactory = audioPlaybackEngineFactory ??
            throw new ArgumentNullException(nameof(audioPlaybackEngineFactory));
        _runtime = new ZtmzRuntime(
            AppLevelVariables.Instance,
            _audioOutputDeviceEnumerator,
            _audioPlaybackEngineFactory,
            _logger);
    }

    public string CurrentScriptAuthor => _profileManager?.CurrentScriptReader?.Author ?? "???";

    // The profile can still hold the last script while a new stage is loading.
    public string PreStartPacenoteWarning
    {
        get
        {
            if (_isReplaySession || _currentGame?.GameDataReader.GameState is not
                (GameState.RaceBegin or GameState.CountingDown)) return string.Empty;
            var stage = _externalPacenotes.Ready;
            return stage.IsCompletedSuccessfully && stage.Result
                ? _profileManager?.CurrentScriptReader?.PacenoteSourceWarning ?? string.Empty
                : string.Empty;
        }
    }

    public bool IsInitialized { private set; get; } = false;

    public List<ReplayDetailsPerCheckpoint> ReplayDetailsPerCheckpoints { set; get; } = new();
    public List<ReplayDetailsPerTime> ReplayDetailsPerTimes  { set; get; } = new();

    public Replay BestLocalReplay { set; get; }
    public List<ReplayDetailsPerCheckpoint> BestLocalReplayDetailsPerCheckpoints { set; get; } = new();
    public List<ReplayDetailsPerTime> BestLocalReplayDetailsPerTimes { set; get; } = new();
    private ReplayTimelineLookup _currentReplayLookup;
    private int _currentReplayLookupCount = -1;
    private ReplayTimelineLookup _bestLocalReplayLookup;
    private int _bestLocalReplayLookupCount = -1;
    private long _bestReplayRequest;

    public Dictionary<string, List<ReplayDetailsPerCheckpoint>> OnlineReplayDetailsPerCheckpoints { set; get; } = new();
    public Dictionary<string, List<ReplayDetailsPerTime>> OnlineReplayDetailsPerTimes { set; get; } = new();

    // Synchronous compatibility entry point used by the existing WPF host.
    public void Init() => InitAsync().GetAwaiter().GetResult();

    public async Task InitAsync(CancellationToken cancellationToken = default) {
        await InitAsync(
            new ZtmzPacenoteToolInitializationOptions(
                new ZtmzRuntimeOptions(
                    Path.Combine(AppContext.BaseDirectory, Constants.PATH_GAMES),
                    new ResourceBootstrapOptions())),
            cancellationToken);
    }

    public async Task<ZtmzRuntimeState> InitAsync(
        ZtmzPacenoteToolInitializationOptions options,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);
        var state = await _runtime.InitializeAsync(
            options.Runtime,
            ReportInitializationStatus,
            cancellationToken);

        InitializeAudioDevices(state.ProfileManager, state.OutputDevices);
        _games = state.Games.ToList();
        _profiles = state.Profiles.ToList();
        _codriverPackages = state.CoDrivers.ToList();
        StartDamageSoundPlaybackQueue();

        // this.initGoogleAnalytics();
        _enableObsIntegration = options.EnableObsIntegration;
        _enableReplayIntegration = options.EnableReplayIntegration;
        if (options.InitializeProcessWatcher)
        {
            this.initializeProcessWatcher();
        }
        if (_enableObsIntegration)
        {
            this.initializeObsConnection();
        }
        if (_enableReplayIntegration)
        {
            this.initializeReplayManager();
        }

        this.IsInitialized = true;
        StartAudioOutputDeviceMonitor();
        onToolInitialized?.Invoke();
        return state;
    }

#region privates

    private void ReportInitializationStatus(string status)
    {
        _logger.Info(status);
        this.onStatusReport?.Invoke(status);
    }

    private void loadCodrivers() {
        _logger.Info("Loading codrivers...");
        this.onStatusReport?.Invoke("Loading codrivers...");
        this._codriverPackages = this._profileManager.GetSelectableCoDrivers();
        _logger.Info($"{this._codriverPackages.Count} codrivers loaded.");
        this.onStatusReport?.Invoke($"{this._codriverPackages.Count} codrivers loaded.");
    }

    public void RefreshCodrivers() {
        _ = RefreshCodriversAsync();
    }

    public async Task RefreshCodriversAsync() {
        // An older preload must not publish its snapshot after a removal has finished.
        await _codriverRefresh.WaitAsync();
        try
        {
            await this._profileManager.RefreshCodriverSounds();
            this.loadCodrivers();
            this.ApplyConfiguredCodriver();
        }
        finally { _codriverRefresh.Release(); }
        this.onCodriversRefreshed?.Invoke();
    }

    private void initGoogleAnalytics()
    {
        return;
    }

    private void initializeProcessWatcher()
    {
        _processWatcher = new ProcessWatcher(p => {
            // new process
            var g = _games.FirstOrDefault(g => string.Equals(g.Executable, p.ProcessName, StringComparison.OrdinalIgnoreCase));
            if (g == null)
                return;

            g.IsRunning = true;
            this.onGameStarted?.Invoke(g, p);
            if (_currentGame == g) 
            {
                // raise game started event!!!
                // turn on the light, current game is running.
                // start game data pulling
                initializeGame(_currentGame);
            }
        }, (pName, _) => HandleGameProcessExit(pName), Config.Instance.ProcessWatcherInterval);

        // watch games starting
        foreach (var game in _games) 
        {
            _processWatcher.AddToWatch(game.Executable, game.WindowTitle);
        }

        // start the watch (threads started)
        _processWatcher.StartWatching();

        _logger.Info("ProcessWatcher started");
    }

    internal void HandleGameProcessExit(string processName)
    {
        var game = _games.FirstOrDefault(g => string.Equals(g.Executable, processName, StringComparison.OrdinalIgnoreCase));
        if (game == null)
            return;

        game.IsRunning = false;
        try
        {
            onGameProcessExited?.Invoke(game);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Game process exit handler failed for {0}.", game.Name);
        }

        if (_currentGame != game)
            return;

        try
        {
            onGameEnded?.Invoke(game);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Game ended handler failed for {0}.", game.Name);
        }
        if (_currentGame == game)
            uninitializeGame(game);
    }

    private void initializeObsConnection() {
        // connect to OBS
        ObsManager.Instance.Connect();
        ObsManager.Instance.RecordStarted += () => {
            // set timestamp
            this._obsStartTimestamp = DateTime.UtcNow.Ticks;
        };
        ObsManager.Instance.RecordStopped += () => {
            // set timestamp
            this._obsStopTimestamp = DateTime.UtcNow.Ticks;
        };
        this.onStatusReport?.Invoke("OBS connection initialized.");
    }

    private void initializeReplayManager() {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Action<string> reportProgress = status => this.onStatusReport?.Invoke(status);
        ReplayManager.Instance.Init(reportProgress);
        try {
            ReplayManager.Instance.ImportLegacyReplaysAsync(this.Games, reportProgress).GetAwaiter().GetResult();
        } catch (Exception ex) {
            _logger.Error(ex, "Failed to import legacy replay databases.");
            reportProgress("Replay manager: legacy replay import failed; continuing startup.");
        }
        var completionStatus = $"Replay manager initialized in {stopwatch.ElapsedMilliseconds} ms.";
        _logger.Info(completionStatus);
        reportProgress(completionStatus);
    }

    private void initializeGame(IGame game) 
    {
        if (game == null || game.IsInitialized == true)
            return;

        // check prerequisite
        var res = CheckPrerequisite(game);
        var code = res.Code;
        if (code == PrerequisitesCheckResultCode.GAME_NOT_INSTALLED)
        {
            // raise Game not install
            this.onGameInitializeFailed?.Invoke(game, code, res.Params);
            return;
        }

        var udpTelemetryIsOptional = game.GameDataReader is UdpGameDataReader udpReader
            && udpReader.IsUdpTelemetryOptional;
        if (!udpTelemetryIsOptional && TryGetUdpPortFailure(game, out var port, out var socketError))
        {
            var failureCode = socketError == SocketError.AddressAlreadyInUse
                ? PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE
                : socketError == SocketError.AccessDenied
                    ? PrerequisitesCheckResultCode.PORT_ACCESS_DENIED
                    : PrerequisitesCheckResultCode.UNKNOWN;

            _logger.Warn(
                "UDP port {0} cannot be bound for {1}. Socket error: {2}.",
                port,
                game.Name,
                socketError);
            this.onGameInitializeFailed?.Invoke(game, failureCode, new List<object> { port });
            return;
        }

        try
        {
            BeginAudioSession();
            _profileManager.SetActiveGameAudioProvider(game);
            // Initialize starts the reader. Subscribe before it so the
            // first Unknown -> AdHocRaceBegin transition cannot be lost.
            AttachGameDataReaderHandlers(game);
            if (!game.GameDataReader.Initialize(game))
            {
                DetachGameDataReaderHandlers(game);
                _profileManager.ClearActiveGameAudioProvider(game);
                var access = (game.GamePrerequisiteChecker as ProcessGamePrerequisites)?.CheckAccess(game);
                this.onGameInitializeFailed?.Invoke(game, access?.Code ?? PrerequisitesCheckResultCode.UNKNOWN, null);
                return;
            }

            _logger.Info("Game {0} initialized.", game.Name);
            game.IsInitialized = true;
            this.onGameInitialized?.Invoke(game);
            if (_enableObsIntegration)
            {
                ObsManager.Instance.Connect();
            }
        }
        catch (PortAlreadyInUseException exception)
        {
            DetachGameDataReaderHandlers(game);
            _profileManager.ClearActiveGameAudioProvider(game);
            _logger.Warn(exception, "UDP port {0} is already in use while initializing {1}.", exception.Port, game.Name);
            this.onGameInitializeFailed?.Invoke(
                game,
                PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE,
                new List<object> { exception.Port });
            return;
        }
        catch (PortAccessDeniedException exception)
        {
            DetachGameDataReaderHandlers(game);
            _profileManager.ClearActiveGameAudioProvider(game);
            _logger.Warn(exception, "Windows denied access to UDP port {0} while initializing {1}.", exception.Port, game.Name);
            this.onGameInitializeFailed?.Invoke(
                game,
                PrerequisitesCheckResultCode.PORT_ACCESS_DENIED,
                new List<object> { exception.Port });
            return;
        }
        catch (Exception exception)
        {
            DetachGameDataReaderHandlers(game);
            _profileManager.ClearActiveGameAudioProvider(game);
            _logger.Error(exception, "Failed to initialize game {0}.", game.Name);
            this.onGameInitializeFailed?.Invoke(game, PrerequisitesCheckResultCode.UNKNOWN, null);
            return;
        }

        if (code != PrerequisitesCheckResultCode.OK)
        {
            // The reader is ready, but the game configuration still needs user attention.
            this.onGameInitializeFailed?.Invoke(game, code, res.Params);
        }
    }

    private static bool TryGetUdpPortFailure(IGame game, out int port, out SocketError socketError)
    {
        port = 0;
        socketError = SocketError.Success;

        if (!game.GameConfigurations.TryGetValue(UdpGameConfig.Name, out var configuration) ||
            configuration is not UdpGameConfig udpConfig ||
            !IPAddress.TryParse(udpConfig.IPAddress, out var ipAddress))
        {
            return false;
        }

        port = udpConfig.Port;
        return !UdpPortFinder.CanBind(ipAddress, port, out socketError);
    }

    private void AttachGameDataReaderHandlers(IGame game)
    {
        game.GameDataReader.onCarDamaged += carDamagedEventHandler;
        game.GameDataReader.onNewGameData += newGameDataEventHander;
        game.GameDataReader.onGameStateChanged += gamestateChangedHandler;
        if (game.GameDataReader is IGameStageMetadataSource metadata)
            metadata.StageMetadataChanged += StageMetadataChanged;
        if (game.GameDataReader is IGameLivePacenoteSource livePacenoteSource)
        {
            livePacenoteSource.onLivePacenote += livePacenoteHandler;
        }

        game.GameDataReader.onGameDataAvailabilityChanged += gameDataAvailabilityChangedHandler;
        game.GameDataReader.onCarReset += carResetHandler;
    }

    private void DetachGameDataReaderHandlers(IGame game)
    {
        game.GameDataReader.onCarDamaged -= carDamagedEventHandler;
        game.GameDataReader.onNewGameData -= newGameDataEventHander;
        game.GameDataReader.onGameStateChanged -= gamestateChangedHandler;
        if (game.GameDataReader is IGameStageMetadataSource metadata)
            metadata.StageMetadataChanged -= StageMetadataChanged;
        if (game.GameDataReader is IGameLivePacenoteSource livePacenoteSource)
        {
            livePacenoteSource.onLivePacenote -= livePacenoteHandler;
        }

        game.GameDataReader.onGameDataAvailabilityChanged -= gameDataAvailabilityChangedHandler;
        game.GameDataReader.onCarReset -= carResetHandler;
    }

    private void uninitializeGame(IGame game)
    {
        if (game == null)
            return;

        _logger.Info("Trying to uninitialize game: " + game.Name);
        ResetBestLocalReplay();
        ResetExternalPacenoteSession();
        try
        {
            DetachGameDataReaderHandlers(game);
            game.GameDataReader.Uninitialize(game);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Failed to uninitialize game {0}.", game.Name);
        }
        finally
        {
            game.IsInitialized = false;
            _profileManager.ClearActiveGameAudioProvider(game);
            if (_enableObsIntegration)
            {
                _logger.Info("Stop the stage recording when the game is uninitialized.");
                try
                {
                    ObsManager.Instance.AbnormallyStopRecording();
                }
                catch (Exception exception)
                {
                    _logger.Error(exception, "Failed to stop OBS recording while uninitializing {0}.", game.Name);
                }
            }

            try
            {
                this.onGameUninitialized?.Invoke(game);
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Game uninitialized handler failed for {0}.", game.Name);
            }
        }
    }

#region EventHandlers
    private void gamestateChangedHandler(GameStateChangeEvent evt)
    {
        var lastState = evt.LastGameState;
        var state = evt.NewGameState;
        var shouldPlayExternalPacenotes = ShouldPlayExternalPacenotes(_currentGame);
        _logger.Debug("Game state changed from {0} to {1}", lastState, state);
        this.onGameStateChanged?.Invoke(_currentGame, evt);
        //TODO: update UI game state (in-game state)
        switch (state)
        {
            case GameState.Unknown:
                // DiRT can report the result and unload the stage in the same poll.
                // RaceEnd already cleared the course audio before playing the result.
                ResetExternalPacenoteSession(keepResult: lastState == GameState.RaceEnd);
                break;
            case GameState.RaceEnd:
                // end recording, unload trace loaded?
                ResetExternalPacenoteSession();
                
                if (lastState is GameState.Racing or GameState.Paused or GameState.AdHocRaceBegin) {
                    
                    // GoogleAnalyticsHelper.Instance.TrackRaceEvent("race_end");
                    this.onRaceEnd?.Invoke(_currentGame);
                    if (shouldPlayExternalPacenotes && Config.Instance.PlayStartAndEndSound)
                    {
                        var endSound = RaceEndPlaybackPolicy.GetSoundToken(evt);
                        if (endSound is not null)
                            this._profileManager.PlaySystem(endSound, true, false);
                    }

                    if (_enableReplayIntegration)
                    {
                        saveReplay(evt);
                    }
                    else if (_enableObsIntegration)
                    {
                        ObsManager.Instance.StopRecording();
                    }
                }

                // disable telemetry hud, show statistics?

                break;
            case GameState.RaceBegin:
            case GameState.AdHocRaceBegin:
                ResetExternalPacenoteSession();
                ResetBestLocalReplay();
                _currentReplayTrackLength = _currentGame.GameDataReader.CurrentGameData.TrackLength;
                this.onRaceBegin?.Invoke(_currentGame);
                if (_enableObsIntegration && lastState != GameState.Paused)
                {
                    // GoogleAnalyticsHelper.Instance.TrackRaceEvent("race_begin", this._currentGame.Name + " - " + this._profileManager.CurrentCoDriverSoundPackageInfo.DisplayText);
                    _logger.Info("Stop recording video with OBS at racebegin in case of the last session ended abnormally.");
                    ObsManager.Instance.AbnormallyStopRecording();
                }
                RefreshStageMetadata(_currentGame);
                
                // check if it is replay
                if (evt.Parameters.ContainsKey(GameStateRaceBeginProperty.IS_REPLAY))
                {
                    // is replay
                    this._isReplaySession = (bool)evt.Parameters[GameStateRaceBeginProperty.IS_REPLAY];
                }
                else
                {
                    this._isReplaySession = false;
                }
                
                // The DiRT relay can deliver the route a poll after the grid. A
                // tentative restart may turn out to be a fresh visit to another stage.
                _recheckStageWelcome = state == GameState.RaceBegin && lastState != GameState.Paused &&
                    _currentGame.GameDataReader is IGameStageMetadataSource { IsTrackPending: true, IsStageRestart: true };
                _ = PrepareExternalPacenoteSession(
                    _currentGame,
                    shouldPlayExternalPacenotes,
                    playStartSound: RaceStartPlaybackPolicy.ShouldPlay(
                        _currentGame, evt, Config.Instance.PlayStartAndEndSound),
                    playMinusScript: state == GameState.RaceBegin,
                    relocateToCurrentDistance: state == GameState.AdHocRaceBegin,
                    reason: state.ToString());

                if (_enableReplayIntegration && state == GameState.AdHocRaceBegin) {
                    // also start to record the replay when in AdHocRaceBegin
                    initReplay();
                }

                break;
            case GameState.Racing:
                // A missed countdown or a layout without numbered lights goes straight to GO.
                EndGridAudio();
                RecoverExternalPacenoteSessionWhenJoiningRunningStage(
                    lastState,
                    shouldPlayExternalPacenotes);
                if (lastState == GameState.RaceBegin || lastState == GameState.CountingDown)
                {
                    if (shouldPlayExternalPacenotes && Config.Instance.PlayGoSound &&
                        _currentGame is not IGamePacenoteSourcePolicy { UseTelemetryGoSound: false }) {
                        _logger.Debug("Telemetry Go sound: game={0}, previousState={1}, lapTime={2}, distance={3}",
                            _currentGame.Name, lastState, _currentGame.GameDataReader.CurrentGameData.LapTime,
                            _currentGame.GameDataReader.CurrentGameData.LapDistance);
                        // Games that call pacenotes before Go can already have a full call
                        // queued here. The start cue must not wait behind that call, nor
                        // should playing it discard the first pacenote.
                        var sequentialGo = _currentGame is not IGamePacenoteSourcePolicy
                            { AllowLivePacenotesBeforeGo: true } &&
                            _currentGame is not IGamePacenoteSourcePolicy { UseImmediateRaceCues: true };
                        this._profileManager.PlaySystem(Constants.SYSTEM_GO, sequentialGo);
                    }

                    if (_enableReplayIntegration)
                    {
                        initReplay();
                    }

                    // start to record the video with OBS!
                    // Should try to connect to Obs when 
                    // 1. this tool started
                    // 2. game initialized
                    // 3. toggle the obs saving switch
                    if (_enableObsIntegration && !this._isReplaySession) {
                        // it's not replay session, start to record the video
                        ObsManager.Instance.StartRecording();
                    }
                    
                    var length = _currentGame.GameDataReader.CurrentGameData.TrackLength;
                    if (float.IsFinite(length) && length > 0) _currentReplayTrackLength = length;
                }
                if (shouldPlayExternalPacenotes && lastState == GameState.Paused &&
                    GamePacenoteSourcePolicy.AllowsDistancePlayback(_currentGame) &&
                    _currentGame.GameDataReader is not IGamePacenoteTimeline &&
                    _currentGame.GameDataReader is not IGameStageMetadataSource { IsPlaybackPending: true }) {
                    var distance = this._currentGame.GameDataReader.CurrentGameData.LapDistance;
                    _logger.Info("Resuming pacenotes at {0} m.", distance);
                    _externalPacenotes.Seek(distance);
                }
                break;
            case GameState.CountingDown:
                if (shouldPlayExternalPacenotes && evt.Parameters != null &&
                    evt.Parameters.TryGetValue("number", out var countdownValue) &&
                    countdownValue is int countdownNumber &&
                    countdownNumber >= 1 && countdownNumber <= Constants.SYSTEM_COUNTDOWNS.Count)
                {
                    // A grid resume also emits CountingDown, but without a number.
                    EndGridAudio();
                    this._profileManager.PlaySystem(Constants.SYSTEM_COUNTDOWNS[countdownNumber - 1],
                        _currentGame is not IGamePacenoteSourcePolicy { UseImmediateRaceCues: true });
                }
                break;
        }
    }

    private static bool ShouldPlayExternalPacenotes(IGame? game)
    {
        return game is not IGamePacenotePlaybackControl playbackControl ||
               playbackControl.EnableExternalPacenotes;
    }

    private void RecoverExternalPacenoteSessionWhenJoiningRunningStage(
        GameState previousState,
        bool shouldPlayExternalPacenotes)
    {
        if (!shouldPlayExternalPacenotes ||
            _externalPacenotes.IsStarted ||
            _currentGame == null ||
            _currentGame.GameDataReader is IGameStageMetadataSource { IsPlaybackPending: true })
        {
            return;
        }

        // A host can attach after the game has already emitted its RaceBegin or
        // AdHocRaceBegin event. The next sample then only reports Racing.
        // Restore the route at the current distance without replaying start audio.
        _logger.Info(
            "Recovering external pacenote session for running stage {0}; previous state was {1}.",
            _currentGame.Name,
            previousState);
        RefreshStageMetadata(_currentGame);
        _isReplaySession = false;
        this.onRaceBegin?.Invoke(_currentGame);
        _ = PrepareExternalPacenoteSession(
            _currentGame,
            shouldPlayExternalPacenotes: true,
            playStartSound: false,
            playMinusScript: false,
            relocateToCurrentDistance: true,
            reason: "late running-stage attachment");
    }

    private void StageMetadataChanged()
    {
        var game = _currentGame;
        if (game == null || !GameStateStageActivity.IsActive(game.GameDataReader.GameState)) return;
        var state = game.GameDataReader.GameState;
        // DiRT can replace the previous scene's route while still on the same grid.
        if (_externalPacenotes.InvalidateIfTrackChanged(game.GameDataReader.TrackName))
            StopStageSounds();
        RefreshStageMetadata(game);
        if (_enableReplayIntegration && state is GameState.Racing or GameState.Paused)
            _ = LoadBestLocalReplayAsync();
        if (game.GameDataReader is IGameStageMetadataSource { IsPlaybackPending: false } &&
            ShouldPlayExternalPacenotes(game) && !_externalPacenotes.IsStarted)
        {
            // A route can resolve while paused on the grid, or after the first
            // number has already closed the window for introductory audio.
            var grid = game.GameDataReader as IGamePreStartAudioSource;
            var onGrid = grid?.IsOnGrid ?? (state is GameState.RaceBegin or GameState.CountingDown);
            var allowIntro = onGrid && (grid == null || _gridAudio != null);
            var welcome = _recheckStageWelcome && allowIntro && Config.Instance.PlayStartAndEndSound &&
                game.GameDataReader is IGameStageMetadataSource { IsStageRestart: false };
            _recheckStageWelcome = false;
            _ = PrepareExternalPacenoteSession(game, true, playStartSound: welcome,
                playMinusScript: allowIntro, relocateToCurrentDistance: !onGrid, reason: "stage identified");
        }
    }

    private void RefreshStageMetadata(IGame game)
    {
        _trackName = game.GameDataReader.TrackName;
        _carName = game.GameDataReader.CarName;
        _carClass = game.GameDataReader.CarClass;
        this.onTrackAndCarChanged?.Invoke(game, _trackName, _carName, _carClass);
    }

    private async Task PrepareExternalPacenoteSession(
        IGame game,
        bool shouldPlayExternalPacenotes,
        bool playStartSound,
        bool playMinusScript,
        bool relocateToCurrentDistance,
        string reason)
    {
        var trackName = _trackName;
        try
        {
            if (!shouldPlayExternalPacenotes)
            {
                this.onRaceBegined?.Invoke(game);
                return;
            }

            if (playMinusScript && game.GameDataReader is IGamePreStartAudioSource)
            {
                // Keep preparing the script immediately. The grid may arrive
                // before or after this load, and the route may still change.
                var pendingWelcome = _gridAudio is { Welcome: true, Started: false };
                EndGridAudio();
                _gridAudio = new(playStartSound || pendingWelcome);
                playStartSound = playMinusScript = false;
            }

            if (game.GameDataReader is IGameStageMetadataSource { IsPlaybackPending: true })
            {
                if (playStartSound) _profileManager.PlaySystem(Constants.SYSTEM_START_STAGE, true, true);
                return;
            }

            var stage = _externalPacenotes.Ready;
            bool IsCurrent() => !_disposed && stage == _externalPacenotes.Ready && ReferenceEquals(game, _currentGame);
            var prepared = await _externalPacenotes.PrepareAsync(trackName, load: () =>
            {
                if (playStartSound)
                {
                    _profileManager.PlaySystem(Constants.SYSTEM_START_STAGE, true, true, IsCurrent);
                }

                _profileManager.StartReplaying(game, trackName);
            }, finish: () =>
            {
                if (playMinusScript)
                {
                    // Play the script calls that occur before the Go signal.
                    _profileManager.PlayMinusScript(IsCurrent);
                }

                if (relocateToCurrentDistance && GamePacenoteSourcePolicy.AllowsDistancePlayback(game))
                {
                    var data = game.GameDataReader.CurrentGameData;
                    var distance = game.GameDataReader is IGamePacenoteTimeline
                        ? (float)ScriptPosition(data.LapDistance, data.Speed) : data.LapDistance;
                    _logger.Info(
                        "Relocating pacenotes to {0} for {1} ({2}).",
                        distance,
                        game.Name,
                        reason);
                    _profileManager.ReIndex(distance);
                }
            }).ConfigureAwait(false);
            if (prepared && stage == _externalPacenotes.Ready && !_disposed && ReferenceEquals(game, _currentGame))
            {
                TryPlayGridAudio(game, stage);
                this.onRaceBegined?.Invoke(game);
            }
        }
        catch (Exception exception)
        {
            _logger.Error(
                exception,
                "Failed to prepare pacenotes for {0} on {1} ({2}).",
                game.Name,
                trackName,
                reason);
        }
    }

    private void TryPlayGridAudio(IGame game, Task<bool> stage)
    {
        if (_gridAudio is not { Started: false } intro ||
            game.GameDataReader is not IGamePreStartAudioSource { IsPreStartAudioReady: true } grid ||
            !stage.IsCompletedSuccessfully || !stage.Result) return;

        // Serialize with distance playback and seek operations. An interrupted
        // decode must not put the previous attempt's audio back into the mixer.
        bool IsCurrent() => !_disposed && _gridAudio == intro && stage == _externalPacenotes.Ready &&
            ReferenceEquals(game, _currentGame);
        _ = _externalPacenotes.DispatchAsync(stage, _ =>
        {
            // A torn telemetry read after this point must not truncate the call.
            if (intro.Started || !IsCurrent() || !grid.IsPreStartAudioReady) return;
            intro.Started = true;
            if (intro.Welcome)
                _profileManager.PlaySystem(Constants.SYSTEM_START_STAGE, true, true, IsCurrent);
            _profileManager.PlayMinusScript(IsCurrent);
        });
    }

    private void EndGridAudio()
    {
        if (_gridAudio == null) return;
        _gridAudio = null;
        _profileManager.StopSystemSounds();
    }

    private void ResetExternalPacenoteSession(bool keepResult = false)
    {
        EndGridAudio();
        _recheckStageWelcome = false;
        _pendingTimelineDistance = null;
        _externalPacenotes.Reset();
        _profileManager?.EndScriptAudio();
        if (!keepResult) StopStageSounds();
    }

    private void StopStageSounds()
    {
        BeginAudioSession();
        _profileManager?.StopStageSounds();
    }

    private void gameDataAvailabilityChangedHandler(bool obj)
    {
        if (!obj) 
        {
            // no data, data link grey out.
        }
    }

    private void PublishPacenoteDispatch(PacenotePlaybackSnapshot snapshot)
    {
        try
        {
            onPacenoteDispatched?.Invoke(snapshot);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Pacenote dispatch listener failed.");
        }
    }

    private void newGameDataEventHander(GameData oldData, GameData msg)
    {
        if (float.IsFinite(msg.TrackLength) && msg.TrackLength > 0)
        {
            _currentReplayTrackLength = msg.TrackLength;
        }

        var game = _currentGame;
        var stage = _externalPacenotes.Ready;
        var session = Volatile.Read(ref _audioSession);
        var isRacing = game?.GameDataReader.GameState == GameState.Racing;
        if (_enableReplayIntegration && isRacing)
        {
            // Keep the current-run lookup in sync before dashboards consume this packet.
            TraceReplaySample(msg);
        }

        // TODO: update UI and Overlay telemetry data
        this.onNewGameData?.Invoke(game, msg);
        if (!isRacing && _gridAudio != null) TryPlayGridAudio(game, stage);
        if (game?.GameDataReader is IGamePacenoteTimeline { IsSeeking: true } &&
            ShouldPlayExternalPacenotes(game) && GamePacenoteSourcePolicy.AllowsDistancePlayback(game))
        {
            // Drop queued audio once and retain only the last seek, including
            // changes made while paused. A plain resume keeps the cursor intact.
            if (!_pendingTimelineDistance.HasValue)
            {
                StopStageSounds();
                _logger.Debug("Repositioning pacenotes after a timeline jump at {0} m.", msg.LapDistance);
            }
            _pendingTimelineDistance = msg.LapDistance;
            return;
        }
        if (!isRacing || !ShouldPlayExternalPacenotes(game) ||
            !GamePacenoteSourcePolicy.AllowsDistancePlayback(game) ||
            game.GameDataReader is IGameStageMetadataSource { IsPlaybackPending: true })
        {
            return;
        }

        var distance = msg.LapDistance;
        var speed = msg.Speed;
        if (_pendingTimelineDistance is { } landing)
        {
            if (!stage.IsCompletedSuccessfully || !stage.Result)
            {
                _pendingTimelineDistance = distance;
                return;
            }
            // A paused seek may report zero speed. Apply read-ahead with the
            // first running sample, keeping calls exactly on the landing marker.
            _externalPacenotes.Seek((float)ScriptPosition(landing, speed));
            _pendingTimelineDistance = null;
        }
        bool IsCurrent() => !_disposed && ReferenceEquals(_currentGame, game) &&
            stage == _externalPacenotes.Ready && session == Volatile.Read(ref _audioSession) &&
            game.GameDataReader.GameState == GameState.Racing;
        _ = _externalPacenotes.DispatchAsync(stage, seek =>
        {
            if (!IsCurrent()) return;
            if (seek.HasValue) _profileManager.ReIndex(seek.Value);
            if (game.GameDataReader is IGamePreStartAudioSource) _profileManager.SkipMinusScript();
            PlayDistancePacenote(distance, speed, IsCurrent);
        });
    }

    internal static float RequiredCallSpeed(float manual, float duration, float metersPerSecond, double remainingMeters)
    {
        if (!(remainingMeters > 0 && metersPerSecond > 0)) return manual;
        return (float)Math.Max(manual, duration * metersPerSecond / remainingMeters);
    }

    private double ScriptPosition(float distance, float speed)
    {
        var metersPerSecond = speed / 3.6f;
        var point = distance - metersPerSecond * _scriptTiming;
        if (_profileManager.CurrentScriptReader?.IsDynamic == true)
            point += metersPerSecond * Config.Instance.ScriptMode_PlaySecondsAdvanced;
        return point - _playpointAdjust;
    }

    internal void PlayDistancePacenote(float distance, float speed, Func<bool> isCurrent = null)
    {
        var audio = _profileManager.CurrentAudioFile;
        if (audio == null) return;
        var metersPerSecond = speed / 3.6f;
        var playPoint = audio.Distance;
        var currentPoint = ScriptPosition(distance, speed);
        if (!(currentPoint >= playPoint)) return;

        // The dynamic cap applies to the final speed, not to a multiplier of the manual setting.
        _profileManager.CurrentPlaySpeed = Config.Instance.UseDynamicPlaybackSpeed && _profileManager.NextAudioFile is { } next
            ? RequiredCallSpeed(_playbackSpd, audio.Sound.Duration, metersPerSecond, next.Distance - currentPoint)
            : _playbackSpd;
        if (Config.Instance.UseDynamicVolume)
            _profileManager.CurrentTension = speed / 200f;

        _logger.Trace("Play sound at {0} because current point is {1} and calculated play point is {2}", distance, currentPoint, playPoint);
        if (_profileManager.PlayScriptCall(beforeStart: false, isCurrent) &&
            audio.PacenoteRecord is { } record)
            PublishPacenoteDispatch(PacenotePlaybackSnapshot.FromRecord(record, "script", _profileManager.CurrentScriptPath));
    }

    private void livePacenoteHandler(LivePacenoteEvent evt)
    {
        var game = _currentGame;
        if (game is null || !ShouldPlayExternalPacenotes(game))
        {
            return;
        }

        var source = game.GameDataReader as ILivePacenoteAvailability;
        var connection = source?.LivePacenoteSession;
        if (source != null && connection == null) return;

        var preparation = _externalPacenotes.Ready;
        var session = Volatile.Read(ref _audioSession);
        bool IsCurrentSource() => !_disposed && ReferenceEquals(_currentGame, game) &&
            ReferenceEquals(connection, source?.LivePacenoteSession) &&
            preparation == _externalPacenotes.Ready && session == Volatile.Read(ref _audioSession) &&
            ShouldPlayExternalPacenotes(game);
        if (!string.IsNullOrWhiteSpace(evt.SystemSoundToken))
        {
            if (!RaceStartPlaybackPolicy.AllowsLiveSound(evt.SystemSoundToken,
                    Config.Instance.PlayStartAndEndSound, Config.Instance.PlayGoSound))
            {
                return;
            }

            _profileManager.PlaySystem(evt.SystemSoundToken, evt.SystemSoundSequential,
                isSystem: evt.SystemSoundToken == Constants.SYSTEM_START_STAGE, IsCurrentSource);
            return;
        }

        var state = game.GameDataReader.GameState;
        if (!GamePacenoteSourcePolicy.AllowsLivePlayback(game, state) || evt.Record.Pacenotes.Count == 0)
        {
            _logger.Debug("Live pacenote rejected: game={0}, resource={1}, state={2}, tokens={3}",
                game.Name, evt.SourceResourceName, game.GameDataReader.GameState, evt.Record.Pacenotes.Count);
            return;
        }

        // Reconnecting may leave both the stage and its preparation task unchanged.
        bool IsCurrentStage() => IsCurrentSource() &&
                                 GamePacenoteSourcePolicy.AllowsLivePlayback(game, game.GameDataReader.GameState);
        async Task DispatchLivePacenote()
        {
            try
            {
                // An opted-in voice-only source has no race-begin event to complete preparation.
                if (state != GameState.Unknown && game is IGamePacenoteSourcePolicy { AllowLivePacenotesBeforeGo: true } &&
                    !await preparation.ConfigureAwait(false)) return;
                if (!IsCurrentStage()) return;

                // Reapply the current manual rate if a scripted call or a settings change altered the cap.
                _profileManager.CurrentPlaySpeed = _playbackSpd;
                if (_profileManager.PlayLivePacenote(evt.Record, IsCurrentStage))
                {
                    _logger.Debug("Live pacenote played: game={0}, resource={1}, state={2}",
                        game.Name, evt.SourceResourceName, game.GameDataReader.GameState);
                    PublishPacenoteDispatch(PacenotePlaybackSnapshot.FromRecord(
                        evt.DisplayRecord ?? evt.Record,
                        "live",
                        stageId: evt.StageId) with { GroupId = evt.DisplayGroupId });
                }
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Failed to play live pacenote {0} for {1}.", evt.Id, game.Name);
            }
        }

        _ = _externalPacenotes.DispatchLiveAsync(preparation, DispatchLivePacenote);
    }

    private void carDamagedEventHandler(CarDamageEvent evt)
    {
        var session = Volatile.Read(ref _audioSession);
        if (_disposed || !ShouldPlayExternalPacenotes(_currentGame))
        {
            return;
        }

        if (!CarDamageSystemSoundResolver.TryResolve(evt, out var systemSound))
        {
            return;
        }

        if (systemSound.RequiresDamageSoundEnabled && !Config.Instance.PlayCollisionSound)
        {
            return;
        }

        if (!TryAcquireDamageSoundCooldown(systemSound))
        {
            return;
        }

        if (_damageSoundPlaybackQueue == null ||
            !_damageSoundPlaybackQueue.TryEnqueue(systemSound.Token, session))
        {
            _logger.Warn("Damage sound queue is unavailable or full; dropping {0}.", systemSound.Token);
        }
    }

    private void StartDamageSoundPlaybackQueue()
    {
        _damageSoundPlaybackQueue ??= new DamageSoundPlaybackQueue(
            PlayDamageSystemSound,
            session => session == Volatile.Read(ref _audioSession),
            (token, exception) =>
                _logger.Error(exception, "Failed to play queued damage sound {0}.", token));
    }

    private void PlayDamageSystemSound(string token, long session)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            _profileManager.PlaySystem(token, false, false, () =>
                !_disposed && session == Volatile.Read(ref _audioSession));
        }
        finally
        {
            stopwatch.Stop();
            if (stopwatch.ElapsedMilliseconds >= 100)
            {
                _logger.Warn(
                    "Preparing queued damage sound {0} took {1} ms.",
                    token,
                    stopwatch.ElapsedMilliseconds);
            }
        }
    }

    private bool TryAcquireDamageSoundCooldown(CarDamageSystemSound systemSound)
    {
        var cooldown = systemSound.CooldownKey switch
        {
            "collision" => CollisionSoundCooldown,
            _ when systemSound.CooldownKey.StartsWith("mechanical:", StringComparison.Ordinal) => MechanicalDamageSoundCooldown,
            _ => TimeSpan.Zero
        };
        if (cooldown == TimeSpan.Zero)
        {
            return true;
        }

        var now = DateTime.UtcNow;
        lock (_damageSoundCooldownLock)
        {
            if (_lastDamageSoundUtc.TryGetValue(systemSound.CooldownKey, out var previous) &&
                now - previous < cooldown)
            {
                return false;
            }

            _lastDamageSoundUtc[systemSound.CooldownKey] = now;
            return true;
        }
    }

    private void BeginAudioSession()
    {
        Interlocked.Increment(ref _audioSession);
        lock (_damageSoundCooldownLock)
        {
            _lastDamageSoundUtc.Clear();
        }
    }

    private void carResetHandler() {
        if (!ShouldPlayExternalPacenotes(_currentGame) ||
            _currentGame.GameDataReader is IGamePacenoteTimeline { IsSeeking: true })
        {
            return;
        }

        var distance = this._currentGame.GameDataReader.CurrentGameData.LapDistance;
        _logger.Info("Relocating pacenotes after car reset to {0} m.", distance);
        _externalPacenotes.Seek(distance);
        StopStageSounds();
    }

#endregion


#region Replay
    private void initReplay() {
        this.ReplayDetailsPerCheckpoints.Clear();
        this.ReplayDetailsPerTimes.Clear();
        this.ReplayDetailsPerCheckpoints.Add(new ReplayDetailsPerCheckpoint() {
            checkpoint = 0,
            time = 0,
            distance = 0
        });
        this.ReplayDetailsPerTimes.Add(new ReplayDetailsPerTime() {
            time = 0,
            distance = 0,
            timestamp = 0,
        });
        InvalidateCurrentReplayLookup();
        _ = LoadBestLocalReplayAsync();
    }

    private void ResetBestLocalReplay()
    {
        // The grid can precede the next replay lookup by minutes. Also invalidate
        // a late lookup from a previous attempt on the same course in the same car.
        Interlocked.Increment(ref _bestReplayRequest);
        if (BestLocalReplay == null) return;
        BestLocalReplay = null;
        BestLocalReplayDetailsPerCheckpoints = [];
        BestLocalReplayDetailsPerTimes = [];
        InvalidateBestLocalReplayLookup();
        onLocalReplayLoaded?.Invoke(false);
    }

    private async Task LoadBestLocalReplayAsync()
    {
        var request = Interlocked.Increment(ref _bestReplayRequest);
        var identity = (CurrentGame, _trackName, _carClass, _carName);
        bool IsCurrent() => !_disposed && request == Volatile.Read(ref _bestReplayRequest) &&
            identity == (CurrentGame, _trackName, _carClass, _carName);
        Replay replay = null;
        List<ReplayDetailsPerTime> times = [];
        List<ReplayDetailsPerCheckpoint> checkpoints = [];
        try
        {
            replay = await ReplayManager.Instance.GetBestReplay(identity.CurrentGame, identity._trackName, identity._carClass, identity._carName);
            if (!IsCurrent()) return;
            if (replay != null)
            {
                checkpoints = await ReplayManager.Instance.getReplayDetailsPerCheckpoint(replay.id);
                times = await ReplayManager.Instance.getReplayDetailsPerTime(replay.id);
            }
        }
        catch (Exception error)
        {
            _logger.Warn(error, "Could not load the best local replay for {0}.", identity._trackName);
        }
        if (!IsCurrent()) return;
        // Imported runs can have a complete timeline without checkpoint rows.
        BestLocalReplayDetailsPerCheckpoints = times.Count > 0 ? checkpoints : [];
        BestLocalReplayDetailsPerTimes = times;
        BestLocalReplay = times.Count > 0 ? replay : null;
        InvalidateBestLocalReplayLookup();
        onLocalReplayLoaded?.Invoke(BestLocalReplay != null);
    }
    internal static bool IsReplaySampleDue(float time, float? previousTime, int intervalMilliseconds) =>
        previousTime is null || (int)(time * 1000) / Math.Max(1, intervalMilliseconds) >
        (int)(previousTime.Value * 1000) / Math.Max(1, intervalMilliseconds);

    private void TraceReplaySample(GameData msg) {
        var replaySaveInterval = Math.Max(1, Config.Instance.ReplaySaveInterval);
        var replaySaveGranularity = Math.Max(1, Config.Instance.ReplaySaveGranularity);

        if (Config.Instance.ReplaySaveWithoutInterval || IsReplaySampleDue(msg.LapTime,
            this.ReplayDetailsPerTimes.Count == 0 ? null : this.ReplayDetailsPerTimes[^1].time, replaySaveInterval))
        {
            this.ReplayDetailsPerTimes.Add(CreateReplayDetailsPerTime(msg, Config.Instance.ReplaySave));
            InvalidateCurrentReplayLookup();
        }

        if (Config.Instance.ReplaySave)
            RecordCheckpoint(ReplayDetailsPerCheckpoints, msg, replaySaveGranularity);
    }

    internal static void RecordCheckpoint(List<ReplayDetailsPerCheckpoint> details, GameData msg, int granularity)
    {
        if (granularity <= 0 || !float.IsFinite(msg.TrackLength) || msg.TrackLength <= 0 ||
            !float.IsFinite(msg.LapDistance) || msg.LapDistance < 0 || msg.LapDistance >= msg.TrackLength ||
            !float.IsFinite(msg.LapTime) || msg.LapTime < 0) return;

        // The first frame can be mid-stage. Gaps and reversing must not create
        // duplicate or out-of-order checkpoint IDs.
        int index = (int)((double)msg.LapDistance * granularity / msg.TrackLength);
        if (details.Count > 0 && index <= details[^1].checkpoint) return;
        details.Add(new ReplayDetailsPerCheckpoint { checkpoint = index, time = msg.LapTime, distance = msg.LapDistance });
    }

    internal static ReplayDetailsPerTime CreateReplayDetailsPerTime(GameData msg, bool includeTelemetry) {
        var detail = new ReplayDetailsPerTime()
        {
            time = msg.LapTime,
            distance = msg.LapDistance,
            timestamp = msg.TimeStamp.Ticks
        };

        if (!includeTelemetry) {
            return detail;
        }

        detail.speed = msg.Speed;
        detail.rpm = msg.RPM;
        detail.gear = msg.Gear;
        detail.throttle = msg.Throttle;
        detail.brake = msg.Brake;
        detail.clutch = msg.Clutch;
        detail.handbrake = msg.HandBrake;
        detail.completion_rate = msg.CompletionRate;
        detail.steering = msg.Steering;
        detail.max_gears = msg.MaxGears;
        detail.max_rpm = msg.MaxRPM;
        detail.pos_x = msg.PosX;
        detail.pos_y = msg.PosY;
        detail.pos_z = msg.PosZ;
        detail.g_long = msg.G_long;
        detail.g_lat = msg.G_lat;
        detail.suspension_rear_left = msg.SuspensionRearLeft;
        detail.suspension_rear_right = msg.SuspensionRearRight;
        detail.suspension_front_left = msg.SuspensionFrontLeft;
        detail.suspension_front_right = msg.SuspensionFrontRight;
        detail.suspension_speed_rear_left = msg.SuspensionSpeedRearLeft;
        detail.suspension_speed_rear_right = msg.SuspensionSpeedRearRight;
        detail.suspension_speed_front_left = msg.SuspensionSpeedFrontLeft;
        detail.suspension_speed_front_right = msg.SuspensionSpeedFrontRight;
        detail.brake_temp_rear_left = msg.BrakeTempRearLeft;
        detail.brake_temp_rear_right = msg.BrakeTempRearRight;
        detail.brake_temp_front_left = msg.BrakeTempFrontLeft;
        detail.brake_temp_front_right = msg.BrakeTempFrontRight;
        return detail;
    }

    private void saveReplay(GameStateChangeEvent evt) {
        if (RaceEndPlaybackPolicy.TryGetReplayFinishTime(evt, out var finishTime)) {
            // Video recording can be enabled independently of telemetry saving.
            var videoPath = _enableObsIntegration ? ObsManager.Instance.StopRecording() : string.Empty;
            if (Config.Instance.ReplaySave) {
                var replay = new Replay();
                replay.car = this._carName;
                replay.track = this._trackName;
                replay.checkpoints = Math.Max(1, Config.Instance.ReplaySaveGranularity);
                replay.date = DateTime.UtcNow;
                replay.locked = false;
                replay.track_length = GetCurrentReplayTrackLength();
                replay.finish_time = finishTime;
                replay.retired = false;
                replay.car_class = this._carClass;
                replay.comment = "";
                replay.video_path = videoPath;
                replay.video_begin_timestamp = !string.IsNullOrEmpty(videoPath)
                    ? this._obsStartTimestamp
                    : 0;
                _ = ReplayManager.Instance.SaveReplayAsync(CurrentGame, replay, this.ReplayDetailsPerTimes, this.ReplayDetailsPerCheckpoints);
            }
        } else if (_enableObsIntegration) {
            // Abnormal/unknown result, or a finish cue without an official result time.
            ObsManager.Instance.AbnormallyStopRecording();
        }
    }

    public float GetDelta(float distance) {
        float time = GetCurrentReplayLookup().GetTimeByDistance(distance);
        float bestTime = GetBestTimeByDistance(distance);
        return time - bestTime;
    }

    public float GetDeltaByDistanceAndTime(float distance, float time) {
        float bestTime = GetBestTimeByDistance(distance);
        return time - bestTime;
    }

    public float GetDeltaByCheckpoint(int checkpoint) {
        if (ReplayDetailsPerCheckpoints.Count == 0 || BestLocalReplayDetailsPerCheckpoints.Count == 0) return 0;
        float time = GetTimeByCheckpoint(ReplayDetailsPerCheckpoints, checkpoint);
        float bestTime = GetTimeByCheckpoint(BestLocalReplayDetailsPerCheckpoints, checkpoint);
        return time - bestTime;
    }

    public float GetTimeByDistance(float distance) {
        return GetCurrentReplayLookup().GetTimeByDistance(distance);
    }

    public float GetBestTimeByDistance(float distance) {
        var bestLookup = GetBestLocalReplayLookup();
        var bestTrackLength = ReplayComparisonCalculator.GetReferenceTrackLength(this.BestLocalReplay, bestLookup);
        var bestDistance = ReplayComparisonCalculator.MapCurrentDistanceToReferenceDistance(
            distance,
            GetCurrentReplayTrackLength(),
            bestTrackLength);
        return bestLookup.GetTimeByDistance(bestDistance);
    }

    public float GetBestDistanceByTime(float time) {
        var bestLookup = GetBestLocalReplayLookup();
        var bestTrackLength = ReplayComparisonCalculator.GetReferenceTrackLength(this.BestLocalReplay, bestLookup);
        var bestDistance = bestLookup.GetDistanceByTime(time);
        return ReplayComparisonCalculator.MapReferenceDistanceToCurrentDistance(
            bestDistance,
            GetCurrentReplayTrackLength(),
            bestTrackLength);
    }

    public ReplayComparisonSnapshot GetReplayComparison(GameData currentData) {
        if (this.BestLocalReplay == null || this.BestLocalReplayDetailsPerTimes.Count == 0) {
            return ReplayComparisonSnapshot.Unavailable;
        }

        return ReplayComparisonCalculator.Create(
            currentData,
            this.BestLocalReplay,
            GetBestLocalReplayLookup());
    }

    private void InvalidateCurrentReplayLookup() {
        _currentReplayLookupCount = -1;
    }

    private void InvalidateBestLocalReplayLookup() {
        _bestLocalReplayLookupCount = -1;
    }

    private ReplayTimelineLookup GetCurrentReplayLookup() {
        if (_currentReplayLookup == null || _currentReplayLookupCount != this.ReplayDetailsPerTimes.Count) {
            _currentReplayLookup = ReplayTimelineLookup.From(this.ReplayDetailsPerTimes);
            _currentReplayLookupCount = this.ReplayDetailsPerTimes.Count;
        }

        return _currentReplayLookup;
    }

    private ReplayTimelineLookup GetBestLocalReplayLookup() {
        if (_bestLocalReplayLookup == null || _bestLocalReplayLookupCount != this.BestLocalReplayDetailsPerTimes.Count) {
            _bestLocalReplayLookup = ReplayTimelineLookup.From(
                this.BestLocalReplayDetailsPerTimes,
                ReplayComparisonCalculator.CreateTerminalSample(this.BestLocalReplay));
            _bestLocalReplayLookupCount = this.BestLocalReplayDetailsPerTimes.Count;
        }

        return _bestLocalReplayLookup;
    }

    private float GetCurrentReplayTrackLength() {
        if (float.IsFinite(_currentReplayTrackLength) && _currentReplayTrackLength > 0) {
            return _currentReplayTrackLength;
        }

        return 0;
    }

    internal static float GetTimeByCheckpoint(List<ReplayDetailsPerCheckpoint> details, int checkpoint)
    {
        if (details.Count == 0 || checkpoint < details[0].checkpoint) return 0;
        if (checkpoint >= details[^1].checkpoint) return details[^1].time;

        int lo = 0, hi = details.Count - 1;
        while (hi - lo > 1)
        {
            int mid = lo + (hi - lo) / 2;
            if (details[mid].checkpoint <= checkpoint) lo = mid;
            else hi = mid;
        }
        var a = details[lo];
        var b = details[hi];
        return a.time + (b.time - a.time) * (checkpoint - a.checkpoint) / (b.checkpoint - a.checkpoint);
    }
#endregion

    public PrerequisitesCheckResult CheckPrerequisite(IGame game)
    {
        var checkResult = _runtime.Prerequisites.Check(game);
        switch (checkResult.Code)
        {
            case PrerequisitesCheckResultCode.PORT_NOT_OPEN:
                

                break;
            case PrerequisitesCheckResultCode.PORT_NOT_MATCH:
                

                break;
            case PrerequisitesCheckResultCode.GAME_NOT_INSTALLED:
                break;
        }
        return checkResult;
    }

    public void ForceFixPrerequisite(IGame game)
    {
        _runtime.Prerequisites.ForceFix(game);
    }

#endregion

#region Sets

    public async Task<bool> SetGame(IGame game)
    {
        bool gameRunning = false;
        uninitializeGame(_currentGame);
        // IsWatchedProcessRunning uses the watcher's configured window-title match, so this
        // compensation only starts after the game's window is visible enough to identify.
        // GameOverlayManager then waits for a usable HWND before creating the overlay.
        Process watchedProcess = _processWatcher?.IsWatchedProcessRunning(game.Executable, game.WindowTitle);
        if (watchedProcess != null) {
            game.IsRunning = true;
            this.onGameStarted?.Invoke(game, watchedProcess);
            gameRunning = true;
        }

        this._currentGame = game;

        if (!game.IsRunning && game.GameDataReader.RequiresRunningGame)
        {
            _logger.Info("Waiting for {0} to start before initializing its data reader.", game.Name);
            return gameRunning;
        }

        _logger.Info("Game selection changed to {0}, trying to initialize it.", this._currentGame.Name);
        initializeGame(_currentGame);
        return gameRunning;
    }

    public bool ActivateGame(IGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!ReferenceEquals(_currentGame, game))
        {
            uninitializeGame(_currentGame);
            _currentGame = game;
        }

        game.IsRunning = true;
        _logger.Info("Activating shared game session for {0}.", game.Name);
        initializeGame(game);
        return game.IsInitialized;
    }

    public void DeactivateCurrentGame()
    {
        if (_currentGame == null)
        {
            return;
        }

        _currentGame.IsRunning = false;
        if (!_currentGame.IsInitialized)
        {
            return;
        }

        uninitializeGame(_currentGame);
    }

    public void SetFromConfiguration() {
        this.SetProfile(Config.Instance.UI_SelectedProfile);
        SetOutputDevice(Config.Instance.UI_SelectedPlaybackDevice, rememberSelection: false);
        this.ApplyConfiguredCodriver();
        this.SetPlaybackGainDb(Config.Instance.UI_PlaybackGainDb);
        this.SetPlayBackSpeed(Config.Instance.UI_PlaybackSpeed);
        this.SetPlaybackAdjustSeconds((float)Config.Instance.UI_PlaybackAdjustSeconds);
        // this.SetGame(Config.Instance.UI_SelectedGame);
    }

    private void ApplyConfiguredCodriver() {
        var codriverInfos = this.CoDriverPackages.Select(package => package.Info).ToList();
        var codriverIndex = CoDriverSelectionIdentity.ResolveIndex(
            codriverInfos,
            Config.Instance.UI_SelectedAudioPackageIdentity,
            Config.Instance.UI_SelectedAudioPackage);

        if (codriverIndex < 0 && codriverInfos.Count > 0)
        {
            codriverIndex = 0;
        }

        if (codriverIndex >= 0)
        {
            this.SetCodriver(codriverIndex);
            var selectedIdentity = CoDriverSelectionIdentity.Create(codriverInfos[codriverIndex]);
            var needsMigration = Config.Instance.UI_SelectedAudioPackage != codriverIndex ||
                                 !string.Equals(
                                     Config.Instance.UI_SelectedAudioPackageIdentity,
                                     selectedIdentity,
                                     StringComparison.OrdinalIgnoreCase);

            if (needsMigration)
            {
                Config.Instance.UI_SelectedAudioPackage = codriverIndex;
                Config.Instance.UI_SelectedAudioPackageIdentity = selectedIdentity;
                Config.Instance.SaveUserConfig();
            }
        }
        else
        {
            this._profileManager.CurrentCoDriverSoundPackagePath = string.Empty;
        }
    }

    public void SetGame(int gameIndex) {
        if (Games.Count == 0) return;
        if (gameIndex < 0 || gameIndex >= Games.Count) gameIndex = 0;
        _ = SetGame(Games[gameIndex]);
    }

    public void SetProfile(int profileIndex) {
        if (this.Profiles.Count == 0)
        {
            _logger.Warn("No profiles are available for selection.");
            return;
        }

        if (profileIndex < this.Profiles.Count && profileIndex >= 0)
            this._profileManager.CurrentProfile = Path.GetFileName(
                Path.TrimEndingDirectorySeparator(this.Profiles[profileIndex]));
        else
            this._profileManager.CurrentProfile = Path.GetFileName(
                Path.TrimEndingDirectorySeparator(this.Profiles.First()));
    }

    internal void InitializeAudioDevices(ProfileManager manager, IReadOnlyList<AudioOutputDeviceInfo> devices)
    {
        _profileManager = manager;
        _outputDevices = devices.ToList();
    }

    public void SetOutputDevice(int outputDeviceIndex) =>
        SetOutputDevice(outputDeviceIndex, rememberSelection: true);

    private bool SetOutputDevice(int index, bool rememberSelection)
    {
        lock (_audioDeviceSync)
        {
            _audioOutputRequested = true;
            if (_disposed || _outputDevices.Count == 0) return false;
            if (index < 0 || index >= _outputDevices.Count) index = 0;
            var device = _outputDevices[index];
            try
            {
                _profileManager.SetCurrentPlayDevice(device, index);
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Could not start audio output {0}.", device.Name);
                return false;
            }

            Config.Instance.UI_SelectedPlaybackDevice = index;
            if (rememberSelection || string.IsNullOrWhiteSpace(Config.Instance.UI_SelectedPlaybackDeviceId))
                Config.Instance.UI_SelectedPlaybackDeviceId = device.Id;
            return true;
        }
    }

    internal bool TrySelectOutputDevice(string id)
    {
        lock (_audioDeviceSync)
        {
            // Resolve inside the same lock as the switch. HDMI hotplug can reorder the list.
            var index = _outputDevices.FindIndex(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            var previousIndex = Config.Instance.UI_SelectedPlaybackDevice;
            var previousId = Config.Instance.UI_SelectedPlaybackDeviceId;
            if (!SetOutputDevice(index, rememberSelection: true)) return false;
            try
            {
                Config.Instance.SaveUserConfig();
                return true;
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Failed to persist the selected output device.");
                Config.Instance.UI_SelectedPlaybackDeviceId = previousId;
                SetOutputDevice(previousIndex, rememberSelection: false);
                return false;
            }
        }
    }

    private void StartAudioOutputDeviceMonitor()
    {
        if (_audioOutputDeviceEnumerator is not IAudioOutputDeviceChangeDetector detector ||
            _audioDeviceMonitorTask != null)
        {
            return;
        }

        _audioDeviceMonitorCancellation = new CancellationTokenSource();
        _audioDeviceMonitorTask = Task.Run(
            () => MonitorAudioOutputDevicesAsync(
                detector,
                _audioDeviceMonitorCancellation.Token));
    }

    private async Task MonitorAudioOutputDevicesAsync(
        IAudioOutputDeviceChangeDetector detector,
        CancellationToken cancellationToken)
    {
        // Start WASAPI with the list actually used at startup, so hotplug during
        // initialization cannot be mistaken for an already-applied change.
        string fingerprint = detector is WasapiAudioOutputDeviceEnumerator
            ? AudioOutputDeviceFingerprint.Create(_outputDevices)
            : null;
        var retry = false;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            do
            {
                try
                {
                    var next = await detector.GetDeviceChangeFingerprintAsync(cancellationToken).ConfigureAwait(false);
                    if (fingerprint == null && detector.RequiresPlaybackStopBeforeRefresh && _outputDevices.Count > 0)
                        fingerprint = next;
                    if (retry || !string.Equals(fingerprint, next, StringComparison.Ordinal) || NeedsAudioRecovery())
                    {
                        retry = !RefreshAudioOutputDevices(detector.RequiresPlaybackStopBeforeRefresh);
                        if (!retry) fingerprint = next;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.Warn(exception, "Audio device check failed. Will retry on the next check.");
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal bool NeedsAudioRecovery()
    {
        lock (_audioDeviceSync)
        {
            return _audioOutputRequested && _outputDevices.Count > 0 &&
                   _profileManager?.Player?.Status.IsActive != true;
        }
    }

    internal bool RefreshAudioOutputDevices(bool stopPlaybackBeforeRefresh)
    {
        lock (_audioDeviceSync)
        {
            if (_disposed || _profileManager == null)
            {
                return false;
            }

            var previousDevice = _profileManager.CurrentPlayDevice;
            if (stopPlaybackBeforeRefresh)
            {
                _profileManager.StopCurrentAudioOutput();
            }

            IReadOnlyList<AudioOutputDeviceInfo> refreshedDevices;
            try
            {
                refreshedDevices = _audioOutputDeviceEnumerator
                    .EnumerateActiveRenderDevices();
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Failed to refresh audio output devices.");
                TryRestoreAudioOutput(previousDevice);
                return false;
            }

            var devicesChanged = AudioOutputDeviceFingerprint.Create(_outputDevices) !=
                                 AudioOutputDeviceFingerprint.Create(refreshedDevices);
            _outputDevices = refreshedDevices.ToList();
            var selectedIndex = FindRefreshedOutputDeviceIndex(
                refreshedDevices, previousDevice, Config.Instance.UI_SelectedPlaybackDeviceId);
            var selectedDevice = selectedIndex >= 0 ? refreshedDevices[selectedIndex] : null;
            var reopen = selectedDevice != null && (stopPlaybackBeforeRefresh ||
                RequiresNewPlayer(previousDevice, selectedDevice, _profileManager.Player?.Status.IsActive == true));

            if (selectedDevice == null)
            {
                if (!stopPlaybackBeforeRefresh) _profileManager.StopCurrentAudioOutput();
            }
            else if (reopen)
            {
                try
                {
                    _profileManager.SetCurrentPlayDevice(selectedDevice, selectedIndex);
                }
                catch (Exception exception)
                {
                    _logger.Error(exception, "Failed to reopen audio output {0}. Will retry.", selectedDevice.Name);
                    // Keep the new choices visible even when one receiver isn't ready yet.
                    if (devicesChanged) onOutputDevicesChanged?.Invoke();
                    return false;
                }
            }

            // Only an explicit user selection replaces the saved endpoint. A
            // temporary fallback while a monitor is asleep must not replace it.
            Config.Instance.UI_SelectedPlaybackDevice = selectedIndex;
            if (reopen || devicesChanged)
                onOutputDevicesChanged?.Invoke();
            return true;
        }
    }

    internal static bool RequiresNewPlayer(AudioOutputDeviceInfo previous, AudioOutputDeviceInfo selected, bool active) =>
        !active || previous == null ||
        !string.Equals(previous.Id, selected.Id, StringComparison.OrdinalIgnoreCase) ||
        previous.DeviceFormat != selected.DeviceFormat;

    internal static int FindRefreshedOutputDeviceIndex(
        IReadOnlyList<AudioOutputDeviceInfo> devices,
        AudioOutputDeviceInfo previousDevice,
        string preferredId = null)
    {
        if (devices.Count == 0)
        {
            return -1;
        }

        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            for (var i = 0; i < devices.Count; i++)
                if (string.Equals(devices[i].Id, preferredId, StringComparison.OrdinalIgnoreCase))
                    return i;
        }

        var selectedIndex = previousDevice == null
            ? -1
            : devices.ToList().FindIndex(device =>
                string.Equals(device.Id, previousDevice.Id, StringComparison.OrdinalIgnoreCase));
        if (selectedIndex < 0 && previousDevice != null)
        {
            selectedIndex = devices.ToList().FindIndex(device =>
                string.Equals(
                    device.Name,
                    previousDevice.Name,
                    StringComparison.OrdinalIgnoreCase));
        }

        if (selectedIndex < 0)
        {
            selectedIndex = devices.ToList().FindIndex(device => device.IsDefault);
        }

        return selectedIndex >= 0 ? selectedIndex : 0;
    }

    private void TryRestoreAudioOutput(AudioOutputDeviceInfo previousDevice)
    {
        if (previousDevice == null || _profileManager.Player != null)
        {
            return;
        }

        var previousIndex = _outputDevices.FindIndex(device =>
            string.Equals(device.Id, previousDevice.Id, StringComparison.Ordinal));
        try
        {
            _profileManager.SetCurrentPlayDevice(
                previousDevice,
                previousIndex >= 0 ? previousIndex : 0);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Failed to restore the previous audio output.");
        }
    }

    public bool TrySetCodriver(string selectionIdentity)
    {
        // Refresh replaces the whole list. Resolve the identity and use the package
        // from that same list so a reorder cannot select an unrelated voice.
        var packages = CoDriverPackages;
        var index = CoDriverSelectionIdentity.ResolveIndex(
            packages.Select(package => package.Info).ToList(), selectionIdentity, -1);
        return index >= 0 && ApplyCodriver(packages[index]);
    }

    public void SetCodriver(int codriverIndex) {
        var packages = CoDriverPackages;
        if (packages.Count == 0)
        {
            _logger.Warn("No codriver packages are available for selection.");
            return;
        }

        var selectedIndex = (uint)codriverIndex < (uint)packages.Count ? codriverIndex : 0;
        ApplyCodriver(packages[selectedIndex]);
    }

    // A tray or Home selection can arrive while the uninstall confirmation is open
    // or while a refresh is loading other voices. Reserve only the affected path.
    internal void BeginCoDriverRemoval(CoDriverPackage package)
    {
        lock (_codriverSelectionLock)
        {
            var path = package.Info.Path;
            if (_uninstallingCoDriver != null || _profileManager == null ||
                !_profileManager.CoDriverPackages.TryGetValue(path, out var current) || !ReferenceEquals(current, package))
                throw new InvalidDataException("The installed voice pack has changed.");
            if (_profileManager.CurrentCoDriverSoundPackageInfo is not { } selected ||
                ReferenceEquals(selected, package.Info))
                throw new CoDriverInUseException();
            _uninstallingCoDriver = path;
        }
    }

    internal void EndCoDriverRemoval()
    {
        lock (_codriverSelectionLock) _uninstallingCoDriver = null;
    }

    private bool ApplyCodriver(CoDriverPackage selected)
    {
        var path = selected.Info.Path;
        lock (_codriverSelectionLock)
        {
            if (_profileManager == null || string.IsNullOrWhiteSpace(path) ||
                string.Equals(path, _uninstallingCoDriver,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
                !_profileManager.CoDriverPackages.TryGetValue(path, out var loaded) ||
                !ReferenceEquals(loaded, selected)) return false;
            _profileManager.CurrentCoDriverSoundPackagePath = path;
        }
        _profileManager.PrepareExampleAudio();
        return true;
    }

    public void SetPlayBackSpeed(float speed) {
        _playbackSpd = float.IsFinite(speed) && speed > 0 ? Math.Clamp(speed, 0.5f, 1.5f) : 1f;
        // Live pacenotes don't go through the scripted stage's speed calculation.
        if (_profileManager != null) _profileManager.CurrentPlaySpeed = _playbackSpd;
    }

    public void SetPlaybackAdjustSeconds(float seconds) {
        this._scriptTiming = seconds;
    }

    public void SetPlaybackGainDb(double decibels)
    {
        // A simultaneous endpoint change must apply the slider position to the new player.
        lock (_audioDeviceSync)
        {
            if (_profileManager != null) _profileManager.CurrentPlaybackGainDb = decibels;
        }
    }

#endregion

    public void PlayExample() => PlayExample(null);

    internal void PlayExample(Func<bool> isCurrent) =>
        _profileManager.PlayExample(_playbackSpd, isCurrent);

    public void PlaySound(string path)
    {
        var profile = _profileManager;
        var isCurrent = profile.BeginPreview();
        profile.PlayPreview(new AutoResampledCachedSound(path), _playbackSpd, isCurrent);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _audioDeviceMonitorCancellation?.Cancel();
        try
        {
            _audioDeviceMonitorTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        _audioDeviceMonitorCancellation?.Dispose();
        DeactivateCurrentGame();
        _damageSoundPlaybackQueue?.Dispose();
        _processWatcher?.Dispose();
        _profileManager?.EndScriptAudio();
        _profileManager?.StopCurrentAudioOutput();
        GC.SuppressFinalize(this);
    }
}

public static class Extensions {

    public static IEnumerable<Type> GetLoadableTypes(this Assembly assembly)
    {
        // TODO: Argument validation
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t != null);
        }
    }
}
