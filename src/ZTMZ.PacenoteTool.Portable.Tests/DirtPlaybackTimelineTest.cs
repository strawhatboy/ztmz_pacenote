using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class DirtPlaybackTimelineTest
{
    [Fact]
    public void Dr1KeepsTheSameStageThroughSeekAndRewind()
    {
        Dr1Frame? frame = null;
        var reader = new Dr1GameDataReader(() => frame);
        var changes = new List<GameState>();
        reader.onGameStateChanged += change => changes.Add(change.NewGameState);
        var seeking = new List<bool>();
        reader.onNewGameData += (_, _) => seeking.Add(reader.IsSeeking);

        void Poll(long tick, float distance, float seconds)
        {
            var raw = new DirtRawData { TrackLength = 5000, LapTime = seconds, LapDistance = distance, Speed = 72 };
            frame = new(new(123, 456, Dr2RaceState.Racing, false, 6, raw), new("Stage", "Car", "Class"), true);
            reader.PollSession(tick);
        }

        Poll(0, 100, 5);
        Poll(50, 101, 5.05f);
        frame = null;
        reader.PollSession(100);
        Poll(150, 1000, 50);
        Poll(200, 1001, 50.05f);
        Poll(250, 1000, 50);
        Poll(300, 1000, 50);
        Poll(350, 999, 49.95f);
        Poll(400, 1000, 50);
        Assert.Equal(new[] { false, false, true, false, true, true, true, false }, seeking);
        Assert.Equal(new[] { GameState.AdHocRaceBegin, GameState.Racing }, changes);
    }

    [Theory]
    [InlineData(17, 90, 2)]
    [InlineData(50, 180, 2)]
    [InlineData(50, 90, 4)]
    public void SustainedFastForwardStopsCallingAndReturnsToRealTime(int interval, float kmh, int rate)
    {
        var timeline = new DirtPlaybackTimeline();
        long now = 0;
        float clock = 0;
        void Advance(int multiplier)
        {
            clock += interval * multiplier / 1000f;
            timeline.Observe(now += interval, clock, clock * kmh / 3.6f, kmh, false, false);
        }
        Advance(1);
        for (int i = 0; i < 100; i++)
        {
            Advance(rate);
            if (i >= 20) Assert.True(timeline.IsSeeking);
        }
        for (int i = 0; i < 100; i++)
        {
            Advance(1);
            if (i >= 30) Assert.False(timeline.IsSeeking);
        }
    }

    [Fact]
    public void CachedFramesPenaltySlowMotionAndReversingAreNotSeeks()
    {
        var timeline = new DirtPlaybackTimeline();
        void Frame(long tick, float seconds, float distance, float kmh)
        {
            timeline.Observe(tick, seconds, distance, kmh, false, false);
            Assert.False(timeline.IsSeeking);
        }
        for (int i = 0; i < 40; i++)
            Frame(i * 50, i / 4 * .2f, i / 4 * 8, 144);
        Frame(2000, 2, 80, 144);
        Frame(2050, 12.05f, 82, 144);
        Frame(2100, 12.075f, 83, 144);
        Frame(2150, 12.1f, 84, 144);
        Frame(3000, 12.95f, 90, 0);
        Frame(3100, 13.05f, 89, 36);
    }
}
