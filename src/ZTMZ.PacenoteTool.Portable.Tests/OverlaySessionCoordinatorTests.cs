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

    [Fact]
    public void StoppedGameDetachesEvenWhenCoreKeepsItSelected()
    {
        using var tool = new ZTMZPacenoteTool();
        using var session = new OverlaySessionCoordinator(tool);
        var game = new DirtRally2();
        session.Attach(game, 123);
        ToolEventTestSource.Raise(tool, "onRaceBegin", (IGame)game);
        // Core.DeactivateCurrentGame retains CurrentGame as the user's selection.
        session.HandleActivityChanged(new(GameActivityChangeKind.Stopped,
            new(game, 123, "game"), false, game, null), (_, _) => Assert.Fail("No fallback"));
        Assert.Null(session.Attachment);
        Assert.False(session.IsStageActive);
    }

    [Fact]
    public void DelayedStopCannotDetachAnotherProcessOfTheSameGame()
    {
        using var tool = new ZTMZPacenoteTool();
        using var session = new OverlaySessionCoordinator(tool);
        var game = new DirtRally2();
        session.Attach(game, 123);
        var replacement = session.Attach(game, 456)!;
        session.HandleActivityChanged(new(GameActivityChangeKind.Stopped,
            new(game, 123, "old process"), false, game, null), (_, _) => Assert.Fail("No fallback"));
        Assert.Same(replacement, session.Attachment);
    }

    [Fact]
    public void SynchronizationRestoresVisibilityAfterRendererInitializationResetsIt()
    {
        using var tool = new ZTMZPacenoteTool();
        using var session = new OverlaySessionCoordinator(tool);
        var game = new DirtRally2();
        game.GameDataReader.GameState = GameState.Racing;
        var visible = false;
        session.Changed += () => visible = session.IsStageActive;
        session.Attach(game, 123, synchronizeStage: false);
        // RaceBegin can arrive while the native renderer is still initializing.
        ToolEventTestSource.Raise(tool, "onRaceBegin", (IGame)game);
        Assert.True(visible);
        visible = false; // GameOverlayManager.UninitializeOverlay resets visibility.
        session.Synchronize(game);
        Assert.True(visible);
    }
}
