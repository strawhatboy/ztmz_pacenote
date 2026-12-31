using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1ReaderStateTest
{
    [Fact]
    public void GridRechecksTheSelectedCarAndKeepsItsClassInSync()
    {
        var race = new Dr1RaceSnapshot(123, 456, Dr2RaceState.Racing, false, 0,
            new DirtRawData { TrackLength = 5000 });
        var identity = new Dr1Identity("Stage", "Car A", "Class A");
        var reader = new Dr1GameDataReader(() => new(race, identity, true));
        var changes = new List<(string, string)>();
        reader.StageMetadataChanged += () => changes.Add((reader.CarName, reader.CarClass));
        reader.PollSession();
        identity = new("Stage", "Car B", "Class B");
        reader.PollSession();
        reader.PollSession();
        Assert.Equal(("Car B", "Class B"), Assert.Single(changes));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JoiningDuringAStagePreparesOnceAtCurrentDistance(bool paused)
    {
        var race = new Dr1RaceSnapshot(123, 456, Dr2RaceState.Racing, paused, null,
            new DirtRawData { TrackLength = 5000, LapTime = 62, LapDistance = 1234 });
        var motion = false;
        var reader = new Dr1GameDataReader(() => new(race, new("Stage", "Car", "Class"), motion));
        var changes = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += changes.Add;
        var distances = new List<float>();
        reader.StageMetadataChanged += () => distances.Add(reader.CurrentGameData.LapDistance);
        reader.PollSession();
        Assert.True(reader.IsPlaybackPending);
        Assert.Equal(paused ? GameState.Paused : GameState.Racing, reader.GameState);
        motion = true;
        reader.PollSession();
        race = race with { Paused = false };
        reader.PollSession();
        Assert.False(reader.IsPlaybackPending);
        Assert.Equal(new[] { 1234f }, distances);
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Single(changes, e => e.NewGameState == GameState.AdHocRaceBegin);
        Assert.DoesNotContain(changes, e => e.NewGameState is GameState.RaceBegin or GameState.CountingDown);
    }

    [Fact]
    public void JoiningMidStageThenRetryingSkipsWelcomeUntilStageExit()
    {
        var race = new Dr1RaceSnapshot(123, 456, Dr2RaceState.Racing, false, 6,
            new DirtRawData { TrackLength = 5000, LapTime = 10 }) { StageAddress = 300 };
        var reader = new Dr1GameDataReader(() => new(race, new("Stage", "Car", "Class"), true));
        var game = new DirtRally();
        var welcomes = new List<bool>();
        reader.onGameStateChanged += change =>
        {
            if (change.NewGameState is GameState.AdHocRaceBegin or GameState.RaceBegin)
                welcomes.Add(ZTMZ.PacenoteTool.Core.RaceStartPlaybackPolicy.ShouldPlay(game, change, true));
        };
        reader.PollSession();
        race = race with { StartPhase = 0, Timing = new DirtRawData { TrackLength = 5000 } };
        reader.PollSession();
        race = race with { State = Dr2RaceState.None };
        reader.PollSession();
        race = race with { State = Dr2RaceState.Racing };
        reader.PollSession();
        Assert.Equal(new[] { false, false, true }, welcomes);
    }

    [Fact]
    public void StageAndDashboardUseTheSameNativeAttemptFromGridToFinish()
    {
        Dr1Frame? frame = null;
        var reader = new Dr1GameDataReader(() => frame);
        var changes = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += changes.Add;

        void Poll(Dr2RaceState state, int phase, float seconds, float distance, bool paused = false)
        {
            var telemetry = new DirtRawData { LapTime = seconds, LapDistance = distance, TrackLength = 5000,
                Time = seconds + 7, CompletionRate = distance / 5000, Speed = 80, RPM = 5100, Gear = 3,
                MaxRPM = 8000, MaxGears = 6, BrakeTempFrontLeft = 88, LastLapTime = state == Dr2RaceState.Finished ? seconds : 0 };
            frame = new(new(123, 456, state, paused, phase, telemetry), new("Stage", "Car", "Class"), true);
            reader.PollSession();
        }

        Poll(Dr2RaceState.Racing, 0, 0, -2);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        Assert.Equal(("Stage", "Car", "Class"), (reader.TrackName, reader.CarName, reader.CarClass));
        Poll(Dr2RaceState.Racing, 1, 0, -2);
        Poll(Dr2RaceState.Racing, 6, 12, 199);
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Equal(199, reader.CurrentGameData.LapDistance);
        Assert.Equal(88, reader.CurrentGameData.BrakeTempFrontLeft);
        Assert.Equal(5100, reader.CurrentGameData.RPM);
        Poll(Dr2RaceState.Racing, 6, 12, 199, paused: true);
        Assert.Equal(GameState.Paused, reader.GameState);
        Poll(Dr2RaceState.Racing, 6, 14, 220);
        Poll(Dr2RaceState.Finished, 6, 0, 5000);
        Assert.DoesNotContain(changes, change => change.NewGameState == GameState.RaceEnd);
        Poll(Dr2RaceState.Finished, 6, 225, 5000);
        reader.PollSession();
        var end = Assert.Single(changes, change => change.NewGameState == GameState.RaceEnd);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(225f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
    }
}
