using Xunit;
using ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class InGameOverlayConnectionTests
{
    [Theory]
    [InlineData("dx11")]
    [InlineData("dx12")]
    [InlineData("vulkan")]
    public async Task StartAndWindowReplacementUseAutomaticSelection(string selectedApi)
    {
        var control = new FakeControl { SelectedApi = selectedApi };
        ulong window = 42;
        var connection = new InGameOverlayConnection(control, () => window);
        var started = await connection.StartAsync(1234);
        Assert.Equal(new[] { "query", "stop", "start:auto:42" }, control.Commands);
        Assert.True(connection.IsRendering(started));
        window = 43;
        var retargeted = await connection.QueryAsync();
        Assert.Equal("start:auto:43", control.Commands[^1]);
        Assert.Equal(43ul, connection.Window);
        Assert.True(connection.IsRendering(retargeted));
        Assert.False(connection.IsRendering(started));
        await connection.StopAsync();
        Assert.False(connection.NeedsStop);
    }

    [Fact]
    public async Task MissingCapabilitiesFailBeforeRendererMutation()
    {
        var control = new FakeControl { AvailableApis = [] };
        var connection = new InGameOverlayConnection(control, () => 42);
        await Assert.ThrowsAsync<InvalidOperationException>(() => connection.StartAsync(1234));
        Assert.Equal(new[] { "query" }, control.Commands);
        Assert.False(connection.NeedsStop);
    }

    [Fact]
    public async Task FailedStartStillRequiresStopAcknowledgement()
    {
        var control = new FakeControl { FailStart = true };
        var connection = new InGameOverlayConnection(control, () => 42);
        await Assert.ThrowsAsync<TimeoutException>(() => connection.StartAsync(1234));
        Assert.True(connection.NeedsStop);
        control.RejectStop = true;
        await Assert.ThrowsAsync<IOException>(() => connection.StopAsync());
        Assert.True(connection.NeedsStop);
        control.RejectStop = false;
        await connection.StopAsync();
        Assert.False(connection.NeedsStop);
    }

    [Fact]
    public async Task RendererDiagnosticDoesNotPreventWindowRecovery()
    {
        var control = new FakeControl();
        ulong window = 42;
        var connection = new InGameOverlayConnection(control, () => window);
        await connection.StartAsync(1234);
        control.RenderError = "DXGI window mismatch";
        var waiting = await connection.QueryAsync();
        Assert.False(connection.IsRendering(waiting));
        window = 43;
        control.RenderError = "";
        Assert.True(connection.IsRendering(await connection.QueryAsync()));
    }

    [Fact]
    public async Task OwnershipChangeIsRejectedBeforeRetargeting()
    {
        var control = new FakeControl();
        ulong window = 42;
        var connection = new InGameOverlayConnection(control, () => window);
        await connection.StartAsync(1234);
        control.Port = 9999;
        window = 43;
        await Assert.ThrowsAsync<InvalidOperationException>(() => connection.QueryAsync());
        Assert.Equal("query", control.Commands[^1]);
        Assert.Equal(42ul, connection.Window);
    }

    private sealed class FakeControl : IInGameOverlayControl
    {
        public List<string> Commands { get; } = [];
        public string[] AvailableApis { get; set; } = ["dx9", "dx10", "dx11", "dx12", "vulkan"];
        public string SelectedApi { get; set; } = "dx12";
        public string RenderError { get; set; } = "";
        public bool FailStart { get; set; }
        public bool RejectStop { get; set; }
        public int Port { get; set; }
        private bool started;
        private ulong window;

        public Task<InGameOverlayStatus> QueryAsync(CancellationToken cancellationToken = default)
        { Commands.Add("query"); return Task.FromResult(Status()); }
        public Task<InGameOverlayStatus> StartAsync(int port, string api = "auto", CancellationToken cancellationToken = default, ulong targetWindow = 0)
        {
            Commands.Add($"start:{api}:{targetWindow}");
            started = true; Port = port; window = targetWindow;
            if (FailStart) throw new TimeoutException("Start acknowledgement lost");
            return Task.FromResult(Status());
        }
        public Task<InGameOverlayStatus> StopAsync(CancellationToken cancellationToken = default)
        { Commands.Add("stop"); if (!RejectStop) started = false; return Task.FromResult(Status()); }
        private InGameOverlayStatus Status() => new()
        {
            Version = 1, ModuleVersion = 1, Pid = 123, Instance = "123:456", Ok = true,
            Started = started, Port = Port, RequestedApi = "auto", SelectedApi = SelectedApi,
            SubmittedFrames = started ? 1ul : 0ul, Window = window, LastFrameAgeMs = 0,
            RenderError = RenderError, AvailableApis = AvailableApis
        };
    }
}
