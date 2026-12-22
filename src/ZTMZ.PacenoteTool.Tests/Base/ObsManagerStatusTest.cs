using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Tests.Base;

public class ObsConnectionStatusTest
{
    [Theory]
    [InlineData(ObsConnectionState.Disabled, false)]
    [InlineData(ObsConnectionState.Disconnected, false)]
    [InlineData(ObsConnectionState.Connecting, false)]
    [InlineData(ObsConnectionState.Connected, true)]
    [InlineData(ObsConnectionState.Failed, false)]
    public void IsConnectedOnlyForConnectedState(ObsConnectionState state, bool expected)
    {
        var status = new ObsConnectionStatus(state, string.Empty);

        Assert.Equal(expected, status.IsConnected);
    }
}

public class ObsRecordingSessionTest
{
    [Fact]
    public void ManualRecordingIsNeverStoppedByStageCleanup()
    {
        var session = new ObsRecordingSession();
        session.TryStart(session.Begin(), () => true, () => Assert.Fail("Already recording"), () => "manual.mp4");
        Assert.Empty(session.Stop());
    }

    [Fact]
    public void LateConnectionCannotStartRecordingAfterStageEnds()
    {
        var session = new ObsRecordingSession();
        var old = session.Begin();
        Assert.Empty(session.Stop());
        var next = session.Begin();
        session.TryStart(old, () => false, () => Assert.Fail("Late start"), () => "old.mp4");
        session.TryStart(next, () => false, () => { }, () => "next.mp4");
        Assert.Equal("next.mp4", session.Stop());
        Assert.Empty(session.Stop());
    }

    [Fact]
    public void FailedStartAndExternalStopBothLeaveCleanupWithNoFile()
    {
        var session = new ObsRecordingSession();
        Assert.Throws<InvalidOperationException>(() => session.TryStart(session.Begin(), () => false,
            () => throw new InvalidOperationException(), () => "manual.mp4"));
        Assert.Empty(session.Stop());
        session.TryStart(session.Begin(), () => false, () => { }, () => "stage.mp4");
        session.Release();
        Assert.Empty(session.Stop());
    }
}
