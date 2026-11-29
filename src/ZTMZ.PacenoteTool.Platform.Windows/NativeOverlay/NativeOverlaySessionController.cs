using System.Diagnostics;
using System.Runtime.CompilerServices;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

namespace ZTMZ.PacenoteTool.UI.Windows;

/// <summary>
/// Owns the native overlay's game-session lifecycle. Hosts may request an
/// attachment, but only this controller changes the stage-active state.
/// </summary>
public sealed class NativeOverlaySessionController : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly object _initializationLock = new();
    private readonly ZTMZPacenoteTool _tool;
    private readonly ZTMZ.PacenoteTool.WebDashboard.DashboardGameSessionContext _context;
    private readonly GameOverlayManager _overlay;
    private readonly bool _ownsOverlay;
    private readonly OverlaySessionCoordinator _session;
    private IGame? _attachedGame => _session.Attachment?.Game;
    private int _initializationProcessId => _session.Attachment?.ProcessId ?? -1;
    private int _isInitializing;
    private bool _disposed;
    private readonly SemaphoreSlim _backendGate = new(1, 1);
    private InGameOverlaySession? _inGame;
    private StandaloneDashboardSession? _standalone;
    private OverlayFailureInfo? _backendFailure;
    private readonly Func<Func<bool>, Task<bool>>? _confirmSelection;

    public NativeOverlaySessionController(
        ZTMZPacenoteTool tool,
        Func<CoDriverPackageInfo?> selectedCoDriver,
        GameOverlayManager overlay,
        bool ownsOverlay = false,
        Func<Func<bool>, Task<bool>>? confirmSelection = null)
    {
        _tool = tool ?? throw new ArgumentNullException(nameof(tool));
        _session = new(tool);
        ArgumentNullException.ThrowIfNull(selectedCoDriver);
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _ownsOverlay = ownsOverlay;
        _confirmSelection = confirmSelection;
        OverlayBackendSettings.ConfirmSelection = confirmSelection;
        OverlayBackendSettings.Changed += OnBackendChanged;

        _overlay.OnNativeOverlayStatusChanged += _ => RaiseChanged();
        _overlay.OnGameOverlayInitializingStateChanged += isInitializing =>
        {
            Volatile.Write(ref _isInitializing, isInitializing ? 1 : 0);
            RaiseChanged();
        };
        _session.Changed += OnSessionChanged;
        _session.Detached += OnSessionDetached;
        _context = new(tool, overlay.DashboardScriptArguments.GameContext,
            (_, data) => { if (IsStageActive) UpdateTelemetry(data); }, IsAttachedGame);
    }

    public event EventHandler? Changed;

    public GameOverlayManager Overlay => _overlay;

    public OverlayFailureInfo? Failure
    {
        get
        {
            if (Volatile.Read(ref _backendFailure) is { } failure) return failure;
            if (_standalone?.Failure is { } standaloneFailure) return OverlayFailureInfo.FromException(standaloneFailure);
            var session = _inGame;
            return session?.Error is { Length: > 0 } error
                ? new OverlayFailureInfo(session.FailureStatusKey, null, error) : null;
        }
    }

    public OverlayBackendDecision BackendDecision => Volatile.Read(ref _backendFailure) is { } failure
        ? new(OverlayBackendSettings.Requested, OverlayBackendSettings.Requested, failure.StatusKey, false)
        : _inGame is { } session
        ? new(OverlayBackendSettings.Requested, OverlayDisplayBackend.InGame,
            session.IsActive ? "overlayBackend.inGameActive"
                : string.IsNullOrEmpty(session.Error) ? "overlayBackend.waitingForRenderer"
                : session.FailureStatusKey, true)
        : OverlayBackendSettings.GetDecision(_tool.CurrentGame);

    public NativeOverlayStatus CurrentStatus => _overlay?.CurrentNativeOverlayStatus is { State: NativeOverlayState.Preview } preview
        ? preview
        : Volatile.Read(ref _backendFailure) != null
        ? new(Config.Instance.UI_ShowHud ? NativeOverlayState.Unavailable : NativeOverlayState.Disabled, false)
        : _inGame is { } session
        ? new(!Config.Instance.UI_ShowHud ? NativeOverlayState.Disabled
            : session.IsActive ? NativeOverlayState.Active
            : string.IsNullOrEmpty(session.Error) ? NativeOverlayState.Ready : NativeOverlayState.Unavailable,
            session.IsActive)
        : _standalone?.Status ?? _overlay.CurrentNativeOverlayStatus;

    private void OnBackendChanged()
    {
        var current = _session.Attachment;
        if (!_disposed && current != null)
        {
            _inGame?.CancelPendingWork();
            try { EnsureAttached(current.Game, Process.GetProcessById(current.ProcessId), force: true); }
            catch (Exception error) { Logger.Warn(error, "Cannot change overlay backend for exited game."); }
        }
        RaiseChanged();
    }

    public bool IsInitializing => Volatile.Read(ref _isInitializing) != 0;

    public bool IsStageActive => _session.IsStageActive;

    public bool EnsureAttached(IGame game, Process process, bool force = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(process);
        if (_disposed)
        {
            return false;
        }

        int processId;
        try
        {
            processId = process.Id;
        }
        catch (Exception exception)
        {
            Logger.Warn(exception, "Cannot initialize native overlay because the game process is unavailable.");
            return false;
        }

        OverlayAttachment? attachment;
        lock (_initializationLock)
        {
            attachment = _session.Attach(game, processId, synchronizeStage: false, force: force);
            if (attachment is null) return false;
            Volatile.Write(ref _backendFailure, null);
        }
        var generation = attachment.Generation;
        _inGame?.CancelPendingWork();
        _ = Task.Run(() => InitializeOverlayAsync(game, process, processId, generation));
        return true;
    }

    public void HandleActivityChanged(GameActivitySessionChange change) =>
        _session.HandleActivityChanged(change, TryEnsureAttached);

    private void OnSessionDetached()
    {
        lock (_initializationLock)
            if (_session.Attachment is null) Detach();
    }

    public void Detach()
    {
        lock (_initializationLock)
        {
            _inGame?.CancelPendingWork();
            _session.Detached -= OnSessionDetached;
            _session.Detach();
            if (!_disposed) _session.Detached += OnSessionDetached;
            Volatile.Write(ref _backendFailure, null);
            _overlay.UninitializeOverlay();
            _ = StopInGameAsync();
        }
    }

    private async Task StopInGameAsync()
    {
        await _backendGate.WaitAsync().ConfigureAwait(false);
        try
        {
            // A newer attachment owns cleanup if a game has already replaced this one.
            lock (_initializationLock) { if (_attachedGame != null) return; }
            await StopStandaloneAsync().ConfigureAwait(false);
            if (_inGame != null) {await _inGame.StopAsync().ConfigureAwait(false);_inGame = null;}
        }
        catch (Exception error) {Logger.Error(error, "Could not confirm in-game overlay shutdown.");}
        finally {_backendGate.Release();RaiseChanged();}
    }

    private void TryEnsureAttached(IGame game, int processId)
    {
        try
        {
            EnsureAttached(game, Process.GetProcessById(processId));
        }
        catch (Exception exception)
        {
            Logger.Warn(exception, "Cannot initialize native overlay for process {0}.", processId);
        }
    }

    private async Task InitializeOverlayAsync(IGame game, Process process, int processId, long generation)
    {
        string? libraryPath = null;
        await _backendGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_initializationLock)
            {
                if (_disposed || !IsCurrentInitialization(game, processId, generation)) return;
            }
            await StopStandaloneAsync().ConfigureAwait(false);
            if (_inGame != null) {await _inGame.StopAsync().ConfigureAwait(false);_inGame = null;}
            var decision = OverlayBackendPolicy.Evaluate(OverlayBackendSettings.Requested, game, true, true);
            // The persisted mode is the user's selection, including configurations
            // saved before confirmation moved to the GUI. Never override it using
            // the obsolete per-game consent list when attaching a different game.
            Logger.Info("Overlay backend for {0}, PID {1}: requested={2}, effective={3}, reason={4}.",
                game.Name, processId, decision.Requested, decision.Effective, decision.StatusKey);
            bool loaded = false;
            libraryPath = decision.CanAttachInGame ? InGameOverlayLoader.GetLibraryPath(process) : null;
            var compatible = OverlayBackendPolicy.Evaluate(OverlayDisplayBackend.InGame, game, true, true).CanAttachInGame;
            if (compatible)
            {
                try {loaded = InGameOverlaySession.IsLoaded(process);}
                catch (Exception error) {Logger.Debug(error, "Cannot inspect experimental overlay module; retaining window backend.");}
            }
            if (!loaded && decision.CanAttachInGame && _overlay.CurrentNativeOverlayStatus.State != NativeOverlayState.Preview)
            {
                lock (_initializationLock)
                {
                    if (_disposed || !IsCurrentInitialization(game, processId, generation)) return;
                    _overlay.UninitializeOverlay();
                }
                Logger.Info("Loading in-game overlay DLL into {0}, PID {1}: {2}", game.Name, processId, libraryPath);
                await InGameOverlayLoader.LoadAsync(process, libraryPath!).ConfigureAwait(false);
                Logger.Info("In-game overlay DLL loaded for PID {0}; awaiting renderer frame acknowledgement.", processId);
                loaded = true;
            }
            if (loaded && decision.CanAttachInGame && _overlay.CurrentNativeOverlayStatus.State != NativeOverlayState.Preview)
            {
                lock (_initializationLock)
                {
                    if (_disposed || !IsCurrentInitialization(game, processId, generation)) return;
                    _overlay.UninitializeOverlay();
                    SynchronizeStageState(game, "in-game backend attachment");
                }
                _inGame = new(process, _overlay, () => IsStageActive, RaiseChanged);
                await _inGame.StartAsync().ConfigureAwait(false);
                bool current;
                lock (_initializationLock) {current = !_disposed && IsCurrentInitialization(game, processId, generation);}
                if (!current) {await _inGame.StopAsync().ConfigureAwait(false);_inGame = null;}
                RaiseChanged();
                return;
            }
            // A DLL may outlive a previous ZTMZ process even when today's preference is Window.
            if (loaded) await new InGameOverlayControlClient(process).StopAsync().ConfigureAwait(false);
            lock (_initializationLock)
            {
                if (_disposed || !IsCurrentInitialization(game, processId, generation))
                {
                    return;
                }

                _overlay.UninitializeOverlay();
                if (RuntimeFeature.IsDynamicCodeSupported)
                {
                    _overlay.InitializeOverlay(process);
                }
                else
                {
                    var standalone = new StandaloneDashboardSession(process, _overlay, () => IsStageActive, RaiseChanged);
                    try
                    {
                        standalone.Start();
                        _standalone = standalone;
                    }
                    catch
                    {
                        // Start only runs the asynchronous pump after the runtime has bound the local port.
                        _ = standalone.StopAsync();
                        throw;
                    }
                }
                SynchronizeStageState(game, "initialization");
            }

            _ = ReconcileStageStateAsync(game, processId, generation);
        }
        catch (Exception exception)
        {
            lock (_initializationLock)
            {
                // A failed obsolete request must not replace a newer session's status.
                if (!_disposed && IsCurrentInitialization(game, processId, generation))
                    Volatile.Write(ref _backendFailure, OverlayFailureInfo.FromException(exception,
                        (exception as OverlayComponentException)?.ComponentPath));
            }
            Logger.Error(exception, "Failed to initialize native overlay for process {0}.", processId);
        }
        finally {_backendGate.Release();RaiseChanged();}
    }

    private async Task StopStandaloneAsync()
    {
        var standalone = _standalone;
        _standalone = null;
        if (standalone != null)
            await standalone.StopAsync().ConfigureAwait(false);
    }

    private async Task ReconcileStageStateAsync(IGame game, int processId, long generation)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        lock (_initializationLock)
        {
            if (_disposed || !IsCurrentInitialization(game, processId, generation))
            {
                return;
            }

            SynchronizeStageState(game, "post-initialization synchronization");
        }
    }

    private void SynchronizeStageState(IGame game, string reason)
    {
        _context.SynchronizeSession(game);
        var state = game.GameDataReader.GameState;
        _session.Synchronize(game);
        if (IsStageActive)
        {
            UpdateTelemetry(game.GameDataReader.CurrentGameData);
        }

        Logger.Info(
            "Synchronized native-overlay stage state after {0}: {1} for game state {2}.",
            reason,
            IsStageActive,
            state);
    }

    private bool IsCurrentInitialization(IGame game, int processId, long generation) =>
        _session.IsCurrent(game, processId, generation);

    private bool IsAttachedGame(IGame game)
    {
        lock (_initializationLock)
        {
            return ReferenceEquals(_attachedGame, game);
        }
    }

    private void UpdateTelemetry(GameData data)
    {
        _overlay.DashboardScriptArguments.GameData = data;
    }

    private void OnSessionChanged()
    {
        _overlay.SetStageActive(_session.IsStageActive);
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _context.Dispose();
        OverlayBackendSettings.Changed -= OnBackendChanged;
        if (OverlayBackendSettings.ConfirmSelection == _confirmSelection)
            OverlayBackendSettings.ConfirmSelection = null;
        Detach();
        _session.Changed -= OnSessionChanged;
        _session.Dispose();
        if (_ownsOverlay)
        {
            _overlay.Dispose();
        }
    }
}
