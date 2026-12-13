using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class AdHocPlaybackTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(100.5f, 1)]
    [InlineData(200, 1)]
    [InlineData(200.1f, 3)]
    [InlineData(300, 3)]
    [InlineData(301, 4)]
    public void JoinOrResumeStartsAtFirstCallAtOrAheadOfTheCar(float distance, int expected)
    {
        AudioFile[] calls = [new() { Distance = 100 }, new() { Distance = 200 },
            new() { Distance = 200 }, new() { Distance = 300 }];
        Assert.Equal(expected, ProfileManager.FindNextPacenote(calls, distance));
    }
}
