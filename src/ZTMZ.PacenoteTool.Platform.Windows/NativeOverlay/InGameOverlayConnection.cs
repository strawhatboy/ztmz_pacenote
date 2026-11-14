using System.Diagnostics;

namespace ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

/// <summary>
/// Shared renderer lifecycle for Windows hosts and the Windows helper in Proton.
/// The caller supplies process/window discovery and serializes calls. Transport,
/// telemetry publication and UI scheduling remain the host's responsibility.
/// </summary>
internal sealed class InGameOverlayConnection(
    IInGameOverlayControl control, Func<ulong> findWindow, Action<string>? log = null)
{
    private readonly InGameOverlayWindowTracker windows = new(findWindow);
    private readonly Stopwatch waiting = new();
    private int port;
    private string? lastDiagnostic;

    public ulong Window => windows.Window;
    // Set before Start: a timed-out mutation may already have enabled rendering.
    public bool NeedsStop { get; private set; }
    public string? WaitingDiagnostic { get; private set; }

    public async Task<InGameOverlayStatus> StartAsync(int dashboardPort, CancellationToken token = default)
    {
        if (dashboardPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(dashboardPort));
        var capabilities = await control.QueryAsync(token).ConfigureAwait(false);
        if (capabilities.AvailableApis.Length == 0)
            throw new InvalidOperationException("The game has an older overlay DLL loaded. Exit and restart the game to load the multi-API renderer.");
        log?.Invoke($"Dashboard available APIs: [{string.Join(',', capabilities.AvailableApis)}].");
        // Reclaim an existing module before starting either desktop host's session.
        await StopAsync(token).ConfigureAwait(false);
        await windows.WaitUntilReadyAsync(token).ConfigureAwait(false);
        port = dashboardPort;
        NeedsStop = true;
        waiting.Restart();
        var status = await control.StartAsync(port, cancellationToken: token, targetWindow: Window).ConfigureAwait(false);
        ValidateOwnership(status);
        Report(status);
        return status;
    }

    public async Task<InGameOverlayStatus> QueryAsync(CancellationToken token = default)
    {
        var status = await control.QueryAsync(token).ConfigureAwait(false);
        ValidateOwnership(status);
        await windows.RefreshAsync(async (window, cancellation) =>
        {
            log?.Invoke($"Dashboard target HWND changed from {Window} to {window}.");
            status = await control.StartAsync(port, cancellationToken: cancellation, targetWindow: window).ConfigureAwait(false);
            ValidateOwnership(status);
            waiting.Restart();
        }, token).ConfigureAwait(false);
        Report(status);
        return status;
    }

    public async Task<InGameOverlayStatus> StopAsync(CancellationToken token = default)
    {
        NeedsStop = true;
        var status = await control.StopAsync(token).ConfigureAwait(false);
        if (status.Started) throw new IOException("The in-game renderer did not acknowledge Stop.");
        NeedsStop = false;
        WaitingDiagnostic = null;
        waiting.Reset();
        lastDiagnostic = null;
        return status;
    }

    public bool IsRendering(InGameOverlayStatus status) =>
        status.HasRecentSubmission && Window != 0 && status.Window == Window;

    private void ValidateOwnership(InGameOverlayStatus status)
    {
        if (!status.Started || status.Port != port)
            throw new InvalidOperationException("In-game overlay control ownership changed.");
    }

    private void Report(InGameOverlayStatus status)
    {
        if (IsRendering(status)) waiting.Restart();
        WaitingDiagnostic = waiting.Elapsed > TimeSpan.FromSeconds(15)
            ? "No overlay frame submitted for 15 seconds. Check the selected API, hook warnings and render error; the renderer may require attachment before device creation." : null;
        var diagnostic = $"{status.RequestedApi}|{status.SelectedApi}|{IsRendering(status)}|{status.Window}|{status.RenderError}|{WaitingDiagnostic}|{status.QueueSource}";
        if (diagnostic == lastDiagnostic) return;
        lastDiagnostic = diagnostic;
        log?.Invoke($"Dashboard renderer: requested={status.RequestedApi}, selected={status.SelectedApi}, candidates=[{string.Join(',', status.CandidateApis)}], rendering={IsRendering(status)}, frames={status.SubmittedFrames}, HWND={status.Window}, renderError={status.RenderError}, wait={WaitingDiagnostic}, queueSource={status.QueueSource}.");
        foreach (var warning in status.HookWarnings) log?.Invoke("Dashboard hook: " + warning);
    }
}
