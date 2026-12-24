using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Tests.Base;

[Collection("ConfigStartup")]
public class ObsConnectionStatusTest
{
    [Fact]
    public async Task FailedProbeCannotOverrideDisabledStatus()
    {
        var config = Config.Instance;
        var original = (config.ReplayOBSSave, config.ReplayOBSWebsocketUrl, config.ReplayOBSWebsocketTimeout);
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var manager = ObsManager.Instance;
        try
        {
            config.ReplayOBSSave = true;
            config.ReplayOBSWebsocketUrl = $"ws://{listener.LocalEndpoint}";
            config.ReplayOBSWebsocketTimeout = 3000;
            var attempt = manager.Connect();
            using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            config.ReplayOBSSave = false;
            manager.RefreshConnectionStatus();
            client.Close();
            listener.Stop();
            Assert.False(await attempt.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(ObsConnectionState.Disabled, manager.ConnectionStatus.State);
        }
        finally
        {
            (config.ReplayOBSSave, config.ReplayOBSWebsocketUrl, config.ReplayOBSWebsocketTimeout) = original;
            manager.RefreshConnectionStatus();
        }
    }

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
    public void DisconnectDuringStatusCheckCancelsStart()
    {
        var session = new ObsRecordingSession();
        session.TryStart(session.Begin(), () => { session.Release(); return false; },
            () => Assert.Fail("Disconnected during status check"), () => "recording.mp4");
        Assert.Empty(session.Stop());
    }

    [Fact]
    public void ExternalStopDuringStartCannotClaimTheNextManualRecording()
    {
        var session = new ObsRecordingSession();
        session.TryStart(session.Begin(), () => false, session.Release, () => "manual.mp4");
        Assert.False(session.IsRecording);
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
