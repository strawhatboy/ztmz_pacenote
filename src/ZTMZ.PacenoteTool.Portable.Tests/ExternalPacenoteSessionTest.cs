using Xunit;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class ExternalPacenoteSessionTest
{
    [Fact]
    public async Task OverlappingSamplesCheckTheNextMarkerOnlyOnceAtTheLatestPosition()
    {
        var session = new ExternalPacenoteSession();
        Assert.True(await session.PrepareAsync("route", () => { }, () => { }));
        var stage = session.Ready;
        var checkedPositions = new List<int>();
        var pending = new List<Task>();
        int[] markers = [100, 500];
        int index = 0;

        // More telemetry arrives after the first marker has been checked but
        // before playback advances the cursor. The second marker isn't due yet.
        var worker = session.DispatchAsync(stage, _ =>
        {
            checkedPositions.Add(100);
            for (int i = 101; i <= 200; i++)
            {
                var position = i;
                pending.Add(session.DispatchAsync(stage, _ =>
                {
                    checkedPositions.Add(position);
                    if (position >= markers[index]) index++;
                }));
            }
            index++;
        });
        await worker;
        Assert.All(pending, task => Assert.Same(worker, task));
        Assert.Equal(new[] { 100, 200 }, checkedPositions);
        Assert.Equal(1, index);
    }

    [Fact]
    public async Task ResetSeekDropsOlderPositionsAndAppliesOnceBeforeTheLatestMarkerCheck()
    {
        var session = new ExternalPacenoteSession();
        Assert.True(await session.PrepareAsync("route", () => { }, () => { }));
        var stage = session.Ready;
        var seen = new List<(int Position, float? Seek)>();
        await session.DispatchAsync(stage, _ =>
        {
            session.DispatchAsync(stage, seek => seen.Add((980, seek)));
            session.Seek(250);
            session.DispatchAsync(stage, seek => seen.Add((251, seek)));
            session.DispatchAsync(stage, seek => seen.Add((252, seek)));
        });
        await session.DispatchAsync(stage, seek => seen.Add((253, seek)));
        Assert.Equal(new (int, float?)[] { (252, 250), (253, null) }, seen);
    }

    [Fact]
    public async Task NewRouteWaitsForCurrentCallAndDiscardsOldPositionsAndSeeks()
    {
        var session = new ExternalPacenoteSession();
        Assert.True(await session.PrepareAsync("first", () => { }, () => { }));
        var previous = session.Ready;
        var calls = new List<string>();
        var playing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var worker = session.DispatchAsync(previous, _ =>
        {
            playing.SetResult();
            if (release.Wait(TimeSpan.FromSeconds(10))) calls.Add("first call finished");
        });
        await playing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Task<bool> next;
        try
        {
            session.Seek(100);
            Assert.Same(worker, session.DispatchAsync(previous, _ => calls.Add("old sample")));
            session.Reset();
            next = session.PrepareAsync("second", () => calls.Add("second route loaded"), () => { });
        }
        finally
        {
            release.Set();
        }

        Assert.True(await next);
        await session.DispatchAsync(previous, _ => calls.Add("late sample"));
        await session.DispatchAsync(session.Ready, seek => calls.Add(seek.HasValue ? "old seek" : "second call"));
        Assert.Equal(new[] { "first call finished", "second route loaded", "second call" }, calls);
    }

    [Fact]
    public async Task LiveCallsStayInOrderAndOldCallsCannotHoldUpTheNextStage()
    {
        var session = new ExternalPacenoteSession();
        var first = session.Ready;
        var calls = new List<int>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = session.DispatchLiveAsync(first, async () =>
        {
            await release.Task;
            calls.Add(1);
        });
        var cached = session.DispatchLiveAsync(first, () => { calls.Add(2); return Task.CompletedTask; });
        release.SetResult();
        await Task.WhenAll(delayed, cached);
        Assert.Equal(new[] { 1, 2 }, calls);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = session.DispatchLiveAsync(first, () => { started.SetResult(); return old.Task; });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued = session.DispatchLiveAsync(first, () => { calls.Add(3); return Task.CompletedTask; });
        session.Reset();
        try
        {
            await session.DispatchLiveAsync(session.Ready, () => { calls.Add(4); return Task.CompletedTask; })
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            old.SetResult();
            await Task.WhenAll(blocked, queued);
        }
        Assert.Equal(new[] { 1, 2, 4 }, calls);
    }

    [Fact]
    public async Task FailedLoadReleasesWaitersAndAllowsAnotherPreparation()
    {
        var session = new ExternalPacenoteSession();
        var previous = session.Ready;
        await Assert.ThrowsAsync<IOException>(() =>
            session.PrepareAsync("route", () => throw new IOException(), () => { }));
        Assert.False(await previous);
        Assert.False(session.IsStarted);
        Assert.True(await session.PrepareAsync("route", () => { }, () => { }));
        Assert.True(await session.Ready);
    }
}
