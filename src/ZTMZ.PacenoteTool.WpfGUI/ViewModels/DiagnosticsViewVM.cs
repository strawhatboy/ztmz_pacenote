using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Services;

namespace ZTMZ.PacenoteTool.WpfGUI.ViewModels;

public partial class DiagnosticsViewVM : ObservableObject
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly SupportDiagnosticsService _diagnosticsService;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasProcessIssue;
    internal PrerequisitesCheckResultCode? ProcessIssue { get; private set; }

    [ObservableProperty]
    private bool _hasBundle;

    [ObservableProperty]
    private string _capturedAt = string.Empty;

    [ObservableProperty]
    private string _applicationStatus = string.Empty;

    [ObservableProperty]
    private string _gameName = string.Empty;

    [ObservableProperty]
    private string _gameStatus = string.Empty;

    [ObservableProperty]
    private string _prerequisiteStatus = string.Empty;

    [ObservableProperty]
    private string _udpStatus = string.Empty;

    [ObservableProperty]
    private string _transportStatusLabel = "UDP";

    [ObservableProperty]
    private string _udpActivity = string.Empty;

    [ObservableProperty]
    private string _udpTooltip = string.Empty;

    [ObservableProperty]
    private string _audioStatus = string.Empty;

    [ObservableProperty]
    private string _audioActivity = string.Empty;

    [ObservableProperty]
    private string _webDashboardStatus = string.Empty;

    [ObservableProperty]
    private string _webDashboardActivity = string.Empty;

    [ObservableProperty]
    private string _bundleStatus = string.Empty;

    [ObservableProperty]
    private Brush _bundleStatusBrush = Brushes.Gray;

    [ObservableProperty]
    private Brush _gameStatusBrush = Brushes.Gray;

    [ObservableProperty]
    private Brush _udpStatusBrush = Brushes.Gray;

    [ObservableProperty]
    private Brush _audioStatusBrush = Brushes.Gray;

    [ObservableProperty]
    private Brush _webDashboardStatusBrush = Brushes.Gray;

    public DiagnosticsViewVM(SupportDiagnosticsService diagnosticsService)
    {
        _diagnosticsService = diagnosticsService;
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            ApplySnapshot(await _diagnosticsService.CaptureAsync());
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to refresh diagnostics");
            BundleStatus = string.Format(
                I18NLoader.Instance["diagnostics.refreshFailed"],
                exception.Message);
            BundleStatusBrush = Brushes.IndianRed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshRuntimeAsync()
    {
        try
        {
            var snapshot = await _diagnosticsService.CaptureRuntimeAsync();
            if (HasProcessIssue && !GameSetupPrompt.IsProcessIssue(snapshot.Game.Prerequisite.Code))
                await RefreshAsync();
            else
                ApplySnapshot(snapshot, includePrerequisiteStatus: false);
        }
        catch (Exception exception)
        {
            Logger.Warn(exception, "Failed to refresh runtime diagnostics");
        }
    }

    [RelayCommand]
    private Task Refresh()
    {
        return RefreshAsync();
    }

    [RelayCommand]
    private async Task CreateSupportBundle()
    {
        IsBusy = true;
        try
        {
            var result = await _diagnosticsService.CreateBundleAsync();
            BundleStatus = string.Format(
                I18NLoader.Instance["diagnostics.bundleCreated"],
                result.BundlePath);
            BundleStatusBrush = Brushes.ForestGreen;
            HasBundle = true;
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to create support bundle");
            BundleStatus = string.Format(
                I18NLoader.Instance["diagnostics.bundleFailed"],
                exception.Message);
            BundleStatusBrush = Brushes.IndianRed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenSupportFolder()
    {
        try
        {
            Directory.CreateDirectory(_diagnosticsService.GetSupportFolder());
            Process.Start(new ProcessStartInfo("explorer.exe", _diagnosticsService.GetSupportFolder())
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to open support folder");
            BundleStatus = string.Format(
                I18NLoader.Instance["diagnostics.bundleFailed"],
                exception.Message);
            BundleStatusBrush = Brushes.IndianRed;
        }
    }

    private void ApplySnapshot(SupportDiagnosticsSnapshot snapshot, bool includePrerequisiteStatus = true)
    {
        CapturedAt = FormatTime(snapshot.CapturedAtUtc);
        ApplicationStatus = string.Join(
            " | ",
            snapshot.Application.Version,
            snapshot.Application.Runtime,
            snapshot.Application.OperatingSystem);

        var game = snapshot.Game;
        var selected = !string.IsNullOrWhiteSpace(game.Name);
        var gameChanged = GameName != game.Name;
        GameName = selected ? game.Name : I18NLoader.Instance["diagnostics.notSelected"];
        GameStatus = selected
            ? string.Join(" | ", GameName, GetGameTransportLabel(game.Transport), GetGameStateLabel(game.State))
            : GameName;
        ProcessIssue = GameSetupPrompt.IsProcessIssue(game.Prerequisite.Code) &&
            Enum.TryParse<PrerequisitesCheckResultCode>(game.Prerequisite.Code, out var issue) ? issue : null;
        HasProcessIssue = ProcessIssue.HasValue;
        includePrerequisiteStatus |= HasProcessIssue;
        if (includePrerequisiteStatus || gameChanged)
        {
            // Runtime-only snapshots skip the check. Never carry a previous game's result across a switch.
            PrerequisiteStatus = selected && includePrerequisiteStatus
                ? I18NLoader.Instance[PrerequisiteLabelKey(game.Prerequisite.Code)]
                : string.Empty;
            GameStatusBrush = !selected || !includePrerequisiteStatus
                ? Brushes.Gray
                : game.Prerequisite.IsHealthy && game.Prerequisite.Code == nameof(PrerequisitesCheckResultCode.OK)
                    ? Brushes.ForestGreen : Brushes.IndianRed;
        }

        TransportStatusLabel = "UDP";
        if (snapshot.Udp == null && snapshot.LocalBridge is not null)
        {
            TransportStatusLabel = I18NLoader.Instance["diagnostics.transportBridge"];
            UdpStatus = GetLocalBridgeLabel(snapshot.LocalBridge.Name);
            UdpActivity = GetLocalBridgeActivity(snapshot.LocalBridge);
            UdpTooltip = snapshot.LocalBridge.Detail;
            UdpStatusBrush = snapshot.Game.IsRunning && snapshot.LocalBridge.IsEnabled && snapshot.LocalBridge.IsInjected
                ? Brushes.ForestGreen : Brushes.Gray;
        }
        else if (snapshot.Udp == null)
        {
            UdpStatus = I18NLoader.Instance["diagnostics.notApplicable"];
            UdpActivity = string.Empty;
            UdpTooltip = UdpStatus;
            UdpStatusBrush = Brushes.Gray;
        }
        else
        {
            var listeners = new List<UdpListenerDiagnosticsInfo>
            {
                new(
                    snapshot.Udp.Name,
                    snapshot.Udp.IsListening,
                    snapshot.Udp.IsOptional,
                    snapshot.Udp.Endpoint,
                    snapshot.Udp.SecondsWithoutMessage,
                    snapshot.Udp.PacketCount,
                    snapshot.Udp.LastPacketUtc,
                    snapshot.Udp.LastPacketSize,
                    snapshot.Udp.LastErrorUtc,
                    snapshot.Udp.LastError)
            };
            listeners.AddRange(snapshot.Udp.AdditionalListeners);

            var hasMultipleListeners = listeners.Count > 1;
            var listenerDetails = new List<string>();
            var allListenersAreListening = true;
            var hasListenerError = false;

            foreach (var listener in listeners)
            {
                var endpoint = GetUdpEndpoint(listener, snapshot.Game.ExpectedEndpoint);
                var state = GetUdpListenerState(listener);
                var activity = $"{listener.PacketCount} | {FormatTime(listener.LastPacketUtc)} | {listener.LastPacketSize} B";
                if (!string.IsNullOrWhiteSpace(listener.LastError))
                {
                    activity += $" | {listener.LastError}";
                    hasListenerError = true;
                }

                listenerDetails.Add(string.Join(
                    " | ",
                    listener.Name,
                    state,
                    endpoint,
                    $"{listener.SecondsWithoutMessage}s",
                    activity));
                allListenersAreListening &= listener.IsListening;
            }

            UdpTooltip = string.Join(Environment.NewLine, listenerDetails);

            if (!snapshot.Game.IsInitialized)
            {
                if (hasMultipleListeners)
                {
                    UdpStatus = string.Join(
                        " | ",
                        listeners.Select(listener => $"{GetCompactUdpName(listener.Name)} {GetCompactEndpoint(GetUdpEndpoint(listener, snapshot.Game.ExpectedEndpoint))}"));
                    UdpActivity = I18NLoader.Instance["diagnostics.waitingForGame"];
                }
                else
                {
                    var endpoint = GetUdpEndpoint(listeners[0], snapshot.Game.ExpectedEndpoint);
                    UdpStatus = string.Join(
                        " | ",
                        I18NLoader.Instance["diagnostics.waitingForGame"],
                        endpoint);
                    UdpActivity = string.Empty;
                }
                UdpStatusBrush = Brushes.Gray;
            }
            else
            {
                if (hasMultipleListeners)
                {
                    UdpStatus = string.Join(
                        " | ",
                        listeners.Select(listener => $"{GetCompactUdpName(listener.Name)} {GetCompactEndpoint(GetUdpEndpoint(listener, snapshot.Game.ExpectedEndpoint))}"));
                    UdpActivity = string.Join(
                        " | ",
                        listeners.Select(listener => $"{GetCompactUdpName(listener.Name)} {GetUdpListenerState(listener)} {listener.SecondsWithoutMessage}s"));
                }
                else
                {
                    var listener = listeners[0];
                    var endpoint = GetUdpEndpoint(listener, snapshot.Game.ExpectedEndpoint);
                    UdpStatus = string.Join(
                        " | ",
                        GetUdpListenerState(listener),
                        endpoint,
                        $"{listener.SecondsWithoutMessage}s");
                    UdpActivity = $"{listener.PacketCount} | {FormatTime(listener.LastPacketUtc)} | {listener.LastPacketSize} B";
                    if (!string.IsNullOrWhiteSpace(listener.LastError))
                    {
                        UdpActivity += $" | {listener.LastError}";
                    }
                }
                UdpStatusBrush = hasListenerError
                    ? Brushes.IndianRed
                    : allListenersAreListening ? Brushes.ForestGreen : Brushes.Gray;
            }
        }

        if (snapshot.Udp is not null && snapshot.LocalBridge is { } localBridge)
        {
            TransportStatusLabel = $"UDP / {I18NLoader.Instance["diagnostics.transportBridge"]}";
            // The bridge and UDP are independent transports. Keep
            // packet details in the tooltip and expose bridge health on the card.
            UdpTooltip = string.Join(Environment.NewLine, UdpTooltip, UdpActivity,
                GetLocalBridgeLabel(localBridge.Name), localBridge.Detail);
            var activity = GetLocalBridgeActivity(localBridge);
            UdpActivity = string.IsNullOrEmpty(activity) ? GetLocalBridgeLabel(localBridge.Name)
                : $"{activity} | {GetLocalBridgeLabel(localBridge.Name)}";
            if (snapshot.Game.IsRunning && localBridge.IsEnabled && !localBridge.IsInjected && UdpStatusBrush != Brushes.IndianRed)
                UdpStatusBrush = Brushes.Gray;
        }

        if (snapshot.BridgeActionKey() is { } action)
        {
            UdpStatus = I18NLoader.Instance[action];
            if (UdpStatus != UdpTooltip) UdpTooltip = UdpStatus + Environment.NewLine + UdpTooltip;
            UdpStatusBrush = Brushes.IndianRed;
        }
        if (snapshot.FailedRequiredListener() is { } stopped)
        {
            UdpActivity = $"{stopped.Name} | {I18NLoader.Instance["diagnostics.stopped"]} | {stopped.Endpoint}";
            UdpTooltip = UdpActivity + Environment.NewLine + UdpTooltip;
            UdpStatusBrush = Brushes.IndianRed;
        }

        AudioStatus = string.Join(
            " | ",
            I18NLoader.Instance[!snapshot.Audio.IsActive ? "diagnostics.inactive"
                : snapshot.Audio.IsMuted ? "audioStatus.muted" : "diagnostics.active"],
            $"Device {snapshot.Audio.DeviceId}",
            $"{snapshot.Audio.DesiredLatencyMilliseconds} ms");
        AudioActivity = $"{snapshot.Audio.QueuedSoundCount} | {FormatTime(snapshot.Audio.LastSoundQueuedUtc)}";
        if (!string.IsNullOrWhiteSpace(snapshot.Audio.LastError))
        {
            AudioActivity += $" | {snapshot.Audio.LastError}";
        }
        AudioStatusBrush = !string.IsNullOrWhiteSpace(snapshot.Audio.LastError)
            ? Brushes.IndianRed
            : snapshot.Audio.IsActive && !snapshot.Audio.IsMuted ? Brushes.ForestGreen : Brushes.Gray;

        WebDashboardStatus = string.Join(
            " | ",
            I18NLoader.Instance[DashboardLabelKey(snapshot.WebDashboard.State)],
            snapshot.WebDashboard.Url,
            $"{snapshot.WebDashboard.Port}");
        WebDashboardActivity = $"{snapshot.WebDashboard.ConnectedClientCount} | {snapshot.WebDashboard.TargetFrameRate} FPS | {snapshot.WebDashboard.RenderedFrameCount} | {FormatTime(snapshot.WebDashboard.LastRenderedFrameUtc)}";
        if (!string.IsNullOrWhiteSpace(snapshot.WebDashboard.ErrorMessage))
        {
            WebDashboardActivity += $" | {snapshot.WebDashboard.ErrorMessage}";
        }
        WebDashboardStatusBrush = snapshot.WebDashboard.State switch
        {
            "Running" => Brushes.ForestGreen,
            "PortUnavailable" or "Error" => Brushes.IndianRed,
            _ => Brushes.Gray
        };
    }

    private static string FormatTime(DateTimeOffset? timestamp)
    {
        return timestamp?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            ?? I18NLoader.Instance["diagnostics.none"];
    }

    private static string GetGameTransportLabel(string transport)
    {
        return string.Equals(transport, "Shared memory or game-specific", StringComparison.Ordinal)
            ? I18NLoader.Instance["diagnostics.transportSharedMemory"]
            : transport;
    }

    internal static string PrerequisiteLabelKey(string code) => GameSetupPrompt.PrerequisiteLabelKey(code);

    internal static string DashboardLabelKey(string state) => state switch
    {
        "Running" => "dashboardStatus.running",
        "Stopped" => "dashboardStatus.stopped",
        "PortUnavailable" => "dashboardStatus.portUnavailable",
        "Error" => "dashboardStatus.error",
        _ => "diagnostics.gameStateUnknown"
    };

    private static string GetGameStateLabel(string state)
    {
        return state switch
        {
            nameof(GameState.Unknown) => I18NLoader.Instance["diagnostics.gameStateUnknown"],
            nameof(GameState.RaceBegin) => I18NLoader.Instance["diagnostics.gameStateRaceBegin"],
            nameof(GameState.CountingDown) => I18NLoader.Instance["diagnostics.gameStateCountingDown"],
            nameof(GameState.Racing) => I18NLoader.Instance["diagnostics.gameStateRacing"],
            nameof(GameState.Paused) => I18NLoader.Instance["diagnostics.gameStatePaused"],
            nameof(GameState.RaceEnd) => I18NLoader.Instance["diagnostics.gameStateRaceEnd"],
            nameof(GameState.AdHocRaceBegin) => I18NLoader.Instance["diagnostics.gameStateAdHocRaceBegin"],
            _ => I18NLoader.Instance["diagnostics.gameStateUnknown"]
        };
    }

    private static string GetLocalBridgeLabel(string name) => name switch
    {
        "WRC7 live bridge" => I18NLoader.Instance["game.wrc7.title"],
        "WRC9 live bridge" => I18NLoader.Instance["game.wrc9.title"],
        "WRCG live bridge" => I18NLoader.Instance["game.wrcg.title"],
        "ACR live bridge" => I18NLoader.Instance["game.acr.diagnostics.liveBridge"],
        _ => name
    };

    private static string GetLocalBridgeActivity(LocalBridgeDiagnosticsInfo bridge)
    {
        if (bridge.UnavailableReasonKey != null) return string.Empty;
        if (!bridge.IsEnabled) return I18NLoader.Instance["game.acr.diagnostics.bridgeDisabled"];
        if (bridge.IsInjected && bridge.Name is "WRC7 live bridge" or "WRC9 live bridge" or "WRCG live bridge")
            return bridge.Detail;
        return I18NLoader.Instance[bridge.IsInjected ? "game.acr.diagnostics.bridgeInjected"
            : "game.acr.diagnostics.bridgeNotInjected"];
    }

    private static string GetUdpEndpoint(UdpListenerDiagnosticsInfo listener, string primaryFallbackEndpoint)
    {
        return string.IsNullOrWhiteSpace(listener.Endpoint)
            ? primaryFallbackEndpoint
            : listener.Endpoint;
    }

    private static string GetUdpListenerState(UdpListenerDiagnosticsInfo listener)
    {
        return listener.IsListening
            ? I18NLoader.Instance["diagnostics.listening"]
            : listener.IsOptional
                ? $"{I18NLoader.Instance["diagnostics.optional"]} | {I18NLoader.Instance["diagnostics.stopped"]}"
                : I18NLoader.Instance["diagnostics.stopped"];
    }

    private static string GetCompactUdpName(string name)
    {
        return string.Equals(name, "Rally bridge", StringComparison.Ordinal)
            ? "Bridge"
            : name;
    }

    private static string GetCompactEndpoint(string endpoint)
    {
        var separatorIndex = endpoint.LastIndexOf(':');
        return separatorIndex >= 0 && separatorIndex < endpoint.Length - 1
            ? endpoint[(separatorIndex + 1)..]
            : endpoint;
    }
}
