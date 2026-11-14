using System.Diagnostics;

namespace ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

/// <summary>Shared by the Windows desktop session and the Windows helper running in Proton.</summary>
internal sealed class InGameOverlayWindowTracker(Func<ulong> findWindow)
{
    private long window;
    public ulong Window => unchecked((ulong)Volatile.Read(ref window));

    public async Task WaitUntilReadyAsync(CancellationToken token)
    {
        var waiting = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var current = findWindow();
            if (current != 0)
            {
                Volatile.Write(ref window, unchecked((long)current));
                return;
            }
            if (waiting.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException("Game window is not ready for in-game rendering.");
            await Task.Delay(100, token).ConfigureAwait(false);
        }
    }

    public async Task<bool> RefreshAsync(Func<ulong, CancellationToken, Task> retarget, CancellationToken token)
    {
        var current = findWindow();
        // A temporary absence during a mode change does not mean Stop or target 0.
        if (current == 0 || current == Window) return false;
        await retarget(current, token).ConfigureAwait(false);
        Volatile.Write(ref window, unchecked((long)current));
        return true;
    }
}
