using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class AdHocPlaybackTests
{
    [Fact]
    public void StartingGridCallsAreConsumedOnceAndFirstCallCanSeeTheNextMarker()
    {
        var manager = (ProfileManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ProfileManager));
        manager.AudioFiles = [
            new() { Distance = -5, Sound = new() },
            new() { Distance = 100, Sound = new() },
            new() { Distance = 200, Sound = new() }
        ];
        Assert.Same(manager.AudioFiles[1], manager.NextAudioFile);
        manager.PlayMinusScript();
        manager.PlayMinusScript();
        Assert.Equal(1, manager.CurrentPlayIndex);
        Assert.Same(manager.AudioFiles[1], manager.CurrentAudioFile);
        manager.CurrentPlayIndex = manager.AudioFiles.Count;
        Assert.False(manager.Play());
        Assert.Equal(manager.AudioFiles.Count, manager.CurrentPlayIndex);
        Assert.Null(manager.NextAudioFile);
    }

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
