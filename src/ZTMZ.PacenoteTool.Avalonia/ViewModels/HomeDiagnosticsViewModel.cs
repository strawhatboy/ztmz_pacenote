using System;
using ZTMZ.PacenoteTool.Core;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Avalonia.ViewModels;

internal partial class HomeDiagnosticsViewModel : ObservableObject
{
    private static readonly IBrush Waiting = new SolidColorBrush(Color.Parse("#66727D"));
    private static readonly IBrush Healthy = new SolidColorBrush(Color.Parse("#198754"));
    private static readonly IBrush Failed = new SolidColorBrush(Color.Parse("#C13D3D"));
    [ObservableProperty] private string _gameStatus = string.Empty;
    [ObservableProperty] private string _gameActivity = string.Empty;
    [ObservableProperty] private string _processWarning = string.Empty;
    [ObservableProperty] private string _processHelp = string.Empty;
    public bool GameAccessBlocked { get; private set; }
    [ObservableProperty] private string _transportLabel = string.Empty;
    [ObservableProperty] private string _transportStatus = string.Empty;
    [ObservableProperty] private string _transportActivity = string.Empty;
    [ObservableProperty] private string _transportTooltip = string.Empty;
    [ObservableProperty] private IBrush _transportBrush = Waiting;
    [ObservableProperty] private string _audioStatus = string.Empty;
    [ObservableProperty] private string _audioActivity = string.Empty;
    [ObservableProperty] private string _audioTooltip = string.Empty;
    [ObservableProperty] private IBrush _audioBrush = Waiting;
    [ObservableProperty] private string _dashboardStatus = string.Empty;
    [ObservableProperty] private string _dashboardActivity = string.Empty;
    [ObservableProperty] private string _dashboardTooltip = string.Empty;
    [ObservableProperty] private IBrush _dashboardBrush = Waiting;

    public void Apply(DesktopRuntimeSnapshot snapshot)
    {
        var diagnostics = snapshot.Diagnostics;
        var freshTelemetry = snapshot.ActiveGame != null && snapshot.LastTelemetryUtc is { } last &&
            DateTimeOffset.UtcNow - last < TimeSpan.FromSeconds(5);
        GameStatus = snapshot.ActiveGame?.Name ?? Text("gameSession.waitingForGame");
        var state = diagnostics?.Game.State ?? "Unknown";
        GameActivity = snapshot.ActiveGame == null ? Text("gameSession.noSupportedGameDetected") :
            Text("diagnostics.gameState" + state) +
            (string.IsNullOrWhiteSpace(snapshot.CurrentTrack) ? "" : " | " + snapshot.CurrentTrack);
        if (snapshot.ActiveGame is { ConnectionState: DesktopGameConnectionState.Failed, SetupFailure: { } code }
            && !GameSetupPrompt.IsProcessIssue(code))
            GameActivity = Text(GameSetupPrompt.PrerequisiteLabelKey(code));
        TransportLabel = Text("homeStatus.telemetry");
        TransportStatus = Text("homeStatus.waitingData");
        TransportActivity = Format("homeStatus.messages", snapshot.TelemetryCount, Time(snapshot.LastTelemetryUtc));
        TransportTooltip = TransportActivity;
        TransportBrush = freshTelemetry ? Healthy : Waiting;
        if (diagnostics?.Udp is { } udp)
        {
            TransportLabel = Text("diagnostics.udp");
            TransportStatus = (udp.IsListening ? Text("diagnostics.listening") : Text("diagnostics.stopped")) + " | " + udp.Endpoint;
            TransportActivity = Format("homeStatus.messages", udp.PacketCount, Time(udp.LastPacketUtc));
            TransportTooltip = $"{TransportStatus}\n{TransportActivity}\n{udp.LastPacketSize} B | {udp.SecondsWithoutMessage}s\n{udp.LastError}";
            if (!string.IsNullOrWhiteSpace(udp.LastError)) TransportBrush = Failed;
        }
        else if (freshTelemetry) TransportStatus = Text("gameSession.connected");

        if (diagnostics?.LocalBridge is { } bridge)
        {
            TransportLabel = diagnostics.Udp == null ? Text("diagnostics.transportBridge") : "UDP / " + Text("diagnostics.transportBridge");
            var bridgeStatus = Text(bridge.UnavailableReasonKey ?? (!bridge.IsEnabled ? "homeStatus.bridgeDisabled" :
                !bridge.IsAvailable ? "homeStatus.bridgeMissing" :
                bridge.IsInjected ? "gameSession.connected" : "homeStatus.bridgeWaiting"));
            TransportStatus = bridgeStatus;
            TransportActivity = bridge.Detail == bridgeStatus ? string.Empty : bridge.Detail;
            TransportTooltip = $"{bridge.Name}\n{bridgeStatus}\n" +
                (string.IsNullOrEmpty(TransportActivity) ? "" : TransportActivity + "\n") +
                Format("homeStatus.messages", snapshot.TelemetryCount, Time(snapshot.LastTelemetryUtc)) +
                (diagnostics.Udp == null ? "" : $"\nUDP: {diagnostics.Udp.Endpoint} | {diagnostics.Udp.PacketCount}");
            if (TransportBrush != Failed)
                TransportBrush = diagnostics.Game.IsRunning && bridge.IsEnabled && bridge.IsInjected ? Healthy : Waiting;
        }

        if (diagnostics?.BridgeActionKey() is { } action)
        {
            var message = Text(action);
            if (message != TransportStatus) TransportTooltip = message + "\n" + TransportTooltip;
            TransportStatus = message;
            TransportBrush = Failed;
        }
        if (diagnostics?.FailedRequiredListener() is { } stopped)
        {
            TransportActivity = $"{stopped.Name} | {Text("diagnostics.stopped")} | {stopped.Endpoint}";
            TransportTooltip = TransportActivity + "\n" + TransportTooltip;
            TransportBrush = Failed;
        }

        // A process error belongs to the live game. Stale initialization failures must not survive recovery.
        var accessCode = diagnostics?.Game is { IsRunning: true } game && game.Name == snapshot.ActiveGame?.Name
            && GameSetupPrompt.IsProcessIssue(game.Prerequisite.Code) ? game.Prerequisite.Code : null;
        ProcessWarning = accessCode == null ? string.Empty : Text(GameSetupPrompt.PrerequisiteLabelKey(accessCode));
        ProcessHelp = accessCode == null ? string.Empty :
            Text(accessCode == nameof(PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED) ? "gameAccess.update" : "gameAccess.normal");
        GameAccessBlocked = accessCode != null && !GameSetupPrompt.IsOptionalProcessIssue(accessCode);
        if (GameAccessBlocked)
        {
            TransportStatus = Text("gameSession.connectionFailed");
            TransportActivity = ProcessWarning;
            TransportTooltip = ProcessWarning + "\n" + ProcessHelp;
            TransportBrush = Failed;
        }

        var audio = diagnostics?.Audio;
        var muted = audio?.IsMuted == true || snapshot.Controls?.IsMuted == true;
        var device = snapshot.Controls?.SelectedOutputDevice?.Name ?? Text("diagnostics.inactive");
        AudioStatus = (muted ? Text("audioStatus.muted") + " | " : "") +
            Format("homeStatus.audioDevice", device, audio?.DesiredLatencyMilliseconds ?? 0);
        AudioActivity = Format("homeStatus.queuedSounds", audio?.QueuedSoundCount ?? 0, Time(audio?.LastSoundQueuedUtc));
        AudioTooltip = $"{AudioStatus}\n{snapshot.Controls?.SelectedCodriver?.DisplayText}\n{AudioActivity}\n{audio?.LastError}";
        AudioBrush = !string.IsNullOrWhiteSpace(audio?.LastError) ? Failed : audio?.IsActive == true && !muted ? Healthy : Waiting;
        if (!string.IsNullOrWhiteSpace(audio?.LastError)) AudioActivity = audio.LastError;
        var dashboard = diagnostics?.WebDashboard;
        DashboardStatus = Text(dashboard?.State switch
        {
            "Running" => "dashboardStatus.running",
            "PortUnavailable" => "dashboardStatus.portUnavailable",
            "Error" => "dashboardStatus.error",
            _ => "dashboardStatus.stopped"
        });
        DashboardActivity = Format("homeStatus.dashboardClients", dashboard?.ConnectedClientCount ?? 0, dashboard?.TargetFrameRate ?? 0);
        DashboardTooltip = $"{dashboard?.Url}\n{DashboardActivity}\n" + Format("homeStatus.lastActivity", Time(dashboard?.LastRenderedFrameUtc)) + $"\n{dashboard?.ErrorMessage}";
        DashboardBrush = dashboard?.State is "PortUnavailable" or "Error" ? Failed : dashboard?.State == "Running" ? Healthy : Waiting;
        if (!string.IsNullOrWhiteSpace(dashboard?.ErrorMessage)) DashboardActivity = dashboard.ErrorMessage;
    }

    private static string Text(string key) => AvaloniaLocalization.Get(key);
    private static string Format(string key, params object[] args) => AvaloniaLocalization.Format(key, args);
    private static string Time(DateTimeOffset? value) => value?.ToLocalTime().ToString("HH:mm:ss") ?? Text("diagnostics.none");
}
