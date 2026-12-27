using Avalonia.Headless.XUnit;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Avalonia.ViewModels;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public sealed class HomeDiagnosticsTest
{
    [AvaloniaFact]
    public void DisabledBridgeRequiresActionOnlyWhileGameIsRunning()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(new("WRC7", false, true, false, ""));
        vm.Apply(snapshot);
        Assert.Contains("Enable", vm.TransportStatus);
        var red = vm.TransportBrush;
        Assert.Equal("#ffc13d3d", red.ToString()!.ToLowerInvariant());
        var diagnostics = snapshot.Diagnostics!;
        vm.Apply(snapshot with { Diagnostics = diagnostics with { Game = diagnostics.Game with { IsRunning = false } } });
        Assert.NotEqual(red, vm.TransportBrush);
        vm.Apply(snapshot with { Diagnostics = diagnostics with { LocalBridge = diagnostics.LocalBridge! with { IsEnabled = true } } });
        Assert.NotEqual(red, vm.TransportBrush);
    }

    [AvaloniaFact]
    public void UnsupportedGameEditionDoesNotReportMissingBridgeFiles()
    {
        InitializeLanguage();
        const string key = "game.wrc7.unsupportedVoice";
        var vm = new HomeDiagnosticsViewModel();
        var unavailable = new LocalBridgeDiagnosticsInfo("WRC7", true, false, false, "");
        var snapshot = Snapshot(unavailable with { UnavailableReasonKey = key });
        Assert.Equal(key, snapshot.Diagnostics!.BridgeActionKey());
        vm.Apply(snapshot);
        Assert.Contains("WRC 7", vm.TransportStatus);
        Assert.DoesNotContain("missing", vm.TransportTooltip, StringComparison.OrdinalIgnoreCase);
        var missing = Snapshot(unavailable);
        Assert.Equal("homeStatus.bridgeMissing", missing.Diagnostics!.BridgeActionKey());
    }

    [AvaloniaFact]
    public void UnsupportedEditionTakesPriorityOverAnEnablePrompt()
    {
        InitializeLanguage();
        const string key = "game.wrc9.unsupportedVoice";
        var detail = AvaloniaLocalization.Get(key);
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(new("WRC9", false, false, false, detail) { UnavailableReasonKey = key });
        Assert.Equal(key, snapshot.Diagnostics!.BridgeActionKey());
        vm.Apply(snapshot);
        Assert.Contains("WRC 9", vm.TransportStatus);
        Assert.Equal(detail, vm.TransportStatus);
        Assert.Empty(vm.TransportActivity);
        Assert.Single(vm.TransportTooltip.Split('\n'), line => line == detail);
        Assert.DoesNotContain(AvaloniaLocalization.Get("homeStatus.enableBridge"), vm.TransportTooltip);
    }

    [AvaloniaFact]
    public void RequiredStoppedUdpListenerStaysRedWithConnectedBridge()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(new("Bridge", true, true, true, ""));
        var udp = new UdpDiagnosticsInfo("UDP", false, false, "localhost:20777", 0, 0, null, 0, null, "", []);
        var diagnostics = snapshot.Diagnostics! with { Udp = udp };
        vm.Apply(snapshot with { Diagnostics = diagnostics });
        Assert.Contains(udp.Endpoint, vm.TransportActivity);
        var red = vm.TransportBrush;
        vm.Apply(snapshot with { Diagnostics = diagnostics with { Udp = udp with { IsOptional = true } } });
        Assert.NotEqual(red, vm.TransportBrush);
    }

    [AvaloniaFact]
    public void DetectedGameDoesNotClaimItsBridgeIsConnectedAndShowsRelayError()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(new("WRC7", true, true, false, "Relay could not reach the game"));
        vm.Apply(snapshot);
        Assert.Equal("Bridge", vm.TransportLabel);
        Assert.Equal("Waiting for live pacenotes", vm.TransportStatus);
        Assert.Contains("Relay could not reach the game", vm.TransportActivity);
        Assert.Contains("12 messages", vm.TransportTooltip);
        Assert.Contains("Paused", vm.GameActivity);
        Assert.Contains("Luceram", vm.GameActivity);
        vm.Apply(snapshot with { Diagnostics = snapshot.Diagnostics! with
        {
            LocalBridge = new("WRC7", true, true, true, "Live pacenotes connected")
        }});
        Assert.Equal("Connected", vm.TransportStatus);
    }

    [AvaloniaFact]
    public void AudioStatusReflectsEngineMuteAndRecoveryWithoutProfileControls()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(null);
        var diagnostics = snapshot.Diagnostics!;
        vm.Apply(snapshot);
        var healthy = vm.AudioBrush;
        var muted = AvaloniaLocalization.Get("audioStatus.muted");
        vm.Apply(snapshot with { Diagnostics = diagnostics with { Audio = diagnostics.Audio with { IsMuted = true } } });
        Assert.StartsWith(muted, vm.AudioStatus);
        Assert.NotEqual(healthy, vm.AudioBrush);
        vm.Apply(snapshot);
        Assert.DoesNotContain(muted, vm.AudioStatus);
        Assert.Equal(healthy, vm.AudioBrush);
    }

    [AvaloniaFact]
    public void ShowsUdpActivityAudioQueueAndDashboardFailures()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(null);
        vm.Apply(snapshot with { Diagnostics = snapshot.Diagnostics! with
        {
            Udp = new("Telemetry", true, false, "127.0.0.1:20777", 1, 42,
                DateTimeOffset.UtcNow, 128, null, "", []),
            WebDashboard = new("PortUnavailable", 8080, "", "Address in use", 0, 60, 0, null)
        }});
        Assert.Equal("UDP telemetry", vm.TransportLabel);
        Assert.Contains("20777", vm.TransportStatus);
        Assert.Contains("42 messages", vm.TransportActivity);
        Assert.Contains("9 sounds queued", vm.AudioActivity);
        Assert.Contains("175 ms", vm.AudioStatus);
        Assert.Equal("Port unavailable", vm.DashboardStatus);
        Assert.Equal("Address in use", vm.DashboardActivity);
    }

    [AvaloniaFact]
    public void FailedSetupUsesLocalizedReasonAndClearsAfterReconnect()
    {
        InitializeLanguage();
        var vm = new HomeDiagnosticsViewModel();
        var snapshot = Snapshot(null);
        vm.Apply(snapshot with { ActiveGame = new("Test", "", "", DesktopGameConnectionState.Failed, "PORT_NOT_OPEN") });
        var error = AvaloniaLocalization.Get("dialog.portNotOpen.title");
        Assert.Equal(error, vm.GameActivity);
        vm.Apply(snapshot);
        Assert.DoesNotContain(error, vm.GameActivity);
    }

    private static DesktopRuntimeSnapshot Snapshot(LocalBridgeDiagnosticsInfo? bridge) => new(
        "Ready", new("WRC 7", "", "", DesktopGameConnectionState.Waiting), "Luceram", 1, 1, 1, 1, [], null,
        new(false, false, false, 60, false, false, "Unavailable", false), true, null,
        Diagnostics: new(DateTimeOffset.UtcNow,
            new("test", "net10", "Linux", false),
            new("WRC 7", true, true, "Wrc7GameDataReader", "Bridge", "", "Paused", new("OK", true, ""), null),
            null, bridge, new(true, 0, 175, 9, DateTimeOffset.UtcNow, null, ""),
            new("Stopped", 8080, "", "", 0, 60, 0, null)),
        TelemetryCount: 12, LastTelemetryUtc: DateTimeOffset.UtcNow);

    private static void InitializeLanguage()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src/ZTMZ.PacenoteTool.I18N/lang"))) root = root.Parent;
        Assert.NotNull(root);
        I18NLoader.Instance.Initialize([Path.Combine(root.FullName, "src/ZTMZ.PacenoteTool.I18N/lang"),
            Path.Combine(root.FullName, "src/ZTMZ.PacenoteTool.KT/lang")]);
        I18NLoader.Instance.SetCulture("en-us");
    }
}
