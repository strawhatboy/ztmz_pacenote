namespace ZTMZ.PacenoteTool.Platform.Linux;

/// <summary>Blocks a replacement renderer until the previous renderer has stopped or its game has exited.</summary>
public sealed class ProtonOverlayStopGuard(Func<int, bool>? isProcessAlive = null)
{
    private readonly Func<int, bool> isProcessAlive = isProcessAlive ?? (pid => Directory.Exists($"/proc/{pid}"));
    private int? unconfirmedProcessId;

    // The host serializes stop and backend changes through its backend gate.
    public bool IsBlocked
    {
        get
        {
            if (unconfirmedProcessId is not { } pid) return false;
            if (isProcessAlive(pid)) return true;
            unconfirmedProcessId = null;
            return false;
        }
    }

    public ValueTask StopAsync(ProtonOverlaySession session, int fallbackProcessId) =>
        StopAsync((IAsyncDisposable)session, session.GameProcessId > 0 ? session.GameProcessId : fallbackProcessId);

    public async ValueTask StopAsync(IAsyncDisposable session, int processId)
    {
        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
            if (unconfirmedProcessId == processId) unconfirmedProcessId = null;
        }
        catch
        {
            unconfirmedProcessId = processId;
            throw;
        }
    }
}
