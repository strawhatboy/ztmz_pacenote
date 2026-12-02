using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr2RetirementTest
{
    private sealed class Reader : Dr2GameDataReader
    {
        public Dr2RaceStateSnapshot? Native;
        public List<GameStateChangeEvent> Changes { get; } = new();
        public Reader()
        {
            onGameStateChanged += Changes.Add;
        }
        protected override Dr2RaceStateSnapshot? ReadRaceState() => Native;
        public int Phase = 6;
        protected override Dr2StartLightsSnapshot? ReadStartLights() => new(0x10000, Phase);
        public void Poll() => PollSession();
        public void State(Dr2RaceState state, ulong record = 0x20000) => Native = new(record, state) { Paused = false };
    }

    [Theory]
    [InlineData(Dr2RaceState.Retired, GameStateRaceEnd.Retired)]
    [InlineData(Dr2RaceState.TerminalDamage, GameStateRaceEnd.Crashed)]
    [InlineData(Dr2RaceState.Disqualified, GameStateRaceEnd.Disqualified)]
    [InlineData(Dr2RaceState.TimedOut, GameStateRaceEnd.TimeOut)]
    public void NativeResultEndsOnce(Dr2RaceState state, GameStateRaceEnd expected)
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing);

        reader.Poll(); // observe current player's racing record
        reader.State(state);
        reader.Poll();
        reader.Poll();

        var end = Assert.Single(reader.Changes.Where(e => e.NewGameState == GameState.RaceEnd));
        Assert.Equal(expected, Assert.IsType<GameStateRaceEnd>(end.Parameters[GameStateRaceEndProperty.FINISH_STATE]));
        Assert.False(end.Parameters.ContainsKey(GameStateRaceEndProperty.FINISH_TIME));
        Assert.Equal(GameState.RaceEnd, reader.GameState);
    }

    [Fact]
    public void PauseAndMissingMemoryDoNotInventRetirement()
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing);
        reader.Poll();
        reader.Native = reader.Native!.Value with { Paused = true }; reader.Poll();
        Assert.Equal(GameState.Paused, reader.GameState);
        reader.Native = null;
        for (var i = 0; i < 15; i++) reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        reader.State(Dr2RaceState.Retired); reader.Poll();
        var end = Assert.Single(reader.Changes.Where(e => e.NewGameState == GameState.RaceEnd));
        Assert.Equal(GameState.Paused, end.LastGameState);
    }

    [Theory]
    [InlineData(Dr2RaceState.None)]
    [InlineData(Dr2RaceState.Spectated)]
    [InlineData(Dr2RaceState.Disconnected)]
    [InlineData(Dr2RaceState.Griefing)]
    [InlineData(Dr2RaceState.Eliminated)]
    public void UnhandledStatesDoNotInventAResult(Dr2RaceState state)
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.Poll();
        reader.State(state); reader.Poll();
        reader.State(Dr2RaceState.Retired); reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
    }

    [Fact]
    public void AttachingToOldResultOrDifferentRecordDoesNotAnnounceRetirement()
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Retired); reader.Poll();
        reader.State(Dr2RaceState.Racing); reader.Poll();
        reader.State(Dr2RaceState.Retired, 0x30000); reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
    }

    [Fact]
    public void RestartDoesNotRetireAndNewAttemptCanRetire()
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.Poll();
        reader.Phase = 0; reader.Poll();
        reader.Phase = 6; reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        reader.State(Dr2RaceState.Retired); reader.Poll();
        Assert.Single(reader.Changes.Where(e => e.NewGameState == GameState.RaceEnd));
        reader.Phase = 0;
        reader.State(Dr2RaceState.Racing); reader.Poll();

        reader.Phase = 6;
        reader.Poll();
        reader.State(Dr2RaceState.Retired); reader.Poll();
        Assert.Equal(2, reader.Changes.Count(e => e.NewGameState == GameState.RaceEnd));
    }

    [Fact]
    public void LeavingBeforeGoDoesNotRetire()
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.Phase = 0; reader.Poll();
        reader.State(Dr2RaceState.Retired); reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        Assert.Equal(GameState.Unknown, reader.GameState);
        reader.State(Dr2RaceState.Racing); reader.Poll();
        Assert.Equal(GameState.RaceBegin, reader.GameState);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NormalFinishUsesOnlyNativeResultAndTime(bool withTime)
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.Poll();

        Assert.Equal(GameState.Racing, reader.GameState);
        reader.Native = new(0x20000, Dr2RaceState.Finished) { FinishSeconds = withTime ? 123.45f : null };
        reader.PollSession(1000);
        reader.PollSession(3000);
        var end = Assert.Single(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(withTime, end.Parameters.ContainsKey(GameStateRaceEndProperty.FINISH_TIME));
        if (withTime) Assert.Equal(123.45f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LateClockMustBelongToTheFinishedRecord(bool sameRecord)
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.PollSession(100);
        reader.State(Dr2RaceState.Finished); reader.PollSession(200);
        reader.Native = null; reader.PollSession(300);
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        reader.Native = new(sameRecord ? 0x20000ul : 0x30000ul, Dr2RaceState.Finished) { FinishSeconds = 123.45f };
        reader.PollSession(400); reader.PollSession(500);
        var end = Assert.Single(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(sameRecord, end.Parameters.ContainsKey(GameStateRaceEndProperty.FINISH_TIME));
        if (sameRecord) Assert.Equal(123.45f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
    }

    [Fact]
    public void LeavingRestartGridDoesNotReusePreviousAttemptRacingObservation()
    {
        var reader = new Reader();
        reader.State(Dr2RaceState.Racing); reader.Poll();
        reader.Phase = 0; reader.Poll();
        reader.State(Dr2RaceState.Retired); reader.Poll();
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
    }

}
