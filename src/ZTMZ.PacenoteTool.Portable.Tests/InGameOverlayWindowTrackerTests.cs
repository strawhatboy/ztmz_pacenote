using Xunit;
using ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class InGameOverlayWindowTrackerTests
{
    [Fact]
    public async Task StartupWindowCanBeReplacedWithoutEndingTheSession()
    {
        ulong current = 131200;
        var tracker = new InGameOverlayWindowTracker(() => current);
        await tracker.WaitUntilReadyAsync(default);
        current = 131234; // DR2's startup HWND is replaced by its DXGI output window.
        var requests = new List<ulong>();
        Assert.True(await tracker.RefreshAsync((window, _) => { requests.Add(window); return Task.CompletedTask; }, default));
        Assert.Equal(current, tracker.Window);
        Assert.Equal(new[] { current }, requests);
        Assert.False(await tracker.RefreshAsync((_, _) => throw new Exception("Duplicate target"), default));
    }

    [Fact]
    public async Task TemporaryWindowAbsenceKeepsTheExistingTarget()
    {
        ulong current = 42;
        var tracker = new InGameOverlayWindowTracker(() => current);
        await tracker.WaitUntilReadyAsync(default);
        current = 0;
        Assert.False(await tracker.RefreshAsync((_, _) => throw new Exception("Must not clear target"), default));
        Assert.Equal(42ul, tracker.Window);
    }

    [Fact]
    public async Task FailedRetargetDoesNotClaimTheNewWindow()
    {
        ulong current = 42;
        var tracker = new InGameOverlayWindowTracker(() => current);
        await tracker.WaitUntilReadyAsync(default);
        current = 43;
        await Assert.ThrowsAsync<IOException>(() => tracker.RefreshAsync((_, _) => throw new IOException("Control failed"), default));
        Assert.Equal(42ul, tracker.Window);
    }

    [Fact]
    public async Task StartupWaitsForWindowAndHonorsCancellation()
    {
        var calls = 0;
        var tracker = new InGameOverlayWindowTracker(() => ++calls == 1 ? 0ul : 42ul);
        await tracker.WaitUntilReadyAsync(default);
        Assert.Equal(42ul, tracker.Window);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var absent = new InGameOverlayWindowTracker(() => 0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => absent.WaitUntilReadyAsync(stop.Token));
    }
}
