using System.Diagnostics;
using Xunit;
using ZTMZ.PacenoteTool.KT;

public class Wrc7ReaderLifecycleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UninitializingClearsOldVehicleDataBeforePublishingUnavailable(bool seven)
    {
        if (!OperatingSystem.IsWindows()) return;
        ZTMZ.PacenoteTool.Base.Game.IGame game = seven ? new Wrc7() : new Wrc9();
        var running = Process.GetProcessesByName(game.Executable);
        foreach (var process in running) process.Dispose();
        if (running.Length > 0) return;
        var reader = game.GameDataReader;
        Assert.True(reader.Initialize(game));
        reader.LastGameData = new() { Speed = 97 };
        reader.CurrentGameData = new() { Speed = 100 };
        float? previous = null, current = null;
        reader.onGameDataAvailabilityChanged += available =>
        {
            if (available) return;
            previous = reader.LastGameData.Speed;
            current = reader.CurrentGameData.Speed;
        };
        reader.Uninitialize(game);
        Assert.Equal(0f, previous);
        Assert.Equal(0f, current);
    }

    [Fact]
    public async Task SelectionBeforeGameLaunchWaitsAndCanBeCancelledAndReinitialized()
    {
        if (!OperatingSystem.IsWindows()) return;
        var processes = Process.GetProcessesByName("WRC7");
        foreach (var process in processes) process.Dispose();
        if (processes.Length != 0) return; // Never attach to a user's game in this test.
        var game = new Wrc7();
        var reader = (Wrc7GameDataReader)game.GameDataReader;
        try
        {
            Assert.True(reader.Initialize(game));
            var first = reader.Listening;
            await Task.Delay(600);
            Assert.Null(reader.Error);
            Assert.False(first.IsCompleted);
            reader.Uninitialize(game);
            Assert.True(first.IsCanceled);
            Assert.True(reader.Initialize(game));
            Assert.NotSame(first, reader.Listening);
            await Task.Delay(300);
            Assert.False(reader.Listening.IsCompleted);
            Assert.Null(reader.Error);
        }
        finally { reader.Uninitialize(game); }
    }
}
