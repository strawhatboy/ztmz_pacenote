using System.Diagnostics;
using System.Globalization;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.UI.Windows;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

internal sealed class StandaloneDashboardSession(
    Process game, GameOverlayManager overlay, Func<bool> stageActive, Action changed)
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly WebDashboardRuntime _runtime = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _pump;
    private int _ready;
    private int _visible;

    private Exception? _failure;

    public Exception? Failure => Volatile.Read(ref _failure);

    public NativeOverlayStatus Status => NativeOverlayVisibilityPolicy.Resolve(
        Volatile.Read(ref _ready) != 0, false, Config.Instance.UI_ShowHud,
        stageActive() && Volatile.Read(ref _visible) != 0,
        _runtime.Dashboards.Any(dashboard => dashboard.SupportsWebDashboardClientLua
            && dashboard.GetOutputTarget().Includes(DashboardOutputTarget.Overlay)));

    public void Start()
    {
        var config = Config.Instance;
        var path = Path.Combine(AppContext.BaseDirectory, "native-dashboard", "win-x64", "ztmz_dashboard_viewer.exe");
        if (!File.Exists(path))
            throw new FileNotFoundException("The standalone dashboard renderer is missing.", path);
        _runtime.Start(new WebDashboardRuntimeOptions(
            AppLevelVariables.Instance.GetPath(Constants.PATH_DASHBOARDS), AppContext.BaseDirectory,
            0, config.HudFPS, SupportsNativeOverlay: true,
            CanvasResolution: config.WebDashboardCanvasResolution, OutputTarget: DashboardOutputTarget.Overlay,
            LoopbackOnly: true),
            WebDashboardServerExtensions.CreateDefinitions(overlay.Dashboards, overlay.GetDashboardOutputTarget));
        _pump = PumpAsync(path, _stop.Token);
    }

    public async Task StopAsync()
    {
        _stop.Cancel();
        try
        {
            if (_pump != null)
                await _pump.ConfigureAwait(false);
        }
        finally
        {
            _runtime.Dispose();
            _stop.Dispose();
        }
    }

    private async Task PumpAsync(string path, CancellationToken token)
    {
        Process? viewer = null;
        (IntPtr Window, bool TopMost, int FrameRate) active = default;
        try
        {
            while (!token.IsCancellationRequested)
            {
                game.Refresh();
                if (game.HasExited)
                    return;
                var config = Config.Instance;
                var target = (Window: game.MainWindowHandle, TopMost: config.HudTopMost,
                    FrameRate: config.HudLockFPS ? Math.Clamp(config.HudFPS, 30, 240) : 120);
                if (viewer != null && (target != active || !config.UI_ShowHud))
                {
                    await StopViewerAsync(viewer).ConfigureAwait(false);
                    viewer = null;
                    SetViewerState("hidden");
                    SetNotReady();
                }

                if (viewer is { HasExited: true })
                {
                    if (viewer.ExitCode != 0)
                        throw new InvalidOperationException($"The standalone dashboard renderer exited with code {viewer.ExitCode}.");
                    await StopViewerAsync(viewer).ConfigureAwait(false);
                    viewer = null;
                    SetViewerState("hidden");
                    SetNotReady();
                }
                if (config.UI_ShowHud && target.Window != IntPtr.Zero)
                {
                    if (viewer == null)
                    {
                        viewer = StartViewer(path, target);
                        active = target;
                    }
                    _runtime.SetTargetFrameRate(target.FrameRate);
                    var arguments = overlay.DashboardScriptArguments;
                    await _runtime.PublishTelemetryAsync(arguments.GameData, arguments.GameContext,
                        stageActive() && overlay.CurrentNativeOverlayStatus.State != NativeOverlayState.Preview).ConfigureAwait(false);
                }

                await Task.Delay(viewer == null ? 100 : 1000 / target.FrameRate, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            Volatile.Write(ref _failure, exception);
            Logger.Error(exception, "Standalone dashboard failed for PID {0}.", game.Id);
        }
        finally
        {
            if (viewer != null)
                await StopViewerAsync(viewer).ConfigureAwait(false);
            SetViewerState("hidden");
            SetNotReady();
        }
    }

    private Process StartViewer(string path, (IntPtr Window, bool TopMost, int FrameRate) target)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(path)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        var args = process.StartInfo.ArgumentList;
        args.Add("--overlay-window");
        args.Add(_runtime.Status.Port.ToString(CultureInfo.InvariantCulture));
        args.Add(unchecked((ulong)target.Window.ToInt64()).ToString(CultureInfo.InvariantCulture));
        args.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        args.Add(target.TopMost ? "1" : "0");
        args.Add(target.FrameRate.ToString(CultureInfo.InvariantCulture));
        process.OutputDataReceived += (_, eventArgs) => SetViewerState(eventArgs.Data);
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                Logger.Error("Standalone dashboard renderer: {0}", eventArgs.Data);
        };
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    private void SetViewerState(string? state)
    {
        switch (state)
        {
            case "ready":
                Volatile.Write(ref _ready, 1);
                break;
            case "visible":
            case "hidden":
                Volatile.Write(ref _visible, state == "visible" ? 1 : 0);
                break;
            default:
                return;
        }
        changed();
    }

    private void SetNotReady()
    {
        Volatile.Write(ref _ready, 0);
        changed();
    }

    private static async Task StopViewerAsync(Process viewer)
    {
        using (viewer)
        {
            try
            {
                if (!viewer.HasExited)
                    viewer.Kill();
                await viewer.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException) when (viewer.HasExited) { }
        }
    }
}
