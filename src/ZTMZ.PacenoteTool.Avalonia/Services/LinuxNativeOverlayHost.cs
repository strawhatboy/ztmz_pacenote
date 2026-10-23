#if !WINDOWS
#nullable enable

using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.Platform.Linux;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

/// <summary>
/// Hosts Overlay-routed browser dashboards in a transparent X11 window. Gamescope
/// recognizes the same external-overlay atom used by mangoapp.
/// </summary>
internal sealed class LinuxNativeOverlayHost : IDesktopNativeOverlayHost
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly object _sync = new();
    private readonly ZTMZPacenoteTool _tool;
    private readonly string _dashboardPackagesPath;
    private readonly string _staticAssetsRoot;
    private WebDashboardRuntimeController? _runtime;
    private LinuxOverlayWindow? _window;
    private IGame? _attachedGame;
    private int _attachedProcessId;
    private Task? _startTask;
    private string _state = "Unavailable";
    private int _isInitializing;
    private int _stageActive;
    private int _windowReady;
    private int _windowVisible;
    private int _hasOverlayDashboards;
    private long _startGeneration;
    private bool _disposed;
    private readonly CancellationTokenSource _backendStop = new();
    private readonly SemaphoreSlim _backendGate = new(1, 1);
    private readonly Task _backendMonitor;
    private ProtonOverlaySession? _inGame;
    private int _inGamePid;
    private int _attemptedPid;
    private int _suppressWindow;
    private bool _inGameRendering;
    private string _backendStatusKey = "overlayBackend.windowActive";
    private bool _stopUncertain;
    private string? _renderDiagnostic;
    private DateTime _waitingForFramesSince;

    public LinuxNativeOverlayHost(
        ZTMZPacenoteTool tool,
        string dashboardPackagesPath,
        string staticAssetsRoot)
    {
        _tool = tool ?? throw new ArgumentNullException(nameof(tool));
        _dashboardPackagesPath = dashboardPackagesPath ??
            throw new ArgumentNullException(nameof(dashboardPackagesPath));
        _staticAssetsRoot = staticAssetsRoot ?? throw new ArgumentNullException(nameof(staticAssetsRoot));

        OverlayBackendSettings.ConfirmSelection = OverlayBackendDialogs.ConfirmAsync;

        _tool.onRaceBegin += OnRaceBegin;
        _tool.onRaceEnd += OnRaceEnd;
        _tool.onGameEnded += OnGameEnded;
        _tool.onGameUninitialized += OnGameUninitialized;
        _tool.onGameStateChanged += OnGameStateChanged;
        OverlayBackendSettings.Changed += OnBackendChanged;

        RefreshDashboardAvailability();
        if (Config.Instance.UI_ShowHud)
        {
            EnsureStarted();
        }
        else
        {
            _state = "Disabled";
        }
        _backendMonitor = Task.Run(MonitorBackendAsync);
    }

    private void OnBackendChanged()
    {
        if (ProtonOverlaySession.Decide(OverlayBackendSettings.Requested, _attachedGame).CanAttachInGame)
        {
            Volatile.Write(ref _suppressWindow, 1);
            ApplyWindowVisibility();
        }
        _ = UpdateBackendAsync();
    }

    private async Task MonitorBackendAsync()
    {
        try
        {
            while (!_backendStop.IsCancellationRequested)
            {
                await UpdateBackendAsync().ConfigureAwait(false);
                await Task.Delay(500, _backendStop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task UpdateBackendAsync()
    {
        await _backendGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            var game = _attachedGame;
            var pid = _attachedProcessId;
            var decision = ProtonOverlaySession.Decide(OverlayBackendSettings.Requested, game);
            var wanted = Config.Instance.UI_ShowHud && decision.CanAttachInGame && game != null && pid != 0;
            if (_inGame != null && (!wanted || pid != _inGamePid))
            {
                var previous = _inGame;
                _inGame = null;
                _inGameRendering = false;
                _renderDiagnostic = null;
                try { await previous.DisposeAsync().ConfigureAwait(false); _attemptedPid = 0; }
                catch { _stopUncertain = Directory.Exists($"/proc/{_inGamePid}"); throw; }
            }
            if (_attemptedPid != pid && !_stopUncertain) _attemptedPid = 0;
            if (_stopUncertain && !Directory.Exists($"/proc/{_inGamePid}")) _stopUncertain = false;
            if (_stopUncertain) { _backendStatusKey = "overlayBackend.loadFailed"; return; }
            Volatile.Write(ref _suppressWindow, wanted ? 1 : 0);
            if (!wanted)
            {
                _backendStatusKey = decision.StatusKey;
                ApplyWindowVisibility();
                return;
            }
            SetWindowVisible(false);
            EnsureStarted(); // Both renderers use the same private loopback dashboard runtime.
            var runtime = _runtime;
            if (runtime is not { Status.IsRunning: true }) return;
            if (_inGame == null)
            {
                if (_attemptedPid == pid) return;
                if (!ProtonOverlaySession.IsGameReady(game!))
                {
                    _backendStatusKey = "overlayBackend.waitingForRenderer";
                    return;
                }
                _attemptedPid = pid;
                _backendStatusKey = "overlayBackend.waitingForRenderer";
                var session = new ProtonOverlaySession();
                _inGame = session;
                _inGamePid = pid;
                var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Dispatcher.UIThread.Post(() =>
                {
                    _window?.SetOverlayVisible(false, game, pid);
                    hidden.TrySetResult();
                });
                // Shutdown may stop the dispatcher before it handles this post.
                await hidden.Task.WaitAsync(_backendStop.Token).ConfigureAwait(false);
                await session.StartAsync(game!, runtime.Status.Port).ConfigureAwait(false);
                _waitingForFramesSince = DateTime.UtcNow;
                Logger.Info("Proton in-game dashboard attached to {0} (Linux PID {1}).", game!.Name, pid);
            }
            _inGameRendering = false;
            var status = await _inGame.QueryAsync().ConfigureAwait(false);
            _inGameRendering = status.Rendering && runtime.Diagnostics.ConnectedClientCount > 0 &&
                Volatile.Read(ref _stageActive) != 0 && runtime.Diagnostics.RenderedFrameCount > 0;
            if (status.Rendering) _waitingForFramesSince = DateTime.UtcNow;
            var diagnostic = status.RenderError;
            if (diagnostic != _renderDiagnostic)
            {
                _renderDiagnostic = diagnostic;
                if (!string.IsNullOrEmpty(diagnostic))
                    Logger.Warn("Proton dashboard renderer: {0}; continuing window tracking.", diagnostic);
            }
            if (_inGameRendering && _backendStatusKey != "overlayBackend.inGameActive")
                Logger.Info("Proton dashboard is rendering: HWND={0}, submitted frames={1}.", status.Window, status.Frames);
            _backendStatusKey = _inGameRendering ? "overlayBackend.inGameActive"
                : !string.IsNullOrEmpty(diagnostic) || DateTime.UtcNow - _waitingForFramesSince > TimeSpan.FromSeconds(15)
                    ? "overlayBackend.noFrames" : "overlayBackend.waitingForRenderer";
        }
        catch (Exception error)
        {
            _inGameRendering = false;
            _backendStatusKey = "overlayBackend.loadFailed";
            Logger.Error(error, "Proton in-game dashboard failed. Restart the game before retrying attachment.");
            if (_inGame is { } failed)
            {
                _inGame = null;
                try { await failed.DisposeAsync().ConfigureAwait(false); }
                catch (Exception stopError)
                {
                    _stopUncertain = Directory.Exists($"/proc/{_inGamePid}");
                    Logger.Error(stopError, "Could not confirm Proton dashboard Stop; external overlay stays hidden.");
                }
            }
        }
        finally { _backendGate.Release(); RaiseChanged(); }
    }

    public static bool IsSupportedEnvironment => Program.SupportsLinuxX11Overlay();

    public event EventHandler? Changed;

    public DesktopNativeOverlaySnapshot GetSnapshot()
    {
        var supported = IsSupportedEnvironment;
        var enabled = supported && Config.Instance.UI_ShowHud;
        var state = supported ? _state : "Unavailable";
        if (state == "Active" && Volatile.Read(ref _windowVisible) == 0) state = "Ready";
        if (Volatile.Read(ref _suppressWindow) != 0) state = _inGameRendering ? "Active" : "Ready";
        if (supported && !enabled)
        {
            state = "Disabled";
        }
        else if (supported && Volatile.Read(ref _hasOverlayDashboards) == 0)
        {
            state = "NoDashboard";
        }

        return new DesktopNativeOverlaySnapshot(
            supported,
            enabled,
            Volatile.Read(ref _isInitializing) != 0,
            Config.Instance.HudFPS,
            Config.Instance.HudLockFPS,
            Config.Instance.HudTopMost,
            state,
            _inGameRendering || Volatile.Read(ref _windowVisible) != 0,
            _backendStatusKey);
    }

    public bool SetEnabled(bool enabled)
    {
        if (!IsSupportedEnvironment)
        {
            return false;
        }

        Config.Instance.UI_ShowHud = enabled;
        if (!SaveConfiguration())
        {
            return false;
        }

        if (enabled)
        {
            EnsureStarted();
        }
        else
        {
            _state = "Disabled";
            StopInfrastructure();
        }

        RaiseChanged();
        return true;
    }

    public bool SetFrameRateLock(bool enabled)
    {
        Config.Instance.HudLockFPS = enabled;
        if (!SaveConfiguration())
        {
            return false;
        }

        ReconfigureFrameRate();
        RaiseChanged();
        return true;
    }

    public bool SetFrameRate(int frameRate)
    {
        Config.Instance.HudFPS = Math.Clamp(frameRate, 30, 240);
        if (!SaveConfiguration())
        {
            return false;
        }

        ReconfigureFrameRate();
        RaiseChanged();
        return true;
    }

    public bool SetTopMost(bool enabled)
    {
        Config.Instance.HudTopMost = enabled;
        if (!SaveConfiguration())
        {
            return false;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_window != null)
            {
                _window.Topmost = enabled;
            }
        });
        RaiseChanged();
        return true;
    }

    public void ReloadDashboardConfigurations()
    {
        RefreshDashboardAvailability();
        if (Config.Instance.UI_ShowHud)
        {
            // Keep the window and URL stable. Recreating it races stage events and
            // late browser callbacks; WebSocket clients reconnect to the reloaded server.
            lock (_sync) _runtime?.Reload();
            EnsureStarted();
            ApplyWindowVisibility();
        }
        RaiseChanged();
    }

    public void HandleActivityChanged(GameActivitySessionChange change)
    {
        if (_disposed)
        {
            return;
        }

        if (change.Kind == GameActivityChangeKind.Started &&
            change.SessionActivated &&
            ReferenceEquals(change.CurrentGame, change.Activity.Game))
        {
            _attachedGame = change.Activity.Game;
            _attachedProcessId = change.Activity.ProcessId;
            SetStageActive(GameStateStageActivity.IsActive(_attachedGame.GameDataReader.GameState));
            return;
        }

        if (change.Kind == GameActivityChangeKind.Stopped && change.SessionActivated)
        {
            if (change.CurrentActivity is { } fallback && change.CurrentGame != null)
            {
                _attachedGame = fallback.Game;
                _attachedProcessId = fallback.ProcessId;
                SetStageActive(GameStateStageActivity.IsActive(_attachedGame.GameDataReader.GameState));
            }
            else
            {
                _attachedGame = null;
                _attachedProcessId = 0;
                SetStageActive(false);
            }
        }
    }

    private void EnsureStarted()
    {
        if (_disposed || !IsSupportedEnvironment || Volatile.Read(ref _hasOverlayDashboards) == 0)
        {
            return;
        }

        lock (_sync)
        {
            if (_runtime != null || (_startTask != null && !_startTask.IsCompleted))
            {
                ApplyWindowVisibility();
                return;
            }

            Volatile.Write(ref _isInitializing, 1);
            _state = "Ready";
            var generation = ++_startGeneration;
            _startTask = Task.Run(() => StartAsync(generation));
        }
        RaiseChanged();
    }

    private async Task StartAsync(long generation)
    {
        WebDashboardRuntimeController? runtime = null;
        try
        {
            var port = FindAvailableLoopbackPort();
            runtime = new WebDashboardRuntimeController(
                _tool,
                new WebDashboardRuntimeControllerOptions(
                    _dashboardPackagesPath,
                    _staticAssetsRoot,
                    Config.Instance.WebDashboardBrowserLuaEnabled,
                    SupportsNativeOverlay: true,
                    OutputTarget: DashboardOutputTarget.Overlay,
                    LoopbackOnly: true));
            runtime.Configure(true, port, GetEffectiveFrameRate());
            if (!runtime.Status.IsRunning)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(runtime.Status.ErrorMessage)
                        ? "The internal overlay server did not start."
                        : runtime.Status.ErrorMessage);
            }

            lock (_sync)
            {
                if (_disposed || generation != _startGeneration)
                {
                    runtime.Dispose();
                    return;
                }
                _runtime = runtime;
                runtime = null;
            }

            var overlayUrl = new Uri($"{WebDashboardServer.GetLoopbackDashboardUrl(port)}/?mode=overlay");
            await Dispatcher.UIThread.InvokeAsync(() => CreateWindow(overlayUrl, generation));
        }
        catch (Exception exception)
        {
            runtime?.Dispose();
            WebDashboardRuntimeController? assignedRuntime = null;
            if (generation == Volatile.Read(ref _startGeneration))
            {
                lock (_sync)
                {
                    if (generation == _startGeneration)
                    {
                        assignedRuntime = _runtime;
                        _runtime = null;
                        _startTask = null;
                        _state = "Unavailable";
                        Volatile.Write(ref _isInitializing, 0);
                    }
                }
            }
            assignedRuntime?.Dispose();
            Logger.Error(exception, "Failed to initialize the Linux native overlay.");
            RaiseChanged();
        }
    }

    private void CreateWindow(Uri overlayUrl, long generation)
    {
        if (_disposed || generation != Volatile.Read(ref _startGeneration) || _window != null)
        {
            return;
        }

        var window = new LinuxOverlayWindow(
            overlayUrl,
            (succeeded, error) => OnWindowNavigationCompleted(generation, succeeded, error),
            visible =>
            {
                if (generation != Volatile.Read(ref _startGeneration)) return;
                Volatile.Write(ref _windowVisible, visible ? 1 : 0);
                RaiseChanged();
            })
        {
            Topmost = Config.Instance.HudTopMost
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
                Volatile.Write(ref _windowReady, 0);
                RaiseChanged();
            }
        };
        _window = window;

        // Showing once initializes the browser before the race starts. The fully
        // transparent window is hidden again as soon as navigation completes.
        window.Opacity = 0;
        LinuxX11OverlayInterop.Configure(window.TryGetPlatformHandle());
        window.Show();
    }

    private void OnWindowNavigationCompleted(long generation, bool succeeded, string error)
    {
        if (_disposed || generation != Volatile.Read(ref _startGeneration))
        {
            return;
        }

        Volatile.Write(ref _isInitializing, 0);
        Volatile.Write(ref _windowReady, succeeded ? 1 : 0);
        _state = succeeded ? "Ready" : "Unavailable";
        if (!succeeded)
        {
            Logger.Warn("Linux overlay browser initialization failed: {0}", error);
            StopInfrastructure();
            _state = "Unavailable";
            RaiseChanged();
            return;
        }
        ApplyWindowVisibility();
        RaiseChanged();
    }

    private void ApplyWindowVisibility()
    {
        var visible = !_disposed &&
            Volatile.Read(ref _suppressWindow) == 0 &&
            Config.Instance.UI_ShowHud &&
            Volatile.Read(ref _stageActive) != 0 &&
            Volatile.Read(ref _windowReady) != 0 &&
            Volatile.Read(ref _hasOverlayDashboards) != 0;
        SetWindowVisible(visible);
        if (visible)
        {
            _state = "Active";
        }
        else if (Config.Instance.UI_ShowHud && Volatile.Read(ref _windowReady) != 0)
        {
            _state = "Ready";
        }
        RaiseChanged();
    }

    private void SetWindowVisible(bool visible)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var window = _window;
            if (window == null)
            {
                return;
            }

            window.SetOverlayVisible(visible, _attachedGame, _attachedProcessId);
        });
    }

    private void SetStageActive(bool active)
    {
        Volatile.Write(ref _stageActive, active ? 1 : 0);
        if (active)
        {
            EnsureStarted();
        }
        ApplyWindowVisibility();
    }

    private void OnRaceBegin(IGame game)
    {
        if (ReferenceEquals(_attachedGame, game))
        {
            SetStageActive(true);
        }
    }

    private void OnRaceEnd(IGame game)
    {
        if (ReferenceEquals(_attachedGame, game))
        {
            SetStageActive(false);
        }
    }

    private void OnGameEnded(IGame game)
    {
        if (ReferenceEquals(_attachedGame, game))
        {
            _attachedGame = null;
            SetStageActive(false);
        }
    }

    private void OnGameUninitialized(IGame game)
    {
        if (ReferenceEquals(_attachedGame, game))
        {
            SetStageActive(false);
        }
    }

    private void OnGameStateChanged(IGame game, GameStateChangeEvent state)
    {
        if (ReferenceEquals(_attachedGame, game))
        {
            SetStageActive(GameStateStageActivity.IsActive(state.NewGameState));
        }
    }

    private void RefreshDashboardAvailability()
    {
        var available = new WebDashboardCatalog(Logger)
            .Load(_dashboardPackagesPath, supportsNativeOverlay: true)
            .Any(dashboard => dashboard.GetOutputTarget().Includes(DashboardOutputTarget.Overlay));
        Volatile.Write(ref _hasOverlayDashboards, available ? 1 : 0);
        if (!available)
        {
            _state = "NoDashboard";
            SetWindowVisible(false);
        }
    }

    private void ReconfigureFrameRate()
    {
        lock (_sync)
        {
            if (_runtime is { Status.IsRunning: true } runtime)
            {
                runtime.Configure(true, runtime.Status.Port, GetEffectiveFrameRate());
            }
        }
    }

    private static int GetEffectiveFrameRate() =>
        Config.Instance.HudLockFPS ? Config.Instance.HudFPS : Config.WebDashboardFrameRateMaximum;

    private void StopInfrastructure()
    {
        WebDashboardRuntimeController? runtime;
        lock (_sync)
        {
            _startGeneration++;
            runtime = _runtime;
            _runtime = null;
            _startTask = null;
        }
        runtime?.Dispose();
        Volatile.Write(ref _windowReady, 0);
        Volatile.Write(ref _windowVisible, 0);
        Volatile.Write(ref _isInitializing, 0);
        Dispatcher.UIThread.Post(() =>
        {
            var window = _window;
            _window = null;
            window?.Close();
        });
    }

    private static int FindAvailableLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool SaveConfiguration()
    {
        try
        {
            Config.Instance.SaveUserConfig();
            return true;
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to persist Linux native-overlay settings.");
            return false;
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (OverlayBackendSettings.ConfirmSelection == OverlayBackendDialogs.ConfirmAsync)
            OverlayBackendSettings.ConfirmSelection = null;
        OverlayBackendSettings.Changed -= OnBackendChanged;
        _backendStop.Cancel();
        // The control helper does not use the UI dispatcher. Acknowledge Stop
        // before disposing the transport; its disconnect path also stops on crashes.
        Task.Run(async () =>
        {
            await _backendGate.WaitAsync().ConfigureAwait(false);
            try { if (_inGame != null) await _inGame.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { Logger.Error(error, "Stopping Proton dashboard during shutdown failed."); }
            finally { _inGame = null; _backendGate.Release(); }
        }).GetAwaiter().GetResult();
        _tool.onRaceBegin -= OnRaceBegin;
        _tool.onRaceEnd -= OnRaceEnd;
        _tool.onGameEnded -= OnGameEnded;
        _tool.onGameUninitialized -= OnGameUninitialized;
        _tool.onGameStateChanged -= OnGameStateChanged;
        StopInfrastructure();
    }
}

internal sealed class LinuxOverlayWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly Action<bool, string> _navigationCompleted;
    private readonly Action<bool>? _visibilityChanged;
    private readonly DispatcherTimer _trackingTimer;
    private LinuxGameWindowTracker? _gameWindowTracker;
    private IGame? _game;
    private int _processId;
    private uint _ownerWindow;
    private bool _overlayVisible;

    public LinuxOverlayWindow(Uri source, Action<bool, string> navigationCompleted, Action<bool>? visibilityChanged = null)
    {
        LinuxOverlayGtkInterop.ConfigureProcessEnvironment();
        _navigationCompleted = navigationCompleted;
        _visibilityChanged = visibilityChanged;
        _trackingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _trackingTimer.Tick += (_, _) => UpdateGameWindow();
        Title = "ZTMZ Pacenote Overlay";
        WindowDecorations = global::Avalonia.Controls.WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        Focusable = false;
        IsHitTestVisible = false;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = WebDashboardCanvasResolution.DefaultWidth;
        Height = WebDashboardCanvasResolution.DefaultHeight;

        var webView = new NativeWebView
        {
            Background = Brushes.Transparent,
            IsHitTestVisible = false
        };
        webView.EnvironmentRequested += (_, args) =>
        {
            if (args is GtkWebViewEnvironmentRequestedEventArgs gtk)
            {
                // Native GTK child windows are opaque. Composite the browser
                // into our transparent Avalonia window instead.
                gtk.ExperimentalOffscreen = true;
                // This loopback-only view needs no persistent browser profile.
                // Avoid WebKit's global default context, whose exit-time cleanup
                // runs on the CLR main thread instead of Avalonia's GTK thread.
                gtk.EphemeralDataManager = true;
            }
        };
        webView.AdapterCreated += (_, _) =>
            LinuxOverlayGtkInterop.Configure(webView.TryGetPlatformHandle());
        webView.NavigationCompleted += (_, args) =>
            _navigationCompleted(args.IsSuccess, args.IsSuccess ? string.Empty : "Navigation failed.");
        Content = webView;
        webView.Source = source;
    }

    public void SetOverlayVisible(bool visible, IGame? game, int processId)
    {
        _game = game;
        _processId = processId;
        if (!visible || game == null)
        {
            _trackingTimer.Stop();
            SetShown(false);
            return;
        }
        _gameWindowTracker ??= new LinuxGameWindowTracker();
        UpdateGameWindow();
        _trackingTimer.Start();
    }

    private void UpdateGameWindow()
    {
        var ownWindow = unchecked((uint)(TryGetPlatformHandle()?.Handle.ToInt64() ?? 0));
        var target = _game == null ? null : _gameWindowTracker?.GetForegroundWindow(_game, _processId, ownWindow);
        if (target is not { } gameWindow)
        {
            SetShown(false);
            return;
        }
        var bounds = gameWindow.Bounds;
        var scaling = Screens.ScreenFromPoint(bounds.Position)?.Scaling ?? RenderScaling;
        if (Position != bounds.Position) Position = bounds.Position;
        if (Math.Abs(Width - bounds.Width / scaling) > 0.1) Width = bounds.Width / scaling;
        if (Math.Abs(Height - bounds.Height / scaling) > 0.1) Height = bounds.Height / scaling;
        if (_ownerWindow != gameWindow.Window)
        {
            LinuxX11OverlayInterop.SetOwner(TryGetPlatformHandle(), gameWindow.Window);
            _ownerWindow = gameWindow.Window;
        }
        SetShown(true);
        // Avalonia/XWayland may reset the input shape when mapping/resizing.
        // Reapply after the native window has adopted the game's current bounds.
        LinuxX11OverlayInterop.Configure(TryGetPlatformHandle());
    }

    private void SetShown(bool visible)
    {
        Opacity = visible ? 1 : 0;
        if (visible && !IsVisible)
        {
            LinuxX11OverlayInterop.Configure(TryGetPlatformHandle());
            Show();
        }
        else if (!visible && IsVisible) Hide();
        if (_overlayVisible == visible) return;
        _overlayVisible = visible;
        _visibilityChanged?.Invoke(visible);
    }

    protected override void OnClosed(EventArgs e)
    {
        _trackingTimer.Stop();
        _gameWindowTracker?.Dispose();
        base.OnClosed(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_game == null) FitPrimaryScreen();
        var handle = TryGetPlatformHandle();
        if (!LinuxX11OverlayInterop.Configure(handle))
        {
            Logger.Warn("The Linux overlay window could not be marked as click-through/Gamescope overlay.");
        }
    }

    public void FitPrimaryScreen()
    {
        var screen = Screens.Primary;
        if (screen == null)
        {
            return;
        }

        Position = screen.Bounds.Position;
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
    }
}

internal static class LinuxX11OverlayInterop
{
    private const int PropModeReplace = 0;
    private const int ShapeSet = 0;
    private const int ShapeInput = 2;
    private const int Unsorted = 0;
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    public static void SetOwner(IPlatformHandle? handle, uint owner)
    {
        if (handle?.HandleDescriptor != "XID") return;
        var display = XOpenDisplay(null);
        if (display == IntPtr.Zero) return;
        try
        {
            XSetTransientForHint(display, handle.Handle, (IntPtr)owner);
            XFlush(display);
        }
        finally { XCloseDisplay(display); }
    }

    public static bool Configure(IPlatformHandle? platformHandle)
    {
        if (platformHandle == null ||
            !string.Equals(platformHandle.HandleDescriptor, "XID", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var display = XOpenDisplay(null);
        if (display == IntPtr.Zero)
        {
            return false;
        }

        var overlayMarked = false;
        var inputPassthrough = false;
        try
        {
            // A managed Plasma/XWayland frame can grab button presses for
            // activation even when the client's input shape is empty. The HUD
            // already follows game bounds/focus itself, so bypass that frame.
            var attributes = new XSetWindowAttributes { OverrideRedirect = 1 };
            XChangeWindowAttributes(display, platformHandle.Handle, (nuint)(1 << 9), ref attributes);
            var overlayAtom = XInternAtom(display, "GAMESCOPE_EXTERNAL_OVERLAY", false);
            var cardinalAtom = XInternAtom(display, "CARDINAL", false);
            if (overlayAtom != IntPtr.Zero && cardinalAtom != IntPtr.Zero)
            {
                nuint enabled = 1;
                XChangeProperty(
                    display,
                    platformHandle.Handle,
                    overlayAtom,
                    cardinalAtom,
                    32,
                    PropModeReplace,
                    ref enabled,
                    1);
                overlayMarked = true;
            }

            try
            {
                XShapeCombineRectangles(
                    display,
                    platformHandle.Handle,
                    ShapeInput,
                    0,
                    0,
                    IntPtr.Zero,
                    0,
                    ShapeSet,
                    Unsorted);
                ClearChildInputRegions(display, platformHandle.Handle);
                inputPassthrough = true;
            }
            catch (DllNotFoundException exception)
            {
                Logger.Warn(exception, "libXext is unavailable; the overlay may intercept pointer input.");
            }
            catch (EntryPointNotFoundException exception)
            {
                Logger.Warn(exception, "XShape is unavailable; the overlay may intercept pointer input.");
            }

            // Map happens on Avalonia's separate connection. Complete this
            // request first so the compositor sees override_redirect on Map.
            XSync(display, false);
            return overlayMarked && inputPassthrough;
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    private static void ClearChildInputRegions(IntPtr display, IntPtr window, int depth = 0)
    {
        if (depth >= 8 || XQueryTree(display, window, out _, out _, out var children, out var count) == 0) return;
        try
        {
            for (var index = 0; index < Math.Min(count, 256u); index++)
            {
                var child = Marshal.ReadIntPtr(children, index * IntPtr.Size);
                XShapeCombineRectangles(display, child, ShapeInput, 0, 0, IntPtr.Zero, 0, ShapeSet, Unsorted);
                ClearChildInputRegions(display, child, depth + 1);
            }
        }
        finally { if (children != IntPtr.Zero) XFree(children); }
    }

    [DllImport("libX11.so.6")]
    private static extern int XQueryTree(IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent, out IntPtr children, out uint count);

    [DllImport("libX11.so.6")]
    private static extern int XFree(IntPtr pointer);

    [StructLayout(LayoutKind.Sequential)]
    private struct XSetWindowAttributes
    {
        public nuint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        public int BitGravity, WindowGravity, BackingStore;
        public nuint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagateMask;
        public int OverrideRedirect;
        public nuint Colormap, Cursor;
    }

    [DllImport("libX11.so.6")]
    private static extern int XChangeWindowAttributes(IntPtr display, IntPtr window, nuint mask, ref XSetWindowAttributes attributes);

    [DllImport("libX11.so.6")]
    private static extern int XSync(IntPtr display, [MarshalAs(UnmanagedType.Bool)] bool discard);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(string? displayName);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XSetTransientForHint(IntPtr display, IntPtr window, IntPtr owner);

    [DllImport("libX11.so.6", CharSet = CharSet.Ansi)]
    private static extern IntPtr XInternAtom(IntPtr display, string atomName, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [DllImport("libX11.so.6")]
    private static extern int XChangeProperty(
        IntPtr display,
        IntPtr window,
        IntPtr property,
        IntPtr type,
        int format,
        int mode,
        ref nuint data,
        int elementCount);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);

    [DllImport("libXext.so.6")]
    private static extern void XShapeCombineRectangles(
        IntPtr display,
        IntPtr window,
        int destinationKind,
        int xOffset,
        int yOffset,
        IntPtr rectangles,
        int rectangleCount,
        int operation,
        int ordering);
}
#endif
