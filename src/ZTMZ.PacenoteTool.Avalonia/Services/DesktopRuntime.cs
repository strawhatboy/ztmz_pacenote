#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Audio.PortAudio;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WebDashboard;
#if !WINDOWS
using ZTMZ.PacenoteTool.Platform.Linux;
#endif

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal enum DesktopGameConnectionState
{
    Waiting,
    Connected,
    Failed
}

internal sealed record DesktopGameSnapshot(
    string Name,
    string Description,
    string ImageFileName,
    DesktopGameConnectionState ConnectionState,
    string? SetupFailure = null);

internal sealed record DesktopRuntimeSnapshot(
    string Status,
    DesktopGameSnapshot? ActiveGame,
    string CurrentTrack,
    int ActiveGameCount,
    int GameCount,
    int CoDriverCount,
    int OutputDeviceCount,
    IReadOnlyList<WebDashboardDefinition> Dashboards,
    SharedRuntimeControlsSnapshot? Controls,
    DesktopNativeOverlaySnapshot NativeOverlay,
    bool IsReady,
    string? ErrorMessage,
    int VoiceUpdateCount = 0,
    string? GameMessage = null,
    int GameMessageLevel = 0,
    SupportDiagnosticsSnapshot? Diagnostics = null,
    long TelemetryCount = 0,
    DateTimeOffset? LastTelemetryUtc = null,
    string PreStartPacenoteWarning = "");

internal sealed record VoicePackageSnapshot(
    string Id,
    string Name,
    string Description,
    string Gender,
    string Language,
    string Homepage,
    string Version,
    string OriginalVersion,
    string PackagePath,
    string DownloadUrl,
    bool NeedsUpdate,
    bool NeedsDownload,
    bool IsInstalled,
    float IntegritySimple,
    float IntegrityNormal,
    float IntegrityComplex);

internal sealed record VoicePackageTokenSnapshot(
    int Id,
    string Token,
    string Description,
    string Type,
    IReadOnlyList<string> AudioFiles);

internal interface IDesktopRuntime : IAsyncDisposable
{
    event EventHandler? SnapshotChanged;
    IGame? CurrentGame { get; }
    IReadOnlyList<IGame> Games { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
    DesktopRuntimeSnapshot GetSnapshot();
    void ReloadDashboards();
    bool SetNativeOverlayEnabled(bool enabled);
    bool SetNativeOverlayFrameRateLock(bool enabled);
    bool SetNativeOverlayFrameRate(int frameRate);
    bool SetNativeOverlayTopMost(bool enabled);
    bool SetWebDashboardEnabled(bool enabled);
    bool ConfigureWebDashboard(int port, int targetFrameRate);
    bool TrySelectCodriver(string identity);
    bool TrySelectOutputDevice(string id);
    bool SetPlaybackGainDb(double volume);
    bool SetPlaybackAdjustSeconds(double seconds);
    bool SetPlaybackSpeed(double speed);
    bool SetSilenceRemovalLevel(int level);
    bool SetIntercomEffect(int effect);
    bool TryPlayExample();
    Task<IReadOnlyList<VoicePackageSnapshot>> GetVoicePackagesAsync(
        CancellationToken cancellationToken = default, bool checkOnline = true);
    Task<IReadOnlyList<VoicePackageSnapshot>?> GetCachedVoicePackagesAsync();
    bool CanUninstallVoicePackage(string path, string id);
    Task UninstallVoicePackageAsync(string path, string id, string installedVersion);
    Task InstallVoicePackageAsync(
        VoicePackageSnapshot package,
        IProgress<CoDriverPackageUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default);
    Task ReloadVoiceProjectsAsync() => Task.CompletedTask;
    Task ImportVoicePackageAsync(string archivePath, string? existingPackagePath = null);
    Task<CoDriverPackageImportPlan> InspectVoicePackageImportAsync(string archivePath);
    Task ExportVoicePackageAsync(string path, string id, string archivePath);
    Task<IReadOnlyList<VoicePackageTokenSnapshot>> GetVoicePackageDetailsAsync(string path, string id);
    void PlayVoicePackageFile(string path);
}

internal sealed class DesktopRuntime : IDesktopRuntime
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private ZTMZPacenoteTool? _tool;
    private WebDashboardRuntimeController? _dashboard;
    private SharedRuntimeControlsService? _controls;
    private HttpClient? _voicePackageHttpClient;
    private CoDriverPackageCatalogService? _voicePackageCatalog;
    private CoDriverPackageUpdateService? _voicePackageUpdates;
    private GameActivitySessionCoordinator? _gameSessions;
    private LocalBridgePromptCoordinator? _bridgePrompts;
    private GameSetupCoordinator? _gameSetup;
    private RuntimeDiagnosticsService? _diagnostics;
    private long _telemetryCount;
    private long _lastTelemetryUtcTicks;
#if ZTMZ_NATIVE_AOT
    private static IReadOnlyList<IGame> CreateBuiltInGames() =>
    [
        new Codemasters.DirtRally(), new Codemasters.DirtRally2(), new Codemasters.WRC(),
        new AC.ACRally(), new KT.Wrc7(), new KT.Wrc9(), new KT.WrcGenerations(),
#if WINDOWS
        new RBR.RBR(), new BeamNG.BeamNGRally(),
#endif
    ];
#endif

    private ZtmzRuntimeState? _state;
    private IDesktopNativeOverlayHost? _nativeOverlay;
    private IReadOnlyList<WebDashboardDefinition> _dashboards = [];
    private string _currentTrack = string.Empty;
    private string _status = "Initializing runtime...";
    private string? _errorMessage;
    private sealed record SetupFailure(IGame Game, string Code);
    private volatile SetupFailure? _setupFailure;
    private string? _gameMessage;
    private int _gameMessageLevel;
    private bool _disposed;

    public event EventHandler? SnapshotChanged;

    /// <summary>Gets the currently active game (may be null/not running).</summary>
    public IGame? CurrentGame => _tool?.CurrentGame;

    /// <summary>Gets every game integration loaded by the desktop runtime.</summary>
    public IReadOnlyList<IGame> Games => _tool is null
        ? []
        : _tool.Games.OrderBy(game => game.Order).ToArray();

    public bool SetWebDashboardEnabled(bool enabled) =>
        _controls?.SetWebDashboardEnabled(enabled) ?? false;
    public bool ConfigureWebDashboard(int port, int targetFrameRate) =>
        _controls?.ConfigureWebDashboard(port, targetFrameRate) ?? false;
    public bool TrySelectCodriver(string identity) =>
        _controls?.TrySelectCodriver(identity) ?? false;
    public bool TrySelectOutputDevice(string id) =>
        _controls?.TrySelectOutputDevice(id) ?? false;
    public bool SetPlaybackGainDb(double volume) => _controls?.SetPlaybackGainDb(volume) ?? false;
    public bool SetPlaybackAdjustSeconds(double seconds) =>
        _controls?.SetPlaybackAdjustSeconds(seconds) ?? false;
    public bool SetPlaybackSpeed(double speed) => _controls?.SetPlaybackSpeed(speed) ?? false;
    public bool SetSilenceRemovalLevel(int level) =>
        _controls?.SetSilenceRemovalLevel(level) ?? false;
    public bool SetIntercomEffect(int effect) => _controls?.SetIntercomEffect(effect) ?? false;
    public bool TryPlayExample() => _controls?.TryPlayExample() ?? false;

    public void ReloadDashboards()
    {
        var resourceRoot = AvaloniaLocalization.ResourceRoot;
        _dashboards = new WebDashboardCatalog(Logger).Load(
            ResolveDashboardPackagesPath(resourceRoot),
            supportsNativeOverlay: IsNativeOverlaySupported());
        _dashboard?.Reload();
        _nativeOverlay?.ReloadDashboardConfigurations();
        RaiseSnapshotChanged();
    }

    public bool SetNativeOverlayEnabled(bool enabled)
    {
        return _nativeOverlay?.SetEnabled(enabled) ?? false;
    }

    public bool SetNativeOverlayFrameRateLock(bool enabled)
    {
        return _nativeOverlay?.SetFrameRateLock(enabled) ?? false;
    }

    public bool SetNativeOverlayFrameRate(int frameRate)
    {
        return _nativeOverlay?.SetFrameRate(frameRate) ?? false;
    }

    public bool SetNativeOverlayTopMost(bool enabled)
    {
        return _nativeOverlay?.SetTopMost(enabled) ?? false;
    }

    public async Task<IReadOnlyList<VoicePackageSnapshot>> GetVoicePackagesAsync(
        CancellationToken cancellationToken = default, bool checkOnline = true)
    {
        if (_tool == null || _voicePackageUpdates == null)
        {
            return [];
        }

        var localPackages = _tool.CoDriverPackages.Select(package => package.Info).ToArray();
        IReadOnlyList<CoDriverPackageUpdateStatus> updateStatuses = [];
        if (checkOnline)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            updateStatuses = await _voicePackageUpdates.CheckForUpdatesAsync(
                Config.Instance.UpdateDefinitionUrl_AudioPkg, localPackages, timeout.Token);
        }
        return BuildVoiceCatalog(localPackages, updateStatuses);
    }

    public async Task<IReadOnlyList<VoicePackageSnapshot>?> GetCachedVoicePackagesAsync()
    {
        if (_tool == null || _voicePackageUpdates == null) return null;
        var local = _tool.CoDriverPackages.Select(package => package.Info).ToArray();
        var cached = await _voicePackageUpdates.GetCachedCatalogAsync(Config.Instance.UpdateDefinitionUrl_AudioPkg, local);
        return cached == null ? null : BuildVoiceCatalog(local, cached);
    }

    internal static IReadOnlyList<VoicePackageSnapshot> BuildVoiceCatalog(
        IEnumerable<CoDriverPackageInfo> localPackages, IReadOnlyList<CoDriverPackageUpdateStatus> updateStatuses)
    {
        // For a current installation, show coverage measured from the same
        // recordings as the home picker. Updates describe the offered version.
        var snapshots = updateStatuses.Where(status => status.NeedsDownload || status.NeedsUpdate)
            .Select(status => new VoicePackageSnapshot(
                status.Definition.id,
                status.Definition.name,
                status.Definition.description,
                status.Definition.gender,
                status.Definition.language,
                status.Definition.homepage,
                status.Definition.version,
                status.OriginalVersion,
                status.ExistingPackagePath,
                status.Definition.url,
                status.NeedsUpdate,
                status.NeedsDownload,
                !status.NeedsDownload,
                status.Definition.integrity_simple,
                status.Definition.integrity_normal,
                status.Definition.integrity_complex)).ToList();

        foreach (var local in localPackages.Where(local => !VoiceProjects.IsProject(local.Path) &&
                     (string.IsNullOrWhiteSpace(local.id) || snapshots.All(item =>
                         !string.Equals(item.Id, local.id, StringComparison.OrdinalIgnoreCase)))))
        {
            snapshots.Add(new VoicePackageSnapshot(
                local.id ?? string.Empty,
                local.name ?? string.Empty,
                local.description ?? string.Empty,
                local.gender ?? string.Empty,
                local.language ?? string.Empty,
                local.homepage ?? string.Empty,
                local.version ?? string.Empty,
                local.version ?? string.Empty,
                local.Path ?? string.Empty,
                string.Empty,
                false,
                false,
                true,
                local.integrity_simple,
                local.integrity_normal,
                local.integrity_complex));
        }

        return snapshots;
    }

    public bool CanUninstallVoicePackage(string path, string id) =>
        _voicePackageUpdates?.CanUninstall(path, id) == true;

    public async Task UninstallVoicePackageAsync(string path, string id, string installedVersion)
    {
        if (_tool == null || _voicePackageUpdates == null)
            throw new InvalidOperationException("The runtime is not ready.");
        await _voicePackageUpdates.UninstallAsync(path, id, _tool, expectedVersion: installedVersion);
        RaiseSnapshotChanged();
    }

    public async Task InstallVoicePackageAsync(
        VoicePackageSnapshot package,
        IProgress<CoDriverPackageUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_tool == null || _voicePackageUpdates == null)
            throw new InvalidOperationException("The runtime is not ready.");

        await _voicePackageUpdates.DownloadAndInstallAsync(
            package.DownloadUrl,
            package.PackagePath,
            package.Id,
            package.Version,
            progress,
            cancellationToken);
        await _tool.RefreshCodriversAsync();
        RaiseSnapshotChanged();
    }

    public async Task ReloadVoiceProjectsAsync()
    {
        if (_tool == null) return;
        await _tool.RefreshCodriversAsync();
        RaiseSnapshotChanged();
    }

    public async Task ImportVoicePackageAsync(string archivePath, string? existingPackagePath = null)
    {
        if (_tool == null || _voicePackageCatalog == null)
            throw new InvalidOperationException("The runtime is not ready.");

        var installed = await _voicePackageCatalog.ImportAsync(archivePath, existingPackagePath);
        _voicePackageUpdates?.Notifications.Installed(installed.Info);
        await _tool.RefreshCodriversAsync();
        RaiseSnapshotChanged();
    }

    public Task<CoDriverPackageImportPlan> InspectVoicePackageImportAsync(string archivePath) =>
        Task.FromResult(_voicePackageCatalog?.InspectImport(archivePath)
            ?? throw new InvalidOperationException("The runtime is not ready."));

    internal static CoDriverPackage FindInstalledVoicePackage(IEnumerable<CoDriverPackage> packages, string path, string id)
    {
        // Legacy folders can have no package ID. Never open a different copy by ID alone.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return packages.FirstOrDefault(item =>
            string.Equals(item.Info.Path, path, comparison) &&
            string.Equals(item.Info.id ?? string.Empty, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The co-driver package is no longer installed.");
    }

    public Task ExportVoicePackageAsync(string path, string id, string archivePath)
    {
        if (_tool == null || _voicePackageCatalog == null)
            throw new InvalidOperationException("The runtime is not ready.");
        var package = FindInstalledVoicePackage(_tool.CoDriverPackages, path, id);
        return _voicePackageCatalog.ExportAsync(package, archivePath);
    }

    public Task<IReadOnlyList<VoicePackageTokenSnapshot>> GetVoicePackageDetailsAsync(string path, string id)
    {
        if (_tool == null)
            throw new InvalidOperationException("The runtime is not ready.");

        var package = FindInstalledVoicePackage(_tool.CoDriverPackages, path, id);
        var resource = ZTMZ.PacenoteTool.Base.Script.ScriptResource.LoadedInstance;
        if (resource == null)
            return Task.FromResult<IReadOnlyList<VoicePackageTokenSnapshot>>([]);

        var locale = I18NLoader.Instance.CurrentCultureName;
        // Voice packages can contain several hundred token entries. Build the snapshots away
        // from the UI thread; the host adds them to its bound collection in small batches.
        return Task.Run<IReadOnlyList<VoicePackageTokenSnapshot>>(() => resource.Pacenotes.Select(pacenote =>
        {
            var token = resource.FilenameDict.TryGetValue(pacenote.id, out var names)
                ? names.FirstOrDefault() ?? pacenote.id.ToString()
                : pacenote.id.ToString();
            var files = package.id2tokensPath.TryGetValue(pacenote.id, out var paths)
                ? paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray()
                : [];
            var type = resource.TypeDict.TryGetValue(pacenote.type, out var typeDefinition)
                ? typeDefinition.name
                : string.Empty;
            return new VoicePackageTokenSnapshot(
                pacenote.id,
                token,
                resource.ResolvePacenoteDisplayName(token, locale),
                type,
                files);
        }).ToArray());
    }

    public void PlayVoicePackageFile(string path)
    {
        if (_tool == null)
            throw new InvalidOperationException("The runtime is not ready.");
        _tool.PlaySound(path);
    }

    public DesktopRuntimeSnapshot GetSnapshot()
    {
        var currentGame = _tool?.CurrentGame;
        var diagnostics = _diagnostics?.Capture(includePrerequisiteCheck: false);
        var lastTicks = Interlocked.Read(ref _lastTelemetryUtcTicks);
        DateTimeOffset? lastTelemetry = lastTicks == 0 ? null : new DateTimeOffset(lastTicks, TimeSpan.Zero);
        var failure = _setupFailure;
        var activeGame = currentGame?.IsRunning == true
            ? new DesktopGameSnapshot(
                currentGame.Name,
                currentGame.Description,
                GetImageFileName(currentGame.ImageUri),
                !currentGame.IsInitialized ? DesktopGameConnectionState.Failed :
                diagnostics?.LocalBridge is { } bridge
                    ? bridge.IsInjected ? DesktopGameConnectionState.Connected : DesktopGameConnectionState.Waiting
                    : lastTelemetry is { } last && DateTimeOffset.UtcNow - last < TimeSpan.FromSeconds(5)
                        ? DesktopGameConnectionState.Connected : DesktopGameConnectionState.Waiting,
                !currentGame.IsInitialized && failure?.Game == currentGame ? failure.Code : null)
            : null;

        return new DesktopRuntimeSnapshot(
            _status,
            activeGame,
            _currentTrack,
            _gameSessions?.ActiveGames.Count ?? (activeGame == null ? 0 : 1),
            _state?.Games.Count ?? 0,
            _state?.CoDrivers.Count ?? 0,
            _tool?.OutputDevices.Count ?? 0,
            _dashboards,
            _controls?.GetSnapshot(),
            GetNativeOverlaySnapshot(),
            _state != null && _errorMessage == null,
            _errorMessage,
            _voicePackageUpdates?.Notifications.Count ?? 0,
            _gameMessage, _gameMessageLevel, diagnostics,
            Interlocked.Read(ref _telemetryCount), lastTelemetry, _tool?.PreStartPacenoteWarning ?? string.Empty);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_tool != null)
        {
            return;
        }

        try
        {
            AudioDecodingServices.Decoder = new SoundFileAudioFileDecoder();
            var paths = AppLevelVariables.Instance;
            _voicePackageHttpClient = new HttpClient();
            _voicePackageCatalog = new CoDriverPackageCatalogService(paths);
            _voicePackageUpdates = new CoDriverPackageUpdateService(
                _voicePackageHttpClient,
                new TemporaryFileDownloadService(_voicePackageHttpClient),
                _voicePackageCatalog);
            _voicePackageUpdates.Notifications.Changed += OnVoiceNotificationsChanged;
            var resourceRoot = AvaloniaLocalization.ResourceRoot;
#if WINDOWS
            ProvisionRbrMappings(Path.Combine(AppContext.BaseDirectory, "resources"), paths);
#endif
            var gamesDirectory = Path.Combine(AppContext.BaseDirectory, Constants.PATH_GAMES);
            _tool = new ZTMZPacenoteTool(
                new PortAudioAudioOutputDeviceEnumerator(),
                new PortAudioAudioPlaybackEngineFactory());
            _tool.onStatusReport += SetStatus;
            _tool.onStatusReport += StartupProgress.Report.Progress;
            _gameSetup = new GameSetupCoordinator(_tool.CheckPrerequisite, game =>
            {
                _tool.ForceFixPrerequisite(game);
                Config.Instance.SaveGameConfig(game);
                RaiseSnapshotChanged();
            }, GameSetupDialogs.ConfirmAsync, GameSetupDialogs.ShowAsync, key => I18NLoader.Instance[key]);
            _bridgePrompts = new LocalBridgePromptCoordinator(LocalBridgeDialogs.ConfirmAsync, LocalBridgeDialogs.ShowFailureAsync);
            _tool.onGameInitialized += game => _bridgePrompts.Request(game);
            _tool.onGameInitialized += _ =>
            {
                _setupFailure = null;
                RaiseSnapshotChanged();
            };
            _tool.onGameUninitialized += _ =>
            {
                _setupFailure = null;
                _gameMessage = null;
                _currentTrack = string.Empty;
                RaiseSnapshotChanged();
            };
            _tool.onGameInitializeFailed += (game, code, parameters) =>
            {
                _setupFailure = new(game, code.ToString());
                RaiseSnapshotChanged();
                if (code != PrerequisitesCheckResultCode.PORT_NOT_MATCH || Config.Instance.WarnIfPortMismatch)
                    _ = _gameSetup.RequestAsync(game, new() { Code = code, Params = parameters });
            };
            _tool.onGameStateChanged += (_, _) => RaiseSnapshotChanged();
            _tool.onRaceBegined += _ => RaiseSnapshotChanged();
            _tool.onRaceBegin += _ =>
            {
                // A same-stage restart may now use a script override instead of the game's notes.
                _gameMessage = null;
                RaiseSnapshotChanged();
            };
            _tool.onTrackAndCarChanged += (_, track, _, _) =>
            {
                if (_currentTrack != track) _gameMessage = null;
                _currentTrack = track ?? string.Empty;
                RaiseSnapshotChanged();
            };

            var dashboardPackagesPath = ResolveDashboardPackagesPath(resourceRoot);
            _dashboards = new WebDashboardCatalog(Logger).Load(
                dashboardPackagesPath,
                supportsNativeOverlay: IsNativeOverlaySupported());
            _dashboard = new WebDashboardRuntimeController(
                _tool,
                new WebDashboardRuntimeControllerOptions(
                    dashboardPackagesPath,
                    AppContext.BaseDirectory,
                    Config.Instance.WebDashboardBrowserLuaEnabled,
                    SupportsNativeOverlay: IsNativeOverlaySupported()));
            _controls = new SharedRuntimeControlsService(_tool, _dashboard);
            _diagnostics = new RuntimeDiagnosticsService(_tool, _dashboard, paths);
            _tool.onNewGameData += (_, _) =>
            {
                Interlocked.Increment(ref _telemetryCount);
                Interlocked.Exchange(ref _lastTelemetryUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
            };
            _tool.onGameUninitialized += _ =>
            {
                Interlocked.Exchange(ref _telemetryCount, 0);
                Interlocked.Exchange(ref _lastTelemetryUtcTicks, 0);
            };
            _controls.StateChanged += (_, _) => RaiseSnapshotChanged();
#if WINDOWS
            _nativeOverlay = new WindowsNativeOverlayHost(
                _tool,
                () => _controls?.GetSnapshot().SelectedCodriver);
#else
            _nativeOverlay = new LinuxNativeOverlayHost(
                _tool,
                dashboardPackagesPath,
                AppContext.BaseDirectory);
#endif
            _nativeOverlay.Changed += (_, _) => RaiseSnapshotChanged();

            _state = await _tool.InitAsync(
                new ZtmzPacenoteToolInitializationOptions(
                    new ZtmzRuntimeOptions(
                        gamesDirectory,
                        new ResourceBootstrapOptions(
                            Path.Combine(
                                resourceRoot,
                                ZTMZ.PacenoteTool.Base.Script.ScriptResource.DBNAME),
                            AvaloniaLocalization.GetLocalizationRoots(resourceRoot, paths),
                            Config.Instance.Language,
                            InitializeLocalization: false,
                            PackagedDefaultCoDriverDirectory: GetExistingDirectory(Path.Combine(
                                resourceRoot,
                                Constants.PATH_CODRIVERS,
                                "default")),
                            PackagedDefaultProfileDirectory: GetExistingDirectory(Path.Combine(
                                resourceRoot,
                                Constants.PATH_PROFILES,
                                Constants.DEFAULT_PROFILE))),
                        #if ZTMZ_NATIVE_AOT
                        BuiltInGames: CreateBuiltInGames,
#endif
                        CheckPrerequisites: true),
                    InitializeProcessWatcher: false,
                    EnableObsIntegration: true,
                    EnableReplayIntegration: true),
                cancellationToken);
            _tool.SetFromConfiguration();
            foreach (var game in _tool.Games)
                game.onCustomMessage += OnGameCustomMessage;
            _controls.SetWebDashboardEnabled(Config.Instance.WebDashboardEnabled);

            if (_tool.Games.Count > 0)
            {
                var monitor = new PollingGameActivityMonitor(
                    CreateProcessSnapshotProvider(),
                    TimeSpan.FromMilliseconds(
                        Math.Max(100, Config.Instance.ProcessWatcherInterval)));
                _gameSessions = new GameActivitySessionCoordinator(
                    monitor,
                    _tool,
                    _tool.Games);
                _gameSessions.ActivityChanged += (_, change) =>
                {
                    if (change.Kind == GameActivityChangeKind.Stopped)
                    {
                        _bridgePrompts.Reset(change.Activity.Game);
                        _ = _gameSetup.GameStoppedAsync(change.Activity.Game);
                    }
                    else
                        _bridgePrompts.Request(change.Activity.Game);
                    _nativeOverlay?.HandleActivityChanged(change);
                    RaiseSnapshotChanged();
                };
                _gameSessions.Start();
            }

            SetStatus("Ready");
            Logger.Info(
                "Avalonia desktop runtime initialized. Games={0}; CoDrivers={1}; OutputDevices={2}.",
                _state.Games.Count,
                _state.CoDrivers.Count,
                _state.OutputDevices.Count);
        }
        catch (Exception exception)
        {
            StartupProgress.Report.Failed(exception);
            Logger.Error(exception, "Avalonia desktop runtime initialization failed.");
            _errorMessage = exception.Message;
            SetStatus("Initialization failed");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_tool != null)
            foreach (var game in _tool.Games)
                game.onCustomMessage -= OnGameCustomMessage;
        if (_voicePackageUpdates != null)
            _voicePackageUpdates.Notifications.Changed -= OnVoiceNotificationsChanged;
        _gameSetup?.Dispose();
        _bridgePrompts?.Dispose();
        if (_gameSessions != null)
        {
            await _gameSessions.DisposeAsync().ConfigureAwait(false);
        }

        // These legacy synchronous disposers wait for servers and native
        // helpers. Keep the UI pumping so WebViews can close their connections.
        await Task.Run(() =>
        {
            _dashboard?.Dispose();
            _nativeOverlay?.Dispose();
            _tool?.Dispose();
            if (_tool != null) ObsManager.Instance.Dispose();
            _voicePackageHttpClient?.Dispose();
        }).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private void SetStatus(string status)
    {
        _status = status;
        RaiseSnapshotChanged();
    }

    private void RaiseSnapshotChanged() => SnapshotChanged?.Invoke(this, EventArgs.Empty);
    private void OnVoiceNotificationsChanged(object? sender, EventArgs args) => RaiseSnapshotChanged();
    private void OnGameCustomMessage(int level, string message)
    {
        Logger.Info("Game message: {0}", message);
        _gameMessage = message;
        _gameMessageLevel = level;
        RaiseSnapshotChanged();
    }

    internal static void ProvisionRbrMappings(string packagedResources, IApplicationPaths paths)
    {
        foreach (var database in new[] { "default.zdb", "jannemod_v3.zdb" })
            PackagedFileProvisioner.EnsureCurrent(
                Path.Combine(packagedResources, Constants.PATH_GAMES, database),
                paths.GetPath(Path.Combine(Constants.PATH_GAMES, database)));
    }

    private DesktopNativeOverlaySnapshot GetNativeOverlaySnapshot()
    {
        return _nativeOverlay?.GetSnapshot()
            ?? new DesktopNativeOverlaySnapshot(IsNativeOverlaySupported(), Config.Instance.UI_ShowHud, false,
                Config.Instance.HudFPS, Config.Instance.HudLockFPS, Config.Instance.HudTopMost,
                "Unavailable", false);
    }

    private static bool IsNativeOverlaySupported()
    {
#if WINDOWS
        return true;
#else
        return LinuxNativeOverlayHost.IsSupportedEnvironment;
#endif
    }

    private static IGameProcessSnapshotProvider CreateProcessSnapshotProvider()
    {
#if WINDOWS
        return new SystemGameProcessSnapshotProvider();
#else
        return new LinuxProcGameProcessSnapshotProvider();
#endif
    }

    private static string GetImageFileName(string imageUri)
    {
        if (string.IsNullOrWhiteSpace(imageUri))
        {
            return string.Empty;
        }

        var normalized = imageUri.Replace('\\', '/');
        var separator = normalized.LastIndexOf('/');
        return separator >= 0 ? normalized[(separator + 1)..] : normalized;
    }

    private static string ResolveDashboardPackagesPath(string resourceRoot)
    {
        var packaged = Path.Combine(resourceRoot, Constants.PATH_DASHBOARDS);
        return Directory.Exists(packaged)
            ? packaged
            : Path.Combine(AppContext.BaseDirectory, Constants.PATH_DASHBOARDS);
    }

    private static string? GetExistingDirectory(string path) =>
        Directory.Exists(path) ? path : null;
}
