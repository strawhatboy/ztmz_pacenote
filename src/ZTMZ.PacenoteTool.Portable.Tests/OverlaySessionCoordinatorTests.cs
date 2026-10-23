using System.Reflection;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

// Deliver Core's public events without starting audio, replay databases or real games.
internal static class ToolEventTestSource
{
    internal static void Raise<T>(ZTMZPacenoteTool tool, string name, T value) =>
        ((Action<T>?)typeof(ZTMZPacenoteTool).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tool))?.Invoke(value);
}

public class OverlaySessionCoordinatorTests
{
    [Fact]
    public void DuplicateAttachmentPreservesStageAndOldEventsCannotDetachNewGame()
    {
        using var tool = new ZTMZPacenoteTool();
        using var session = new OverlaySessionCoordinator(tool);
        var first = new DirtRally2();
        var second = new DirtRally();
        var initial = session.Attach(first, 123)!;
        ToolEventTestSource.Raise(tool, "onRaceBegin", (IGame)first);
        Assert.True(session.IsStageActive);
        Assert.Null(session.Attach(first, 123));
        Assert.True(session.IsStageActive);
        var next = session.Attach(second, 456)!;
        ToolEventTestSource.Raise(tool, "onRaceBegin", (IGame)second);
        ToolEventTestSource.Raise(tool, "onGameEnded", (IGame)first);
        ToolEventTestSource.Raise(tool, "onRaceEnd", (IGame)first);
        Assert.True(session.IsStageActive);
        Assert.False(session.IsCurrent(first, 123, initial.Generation));
        Assert.True(session.IsCurrent(second, 456, next.Generation));
    }

    [Fact]
    public void BackendChangeInvalidatesPendingWorkAndFinalGameStopDetachesWithoutFallback()
    {
        using var tool = new ZTMZPacenoteTool();
        using var session = new OverlaySessionCoordinator(tool);
        var game = new DirtRally2();
        var first = session.Attach(game, 123)!;
        var changed = session.Attach(game, 123, force: true)!;
        Assert.False(session.IsCurrent(game, 123, first.Generation));
        Assert.True(session.IsCurrent(game, 123, changed.Generation));
        session.HandleActivityChanged(new(GameActivityChangeKind.Stopped, new(game, 123, "game"), false, null, null),
            (_, _) => Assert.Fail("No replacement game"));
        Assert.Null(session.Attachment);
        Assert.False(session.IsStageActive);
    }

    [Fact]
    public void RunningFallbackIsAttachedAndShutdownUnsubscribes()
    {
        using var tool = new ZTMZPacenoteTool();
        var session = new OverlaySessionCoordinator(tool);
        var game = new DirtRally2();
        var fallback = new DirtRally();
        session.Attach(game, 123);
        session.HandleActivityChanged(new(GameActivityChangeKind.Stopped, new(game, 123, "first"), true, fallback, new(fallback, 456, "second")),
            (next, pid) => session.Attach(next, pid));
        Assert.Same(fallback, session.Attachment!.Game);
        session.Dispose();
        ToolEventTestSource.Raise(tool, "onRaceBegin", (IGame)fallback);
        Assert.False(session.IsStageActive);
        Assert.Null(session.Attach(game, 123));
    }
}
