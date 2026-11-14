using System.Diagnostics;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WebDashboard;
using ZTMZ.PacenoteTool.UI.Windows;

namespace ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

/// <summary>Owns a loaded DLL's data connection. Call start/stop serially off the UI thread.</summary>
internal sealed class InGameOverlaySession
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly GameOverlayManager overlay;
    private readonly Func<bool> stageActive;
    private readonly Action changed;
    private readonly Process process;
    private readonly InGameOverlayConnection connection;
    private readonly WebDashboardRuntime runtime = new();
    private readonly CancellationTokenSource stopping = new();
    private Task? pump;
    private InGameOverlayStatus? status;
    private Exception? failure;

    public InGameOverlaySession(Process process, GameOverlayManager overlay, Func<bool> stageActive, Action changed)
    {
        this.process = process;
        this.overlay = overlay;
        this.stageActive = stageActive;
        this.changed = changed;
        connection = new(new InGameOverlayControlClient(process), () =>
        {
            process.Refresh();
            if (process.HasExited) throw new InvalidOperationException("Game exited while waiting for its window.");
            return unchecked((ulong)process.MainWindowHandle.ToInt64());
        }, message => Logger.Info("In-game overlay PID {0}: {1}", process.Id, message));
    }

    public bool IsActive => Volatile.Read(ref failure) == null && Volatile.Read(ref status) is { } current && connection.IsRendering(current)
        && stageActive() && Config.Instance.UI_ShowHud && runtime.ClientCount > 0
        && runtime.GetDiagnostics().RenderedFrameCount > 0
        && runtime.Dashboards.Any(d => d.SupportsWebDashboardClientLua && d.GetOutputTarget().Includes(DashboardOutputTarget.Overlay));
    public string? Error => Volatile.Read(ref failure)?.Message
        ?? (string.IsNullOrEmpty(Volatile.Read(ref status)?.RenderError) ? connection.WaitingDiagnostic : Volatile.Read(ref status)?.RenderError);
    public string FailureStatusKey => Error?.Contains("DX12 detected", StringComparison.Ordinal) == true
        ? "overlayBackend.dx12ContextMissing"
        : Error?.Contains("Vulkan", StringComparison.Ordinal) == true
            ? "overlayBackend.vulkanContextMissing"
            : connection.WaitingDiagnostic != null ? "overlayBackend.noFrames" : "settings.tooltip.overlayHudHomeStatusUnavailable";
    public void CancelPendingWork() => stopping.Cancel();

    public static bool IsLoaded(Process process) => process.Modules.Cast<ProcessModule>().Any(module =>
        string.Equals(module.ModuleName, "ztmz_dashboard_overlay.dll", StringComparison.OrdinalIgnoreCase));

    public async Task StartAsync()
    {
        try
        {
        runtime.Start(new WebDashboardRuntimeOptions(
            AppLevelVariables.Instance.GetPath(Constants.PATH_DASHBOARDS), AppContext.BaseDirectory,
            0, Config.Instance.WebDashboardFrameRate, SupportsNativeOverlay: true,
            CanvasResolution: Config.Instance.WebDashboardCanvasResolution,
            OutputTarget: DashboardOutputTarget.Overlay, LoopbackOnly: true),
            WebDashboardServerExtensions.CreateDefinitions(overlay.Dashboards, overlay.GetDashboardOutputTarget));
        status = await connection.StartAsync(runtime.Status.Port, stopping.Token).ConfigureAwait(false);
        pump = PumpAsync();
        }
        catch (Exception error)
        {
            Logger.Error(error, "In-game overlay start failed for PID {0}.", process.Id);
            Volatile.Write(ref failure, error);
            try {await StopAsync().ConfigureAwait(false);}
            catch (Exception shutdownError) {Volatile.Write(ref failure, new AggregateException(error, shutdownError));}
            throw;
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            var nextStatus = Stopwatch.StartNew();
            bool wasVisible = false;
            while (!stopping.IsCancellationRequested)
            {
                bool visible = stageActive() && Config.Instance.UI_ShowHud;
                var args = overlay.DashboardScriptArguments;
                // Reuse the session controller's pacenote/replay context, including late startup.
                await runtime.PublishTelemetryAsync(args.GameData, args.GameContext, visible).ConfigureAwait(false);
                if (nextStatus.ElapsedMilliseconds >= 250)
                {
                    var current = await connection.QueryAsync(stopping.Token).ConfigureAwait(false);
                    Volatile.Write(ref status, current);
                    nextStatus.Restart();
                    changed();
                }
                if (visible != wasVisible) {wasVisible = visible;changed();}
                await Task.Delay(1000 / Math.Clamp(Config.Instance.WebDashboardFrameRate, 10, 120), stopping.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.Error(error, "In-game overlay session failed for PID {0}.", process.Id);
            Volatile.Write(ref failure, error);
            try {await connection.StopAsync().ConfigureAwait(false);runtime.Stop();}
            catch (Exception shutdownError) {Volatile.Write(ref failure, new AggregateException(error, shutdownError));}
            changed();
        }
    }

    public async Task StopAsync()
    {
        stopping.Cancel();
        if (pump != null) await pump.ConfigureAwait(false);
        // Do not enable the window replacement if we cannot confirm this renderer stopped.
        try { if (!process.HasExited) await connection.StopAsync().ConfigureAwait(false); }
        catch (Exception) when (process.HasExited) { }
        runtime.Dispose();
        status = null;
        Logger.Info("In-game overlay stopped for PID {0}; DLL remains loaded until game exit.", process.Id);
    }
}
