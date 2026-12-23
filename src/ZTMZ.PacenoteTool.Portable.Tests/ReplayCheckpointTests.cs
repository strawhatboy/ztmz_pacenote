using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using Tool = ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool;

public class ReplayCheckpointTests
{
    [Fact]
    public void GapsAndReversingPreserveTheFirstTimeThroughEachCheckpoint()
    {
        List<ReplayDetailsPerCheckpoint> points = [new() { checkpoint = 0 }];
        void Record(float distance, float seconds) => Tool.RecordCheckpoint(points,
            new GameData { TrackLength = 1000, LapDistance = distance, LapTime = seconds }, 10);

        Record(500, 50);
        Record(510, 51);
        Record(300, 52);
        Record(590, 60);
        Record(700, 80);
        Record(1000, 90);
        Assert.Equal([0, 5, 7], points.Select(p => p.checkpoint));
        Assert.Equal(50, Tool.GetTimeByCheckpoint(points, 5));
        Assert.Equal(65, Tool.GetTimeByCheckpoint(points, 6));
        Assert.Equal(80, Tool.GetTimeByCheckpoint(points, 9));
    }

    [Fact]
    public void MissingDistanceOrEmptyReplayDoesNotInventACheckpoint()
    {
        List<ReplayDetailsPerCheckpoint> points = [];
        Tool.RecordCheckpoint(points, new GameData { LapDistance = 1 }, 10);
        Tool.RecordCheckpoint(points, new GameData { TrackLength = 100, LapDistance = float.NaN }, 10);
        Assert.Empty(points);
        Assert.Equal(0, Tool.GetTimeByCheckpoint(points, 1));
    }
}
