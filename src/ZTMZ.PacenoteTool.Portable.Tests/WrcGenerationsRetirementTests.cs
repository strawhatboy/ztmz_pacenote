using System.Buffers.Binary;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsRetirementTests
{
    private sealed class Source : IWrcGenerationsSessionSource
    {
        public WrcGenerationsSessionSnapshot? Value = Active();
        public WrcGenerationsSessionSnapshot? Read() => Value;
        public void Dispose() { }
    }

    private static WrcGenerationsSessionSnapshot Active() => new("stage:car", "Harju", "Puma", "WRC", false, 0, 0,
        new(0x50000, 10000, 0)) { NativeResult = new(0x40000, 0x50000, true, false, false, false, false) };
    private static WrcGenerationsSessionSnapshot Failed() => Active() with
    {
        Timing = null,
        NativeResult = new(0x40000, 0x50000, true, true, true, true, true)
    };
    private static void Send(WrcGenerationsGameDataReader reader, Source source, float time, bool finish = false)
    {
        if (source.Read() is not { } snapshot) return;
        var data = new GameData { LapTime = time, LapDistance = time > 0 ? 100 : -1 };
        reader.ProcessMemoryFrame(snapshot, new(data, finish ? time : null));
    }
    private static List<GameStateChangeEvent> Endings(WrcGenerationsGameDataReader reader)
    {
        var events = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) events.Add(e); };
        return events;
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReusedProfileAndTimerCannotEndAnotherStage(bool silent)
    {
        var source = new Source { Value = Active() with { StageAddress = 100 } };
        using var reader = new WrcGenerationsGameDataReader(source);
        var ends = Endings(reader);
        Send(reader, source, 10);
        source.Value = Failed() with { StageAddress = 200 };
        if (silent) Poll(reader);
        else reader.ProcessMemoryFrame(source.Value, null);
        Assert.Empty(ends);
        Assert.Equal(GameState.Unknown, reader.GameState);
        Assert.Empty(reader.TrackName);
        Assert.Equal(0, reader.CurrentGameData.LapTime);
    }

    private static void Poll(WrcGenerationsGameDataReader reader)
    {
        reader.CheckTelemetrySilence();
        reader.CheckTelemetrySilence();
    }

    [Fact]
    public void ConfirmedRetirementPublishesOnceWithoutUdpOrFinishTime()
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source, () => 1000);
        var events = Endings(reader);
        Send(reader, source, 10);
        Poll(reader); // Pause, then retire without another vehicle sample.
        source.Value = Failed();
        Poll(reader); Poll(reader);
        var ending = Assert.Single(events);
        Assert.Equal(GameState.Paused, ending.LastGameState);
        Assert.Equal(GameStateRaceEnd.Retired, ending.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.False(ending.Parameters.ContainsKey(GameStateRaceEndProperty.FINISH_TIME));
        Assert.Equal(GameState.RaceEnd, reader.GameState);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void OfficialResultAfterVehicleUnloadIncludesPenaltyOnlyOnce(bool intervalStillReadable, bool participantStillReadable,
        bool startedWithNativeFlags)
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source);
        var ends = Endings(reader);
        if (!startedWithNativeFlags) source.Value = Active() with { NativeResult = null };
        Send(reader, source, 10);
        var completed = Active() with
        {
            NativeResult = participantStillReadable ? new(0x40000, 0x50000, true, true, false, true, false) : null,
            Timing = intervalStillReadable ? new(0x50000, 11000, 2000) { LapEnded = true } : null,
            ResultReady = true, RaceMilliseconds = 11000, ResultMilliseconds = 13000
        };
        source.Value = completed;
        reader.ProcessMemoryFrame(completed, null);
        Poll(reader);
        Send(reader, source, 11);
        Assert.Equal(GameState.RaceEnd, reader.GameState);
        reader.ProcessMemoryFrame(completed, null);
        var end = Assert.Single(ends);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(13f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Assert.Equal(2f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME_PANALTY]);
        Assert.Equal(13f, reader.CurrentGameData.LapTime);
    }

    [Theory]
    [InlineData("changed-stage")]
    [InlineData("changed-timer")]
    [InlineData("stale-profile")]
    [InlineData("unstarted")]
    [InlineData("profile-only")]
    public void VehicleUnloadRejectsUnmatchedOrHistoricalResult(string scenario)
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source);
        var ends = Endings(reader);
        if (scenario != "unstarted") Send(reader, source, 10);
        var completed = Active() with
        {
            Identity = scenario == "changed-stage" ? "another stage" : Active().Identity,
            NativeResult = scenario == "profile-only" ? null : new(0x40000, scenario == "changed-timer" ? 0x51000ul : 0x50000ul, true, true, false, true, false),
            Timing = scenario == "profile-only" ? null : new(0x50000, 11000, 0) { LapEnded = true },
            ResultReady = true, RaceMilliseconds = scenario == "stale-profile" ? 15000 : 11000, ResultMilliseconds = 15000
        };
        reader.ProcessMemoryFrame(completed, null);
        Assert.Empty(ends);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetiredSamplesIncludingZeroClockCannotReopenRaceOrPublishNormal(bool zeroClock)
    {
        long now = 0;
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source, () => now);
        var events = Endings(reader);
        Send(reader, source, 10);
        source.Value = Failed();
        now = 1000;
        Send(reader, source, zeroClock ? 0 : 10);
        Send(reader, source, 0);
        now = 2000;
        Send(reader, source, 10, true);
        Assert.Single(events);
        Assert.Equal(GameStateRaceEnd.Retired, events[0].Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(GameState.RaceEnd, reader.GameState);
    }

    [Theory]
    [InlineData("attach-at-result")]
    [InlineData("pre-start")]
    [InlineData("no-timing")]
    [InlineData("unmatched-timing")]
    [InlineData("different-timer")]
    [InlineData("different-race")]
    [InlineData("different-stage")]
    [InlineData("timer-only")]
    [InlineData("profile-only")]
    [InlineData("missing")]
    public void UnverifiedOrStaleFailureDoesNotPublishRetirement(string scenario)
    {
        var source = new Source();
        if (scenario == "attach-at-result") source.Value = Failed();
        if (scenario == "no-timing") source.Value = Active() with { Timing = null };
        if (scenario == "unmatched-timing") source.Value = Active() with { Timing = new(0x50000, 1000, 0) };
        using var reader = new WrcGenerationsGameDataReader(source, () => 1000);
        var events = Endings(reader);
        Send(reader, source, scenario == "pre-start" ? 0 : 10);
        var failed = Failed();
        source.Value = scenario switch
        {
            "different-timer" => failed with { NativeResult = failed.NativeResult! with { TimerAddress = 0x60000 } },
            "different-race" => failed with { NativeResult = failed.NativeResult! with { RaceAddress = 0x70000 } },
            "different-stage" => failed with { Identity = "other" },
            "timer-only" => failed with { NativeResult = failed.NativeResult! with { ProfileReady = false, ProfileFailed = false } },
            "profile-only" => failed with { NativeResult = failed.NativeResult! with { TimerFailed = false } },
            "missing" => null,
            _ => failed
        };
        Poll(reader);
        Assert.Empty(events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartDisarmsOldAttemptEvenWhenTimerAddressIsReused(bool silent)
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source, () => 1000);
        var events = Endings(reader);
        Send(reader, source, 10);
        source.Value = Active() with
        {
            Timing = new(0x50000, 0, 0),
            NativeResult = Active().NativeResult! with { TimerStarted = false }
        };
        if (silent) Poll(reader); else Send(reader, source, 0);
        source.Value = Failed(); // A subsequent pre-start abandonment is not an observed race.
        Poll(reader);
        Assert.Empty(events);
    }

    [Fact]
    public void NewAttemptAfterRetirementCanRetireAgain()
    {
        long now = 0;
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source, () => now);
        var events = Endings(reader);
        Send(reader, source, 10);
        source.Value = Failed(); Poll(reader);
        source.Value = Active() with { Timing = new(0x50000, 0, 0) };
        now = 1000; Send(reader, source, 0);
        source.Value = Active();
        now = 2000; Send(reader, source, 10);
        source.Value = Failed(); Poll(reader);
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void AttachingToFailedResultsDoesNotInventNormalFinishFromUdp()
    {
        var source = new Source { Value = Failed() };
        using var reader = new WrcGenerationsGameDataReader(source);
        var events = Endings(reader);
        Send(reader, source, 10, true);
        Assert.Empty(events);
        Assert.Equal(GameState.Unknown, reader.GameState);
    }

    [Fact]
    public void ConfirmedNormalFinishIsNotOverwrittenByFailure()
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source);
        var events = Endings(reader);
        Send(reader, source, 10);
        source.Value = Active() with { ResultReady = true, RaceMilliseconds = 11000, ResultMilliseconds = 11000 };
        Send(reader, source, 11, true);
        source.Value = Failed(); Poll(reader);
        Assert.Equal(GameStateRaceEnd.Normal, Assert.Single(events).Parameters[GameStateRaceEndProperty.FINISH_STATE]);
    }
}
