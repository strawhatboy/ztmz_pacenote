using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class WebDashboardRuntimeTest
{
    [Theory]
    [InlineData(DashboardOutputTarget.Overlay)]
    [InlineData(DashboardOutputTarget.Web)]
    public async Task WidgetTogglesAndSettingsKeepTheConnectedClientAndOtherDashboards(DashboardOutputTarget target)
    {
        using var files = new TemporaryDashboardFiles();
        var gauges = $"gauges-{Guid.NewGuid():N}";
        var damage = $"damage-{Guid.NewGuid():N}";
        files.CreateDashboard(gauges);
        files.CreateDashboard(damage);
        Config.Instance.SetDashboardOutputTarget(gauges, target);
        Config.Instance.SetDashboardOutputTarget(damage, DashboardOutputTarget.None);
        using var runtime = new WebDashboardRuntime();
        using var tool = new ZTMZPacenoteTool();
        using var controller = new WebDashboardRuntimeController(tool,
            new(files.DashboardsPath, files.RootPath, SupportsNativeOverlay: true,
                OutputTarget: target, LoopbackOnly: true), runtime);
        var port = GetAvailablePort();
        controller.Configure(true, port, 60);
        var gaugeId = runtime.Dashboards.Select((d, i) => (d, i)).Single(p => p.d.Id == gauges).i;
        var damageId = runtime.Dashboards.Select((d, i) => (d, i)).Single(p => p.d.Id == damage).i;
        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), timeout.Token);
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"browserLuaCapabilities\",\"supported\":true}"),
                WebSocketMessageType.Text, true, timeout.Token);
            long revision = 0;
            foreach (var (enabled, value) in new[] { (false, 73), (true, 73), (false, 73), (true, 73), (true, 99) })
            {
                Config.Instance.SetDashboardOutputTarget(damage, enabled ? target : DashboardOutputTarget.None);
                File.WriteAllText(Path.Combine(files.DashboardsPath, damage, Constants.FILE_USER_SETTINGS),
                    JsonSerializer.Serialize(new { PropertyValue = new[] { value } }));
                var before = runtime.GetDiagnostics().RenderedFrameCount;
                await Task.Run(controller.Reload).WaitAsync(timeout.Token);
                Assert.Equal(port, controller.Status.Port);
                Assert.True(runtime.GetDiagnostics().RenderedFrameCount >= before);
                using var scene = await ReadNextSceneAsync(revision);
                revision = scene.RootElement.GetProperty("sceneRevision").GetInt64();
                var widgets = scene.RootElement.GetProperty("dashboards").EnumerateArray().ToArray();
                Assert.Contains(widgets, d => d.GetProperty("id").GetInt32() == gaugeId);
                Assert.Equal(enabled ? 2 : 1, widgets.Length);
                if (enabled)
                    Assert.Equal(value, widgets.Single(d => d.GetProperty("id").GetInt32() == damageId)
                        .GetProperty("settings").GetProperty("test.value").GetInt32());
                Assert.Equal(WebSocketState.Open, socket.State);
                Assert.Equal(1, runtime.ClientCount);
            }

            using var http = new HttpClient();
            using var package = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/api/dashboard/{damageId}"));
            Assert.Equal(99, package.RootElement.GetProperty("settings").GetProperty("test.value").GetInt32());

            async Task<JsonDocument> ReadNextSceneAsync(long after)
            {
                while (true)
                {
                    using var bytes = new MemoryStream();
                    var buffer = new byte[4096];
                    WebSocketReceiveResult part;
                    do
                    {
                        var receive = socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
                        while (!receive.IsCompleted)
                        {
                            await runtime.PublishTelemetryAsync(default, new GameContext { TrackName = "Current stage" });
                            await Task.WhenAny(receive, Task.Delay(20, timeout.Token));
                            timeout.Token.ThrowIfCancellationRequested();
                        }
                        part = await receive;
                        Assert.Equal(WebSocketMessageType.Text, part.MessageType);
                        bytes.Write(buffer, 0, part.Count);
                    } while (!part.EndOfMessage);
                    var message = JsonDocument.Parse(bytes.ToArray());
                    if (message.RootElement.TryGetProperty("dashboards", out _) &&
                        message.RootElement.GetProperty("sceneRevision").GetInt64() > after)
                    {
                        Assert.Equal("Current stage", message.RootElement.GetProperty("context").GetProperty("TrackName").GetString());
                        return message;
                    }
                    message.Dispose();
                }
            }
        }
        finally
        {
            socket.Abort();
            Config.Instance.SetDashboardOutputTarget(gauges, DashboardOutputTarget.None);
            Config.Instance.SetDashboardOutputTarget(damage, DashboardOutputTarget.None);
        }
    }

    [Fact]
    public async Task PrivateOverlayRuntimeSurvivesWebStopAndSendsEmptyScenes()
    {
        using var files = new TemporaryDashboardFiles();
        bool enabled = true;
        var definitions = new[]
        {
            new WebDashboardDefinition { Id = "overlay", PackagePath = files.DashboardsPath,
                SupportsWebDashboardClientLua = true,
                OutputTargetProvider = () => enabled ? DashboardOutputTarget.Overlay : DashboardOutputTarget.None },
            new WebDashboardDefinition { Id = "web", PackagePath = files.DashboardsPath,
                SupportsWebDashboardClientLua = true, OutputTargetProvider = () => DashboardOutputTarget.Web }
        };
        using var overlay = new WebDashboardRuntime();
        using var web = new WebDashboardRuntime();
        overlay.Start(new(files.DashboardsPath, files.RootPath, 0, 60,
            SupportsNativeOverlay: true, OutputTarget: DashboardOutputTarget.Overlay, LoopbackOnly: true), definitions);
        web.Start(new(files.DashboardsPath, files.RootPath, 0, 60, LoopbackOnly: true), definitions);
        Assert.InRange(overlay.Status.Port, 1, 65535);
        Assert.NotEqual(overlay.Status.Port, web.Status.Port);
        Assert.StartsWith("http://127.0.0.1:", overlay.Status.Url);
        web.Stop();
        using var visible = await ReadSceneAsync(overlay, true);
        Assert.Single(visible.RootElement.GetProperty("dashboards").EnumerateArray());
        using var hidden = await ReadSceneAsync(overlay, false);
        Assert.Empty(hidden.RootElement.GetProperty("dashboards").EnumerateArray());
        enabled = false;
        using var disabled = await ReadSceneAsync(overlay, true);
        Assert.Empty(disabled.RootElement.GetProperty("dashboards").EnumerateArray());
        Assert.True(overlay.Status.IsRunning);
    }

    [Fact]
    public async Task HybridTelemetryReachesOverlayClientsAndMissingDataIsOmitted()
    {
        using var files = new TemporaryDashboardFiles();
        using var runtime = new WebDashboardRuntime();
        runtime.Start(new(files.DashboardsPath, files.RootPath, 0, 60,
            SupportsNativeOverlay: true, OutputTarget: DashboardOutputTarget.Overlay, LoopbackOnly: true),
            [new WebDashboardDefinition { Id = "overlay", PackagePath = files.DashboardsPath,
                SupportsWebDashboardClientLua = true, OutputTargetProvider = () => DashboardOutputTarget.Overlay }]);
        var hybrid = new HybridTelemetrySnapshot("wrcg", DateTimeOffset.UtcNow)
        { BatteryChargeFraction = .8f, BoostProgressFraction = .5f, BoostActive = false, BoostReady = false, BoostMap = 2 };
        using var scene = await ReadSceneAsync(runtime, true, new GameData { Hybrid = hybrid });
        var wire = scene.RootElement.GetProperty("data").GetProperty("Hybrid");
        Assert.Equal(.8f, wire.GetProperty("BatteryChargeFraction").GetSingle());
        Assert.Equal(.5f, wire.GetProperty("BoostProgressFraction").GetSingle());
        Assert.False(wire.GetProperty("BoostActive").GetBoolean());
        Assert.Equal(2, wire.GetProperty("BoostMap").GetInt32());
        using var unavailable = await ReadSceneAsync(runtime, true);
        Assert.False(unavailable.RootElement.GetProperty("data").TryGetProperty("Hybrid", out _));
    }

    private static async Task<JsonDocument> ReadSceneAsync(WebDashboardRuntime runtime, bool visible, GameData data = default)
    {
        using var socket = new ClientWebSocket();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{runtime.Status.Port}/ws"), deadline.Token);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"browserLuaCapabilities\",\"supported\":true}"),
            WebSocketMessageType.Text, true, deadline.Token);
        var publisher = Task.Run(async () =>
        {
            try
            {
                while (!deadline.IsCancellationRequested)
                {
                    await runtime.PublishTelemetryAsync(data, new GameContext(), visible);
                    await Task.Delay(20, deadline.Token);
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        });
        try
        {
            using var bytes = new MemoryStream();
            var buffer = new byte[4096];
            WebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), deadline.Token);
                bytes.Write(buffer, 0, part.Count);
            } while (!part.EndOfMessage);
            return JsonDocument.Parse(bytes.ToArray());
        }
        finally {deadline.Cancel();await publisher;socket.Abort();}
    }

    [Fact]
    public async Task RuntimeServesPortableDashboardCatalogAndStaticClient()
    {
        using var files = new TemporaryDashboardFiles();
        var dashboardId = $"portable-test-{Guid.NewGuid():N}";
        files.CreateDashboard(dashboardId);

        var catalog = new WebDashboardCatalog().Load(
            files.DashboardsPath,
            supportsNativeOverlay: false);
        var definition = Assert.Single(catalog);
        Assert.Equal(dashboardId, definition.Id);
        Assert.True(definition.SupportsWebDashboardClientLua);
        Assert.Equal(42L, definition.GetSettings()["test.value"]);

        var port = GetAvailablePort();
        using var runtime = new WebDashboardRuntime();
        runtime.Start(new WebDashboardRuntimeOptions(
            files.DashboardsPath,
            files.RootPath,
            port,
            61));

        Assert.True(runtime.Status.IsRunning);
        Assert.Equal(61, runtime.GetDiagnostics().TargetFrameRate);

        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        Assert.Equal("portable dashboard client", await client.GetStringAsync("/"));

        using var dashboardsResponse = JsonDocument.Parse(
            await client.GetStringAsync("/api/dashboards"));
        var listedDashboard = Assert.Single(dashboardsResponse.RootElement.EnumerateArray());
        Assert.Equal("Portable test", listedDashboard.GetProperty("name").GetString());
        Assert.True(listedDashboard.GetProperty("webEnabled").GetBoolean());
        Assert.False(listedDashboard.GetProperty("overlayEnabled").GetBoolean());
        Assert.Equal("web", listedDashboard.GetProperty("outputTarget").GetString());

        using var packageResponse = JsonDocument.Parse(
            await client.GetStringAsync("/api/dashboard/0"));
        Assert.Contains(
            "drawText",
            packageResponse.RootElement.GetProperty("luaScript").GetString());
        Assert.Equal(
            42,
            packageResponse.RootElement.GetProperty("settings").GetProperty("test.value").GetInt32());

        runtime.Stop();
        Assert.Equal(WebDashboardServerState.Stopped, runtime.Status.State);
    }

    [Fact]
    public void ControllerOwnsRuntimeBridgeAndSupportsLiveFrameRateChanges()
    {
        using var files = new TemporaryDashboardFiles();
        files.CreateDashboard($"portable-controller-{Guid.NewGuid():N}");
        using var tool = new ZTMZPacenoteTool();
        using var controller = new WebDashboardRuntimeController(
            tool,
            new WebDashboardRuntimeControllerOptions(
                files.DashboardsPath,
                files.RootPath));
        var statusChanges = 0;
        controller.StatusChanged += (_, _) => statusChanges++;
        var port = GetAvailablePort();

        controller.Configure(true, port, 30);

        Assert.True(controller.Status.IsRunning);
        Assert.Equal(port, controller.Status.Port);
        Assert.Equal(30, controller.Diagnostics.TargetFrameRate);

        controller.Configure(true, port, 75);

        Assert.True(controller.Status.IsRunning);
        Assert.Equal(75, controller.Diagnostics.TargetFrameRate);

        controller.Configure(false, port, 75);

        Assert.False(controller.Status.IsRunning);
        Assert.Equal(WebDashboardServerState.Stopped.ToString(), controller.Status.State);
        Assert.Equal(3, statusChanges);
    }

    [Fact]
    public void ControllerReportsInvalidPortWithoutStartingTheRuntime()
    {
        using var files = new TemporaryDashboardFiles();
        using var tool = new ZTMZPacenoteTool();
        using var controller = new WebDashboardRuntimeController(
            tool,
            new WebDashboardRuntimeControllerOptions(
                files.DashboardsPath,
                files.RootPath));

        controller.Configure(true, 80, 60);

        Assert.False(controller.Status.IsRunning);
        Assert.Equal(
            WebDashboardServerState.PortUnavailable.ToString(),
            controller.Status.State);
        Assert.Contains("1024", controller.Status.ErrorMessage);
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class TemporaryDashboardFiles : IDisposable
    {
        public TemporaryDashboardFiles()
        {
            RootPath = Path.Combine(
                Path.GetTempPath(),
                $"ztmz-web-dashboard-test-{Guid.NewGuid():N}");
            DashboardsPath = Path.Combine(RootPath, "dashboards");
            Directory.CreateDirectory(Path.Combine(RootPath, "wwwroot"));
            Directory.CreateDirectory(DashboardsPath);
            File.WriteAllText(
                Path.Combine(RootPath, "wwwroot", "index.html"),
                "portable dashboard client");
        }

        public string RootPath { get; }

        public string DashboardsPath { get; }

        public void CreateDashboard(string dashboardId)
        {
            var packagePath = Path.Combine(DashboardsPath, dashboardId);
            Directory.CreateDirectory(packagePath);
            File.WriteAllText(
                Path.Combine(packagePath, Constants.DASHBOARD_INFO_FILE_NAME),
                """
                {
                  "Name": "Portable test",
                  "Description": "Cross-platform dashboard test",
                  "Author": "ZTMZ",
                  "Version": "1.0.0",
                  "SupportsWebDashboardClientLua": true,
                  "ImageResources": {},
                  "ImageResourcesInDirectory": {},
                  "IsEnabled": true
                }
                """);
            File.WriteAllText(
                Path.Combine(packagePath, Constants.FILE_SETTINGS),
                """
                {
                  "PropertyName": { "test.value": "test.tooltip" },
                  "PropertyValue": [42],
                  "ValueRange": [[]]
                }
                """);
            File.WriteAllText(
                Path.Combine(packagePath, Constants.FILE_LUA_SCRIPT),
                "function draw(g, data, ctx) g:drawText('portable') end");
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }
}
