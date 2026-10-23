using Xunit;
using ZTMZ.PacenoteTool.Platform.Linux;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class ProtonOverlayStopGuardTests
{
    [Fact]
    public async Task FailedStopDuringSupersededStartupBlocksReplacementUntilThatProcessExits()
    {
        var running = new HashSet<int> { 123, 456 };
        var guard = new ProtonOverlayStopGuard(running.Contains);
        await Assert.ThrowsAsync<IOException>(() => guard.StopAsync(new FailedStop(), 123).AsTask());
        Assert.True(guard.IsBlocked);
        // A newer selected game must not lose the old renderer's stop failure.
        running.Remove(456);
        Assert.True(guard.IsBlocked);
        running.Remove(123);
        Assert.False(guard.IsBlocked);
    }

    [Fact]
    public async Task StopAcknowledgementAllowsBackendSwitchWhileGameRemainsRunning()
    {
        var guard = new ProtonOverlayStopGuard(_ => true);
        await guard.StopAsync(new SuccessfulStop(), 123);
        Assert.False(guard.IsBlocked);
    }

    private sealed class FailedStop : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.FromException(new IOException("Renderer did not acknowledge Stop."));
    }

    private sealed class SuccessfulStop : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
