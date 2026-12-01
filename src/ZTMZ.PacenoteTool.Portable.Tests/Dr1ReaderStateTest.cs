using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1ReaderStateTest
{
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
        Poll(Dr2RaceState.Finished, 6, 225, 5000);
        reader.PollSession();
        var end = Assert.Single(changes, change => change.NewGameState == GameState.RaceEnd);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(225f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
    }
}
