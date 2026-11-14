#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.WebDashboard;

public sealed record WebDashboardRuntimeOptions(
    string DashboardPackagesPath,
    string StaticAssetsRoot,
    int Port,
    int FrameRate,
    bool BrowserLuaExecutionEnabled = true,
    bool SupportsNativeOverlay = false,
    string CanvasResolution = WebDashboardCanvasResolution.Default,
    DashboardOutputTarget OutputTarget = DashboardOutputTarget.Web,
    bool LoopbackOnly = false);

public sealed class WebDashboardRuntime : IDisposable
{
    private readonly NLog.Logger _logger;
    private readonly WebDashboardCatalog _catalog;
    private WebDashboardServer? _server;
    private IReadOnlyList<WebDashboardDefinition> _dashboards = [];
    private int _targetFrameRate = Config.WebDashboardFrameRateDefault;
    private int _canvasWidth = WebDashboardCanvasResolution.DefaultWidth;
    private int _canvasHeight = WebDashboardCanvasResolution.DefaultHeight;
    private DashboardOutputTarget _outputTarget = DashboardOutputTarget.Web;
    private long _frameCount;
    private DateTimeOffset? _lastFrameUtc;

    public WebDashboardRuntime(NLog.Logger? logger = null)
    {
        _logger = logger ?? NLog.LogManager.GetCurrentClassLogger();
        _catalog = new WebDashboardCatalog(_logger);
    }

    public WebDashboardServerStatus Status { get; private set; } = new(
        WebDashboardServerState.Stopped,
        0,
        string.Empty);

    public IReadOnlyList<WebDashboardDefinition> Dashboards => _dashboards;

    public int ClientCount => _server?.ClientCount ?? 0;

    public void ReloadConfigurations()
    {
        // Keep package IDs, sockets, scene revisions and the active game context.
        // The next telemetry frame carries changed settings/output targets through
        // the same scene-revision protocol used by WPF's live providers.
        foreach (var dashboard in _dashboards)
            dashboard.ReloadConfiguration?.Invoke();
    }

    public void SetTargetFrameRate(int frameRate)
    {
        _targetFrameRate = Math.Clamp(
            frameRate,
            Config.WebDashboardFrameRateMinimum,
            Config.WebDashboardFrameRateMaximum);
    }

    public void SetCanvasResolution(string resolution)
    {
        (_canvasWidth, _canvasHeight) = WebDashboardCanvasResolution.Parse(resolution);
        _server?.SetCanvasSize(_canvasWidth, _canvasHeight);
    }

    public void Start(WebDashboardRuntimeOptions options, IReadOnlyList<WebDashboardDefinition>? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        Stop();

        _dashboards = definitions ?? _catalog.Load(
            options.DashboardPackagesPath,
            options.SupportsNativeOverlay);
        var server = new WebDashboardServer
        {
            Port = options.Port,
            BrowserLuaExecutionEnabled = options.BrowserLuaExecutionEnabled,
            LoopbackOnly = options.LoopbackOnly
        };
        server.Initialize(_dashboards, options.DashboardPackagesPath, options.StaticAssetsRoot);
        SetCanvasResolution(options.CanvasResolution);
        server.SetCanvasSize(_canvasWidth, _canvasHeight);
        server.Start();
        _server = server;
        _outputTarget = NormalizeOutputTarget(options.OutputTarget);
        SetTargetFrameRate(options.FrameRate);
        _frameCount = 0;
        _lastFrameUtc = null;
        Status = new WebDashboardServerStatus(
            WebDashboardServerState.Running,
            server.Port,
            options.LoopbackOnly
                ? WebDashboardServer.GetLoopbackDashboardUrl(server.Port)
                : WebDashboardServer.GetDashboardUrl(server.Port));
    }

    public async Task PublishTelemetryAsync(GameData data, GameContext context, bool visible = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        var server = _server;
        if (server == null || !server.IsRunning || server.ClientCount == 0)
        {
            return;
        }

        var enabledDashboards = _dashboards
            .Select((dashboard, index) => new { dashboard, index })
            .Where(item => visible && item.dashboard.SupportsWebDashboardClientLua
                && item.dashboard.GetOutputTarget().Includes(_outputTarget))
            .Select(item => new WebDashboardBrowserLuaDashboard(
                item.index,
                item.index,
                0,
                item.dashboard.GetSettings()))
            .ToList();
        // An empty scene clears stale drawings when all dashboards are disabled.
        var scene = new WebDashboardBrowserLuaScene(
            enabledDashboards,
            new WebDashboardBrowserLuaConfig(
                Config.Instance.HudChromaKeyMode,
                Config.Instance.HudShiftGreenZone,
                Config.Instance.HudShiftYellowZone,
                Config.Instance.HudShiftRedZone,
                _targetFrameRate,
                _canvasWidth,
                _canvasHeight));
        await server.BroadcastBrowserLuaTelemetryAsync(scene, data, context);
        System.Threading.Interlocked.Increment(ref _frameCount);
        _lastFrameUtc = DateTimeOffset.UtcNow;
    }

    public void PublishTelemetry(GameData data, GameContext context)
    {
        _ = PublishTelemetrySafelyAsync(data, context);
    }

    public WebDashboardRuntimeDiagnostics GetDiagnostics()
    {
        return new WebDashboardRuntimeDiagnostics(
            Status,
            ClientCount,
            _targetFrameRate,
            System.Threading.Interlocked.Read(ref _frameCount),
            _lastFrameUtc);
    }

    public void Stop()
    {
        var server = _server;
        _server = null;
        if (server != null)
        {
            server.Dispose();
        }

        if (Status.State != WebDashboardServerState.Stopped)
        {
            Status = new WebDashboardServerStatus(
                WebDashboardServerState.Stopped,
                Status.Port,
                Status.Url);
        }
    }

    public void Dispose() => Stop();

    internal static DashboardOutputTarget NormalizeOutputTarget(DashboardOutputTarget target) =>
        target is DashboardOutputTarget.Web or DashboardOutputTarget.Overlay
            ? target
            : DashboardOutputTarget.Web;

    private async Task PublishTelemetrySafelyAsync(GameData data, GameContext context)
    {
        try
        {
            await PublishTelemetryAsync(data, context);
        }
        catch (Exception exception)
        {
            _logger.Warn(exception, "Failed to publish Web Dashboard telemetry");
        }
    }
}
