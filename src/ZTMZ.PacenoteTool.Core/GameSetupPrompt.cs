#nullable enable
using System;
using System.Linq;
using System.Net;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Core;

public sealed record GameSetupPrompt(string Title, string Message, string? ActionLabel = null, bool IsPortMismatch = false)
{
    public static string PrerequisiteLabelKey(string code) => code switch
    {
        nameof(PrerequisitesCheckResultCode.OK) => "runtime.ready",
        nameof(PrerequisitesCheckResultCode.SETUP_REQUIRED) => "diagnostics.setupRequired",
        nameof(PrerequisitesCheckResultCode.GAME_NOT_INSTALLED) => "diagnostics.gameSettingsMissing",
        nameof(PrerequisitesCheckResultCode.PORT_NOT_OPEN) => "dialog.portNotOpen.title",
        nameof(PrerequisitesCheckResultCode.PORT_NOT_MATCH) => "dialog.portMismatch.title",
        nameof(PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE) => "exception.portAlreadyInUse.title",
        nameof(PrerequisitesCheckResultCode.PORT_ACCESS_DENIED) => "diagnostics.portAccessDenied",
        nameof(PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED) => "exception.configFileCorrupted.title",
        nameof(PrerequisitesCheckResultCode.CONFIG_FILE_ABNORMAL) => "exception.configFileAbnormal.title",
        nameof(PrerequisitesCheckResultCode.GAME_ACCESS_DENIED) => "gameAccess.denied",
        nameof(PrerequisitesCheckResultCode.GAME_ELEVATED) => "gameAccess.elevated",
        nameof(PrerequisitesCheckResultCode.OPTIONAL_GAME_ACCESS_DENIED) => "gameAccess.optionalDenied",
        nameof(PrerequisitesCheckResultCode.OPTIONAL_GAME_ELEVATED) => "gameAccess.optionalElevated",
        nameof(PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED) => "gameAccess.unsupported",
        nameof(PrerequisitesCheckResultCode.UNKNOWN) => "exception.unknown.title",
        "NotSelected" => "diagnostics.notSelected",
        _ => "diagnostics.setupCheckFailed"
    };

    public PrerequisitesCheckResultCode? ProcessIssue { get; init; }

    public static bool IsProcessIssue(string code) => PrerequisiteLabelKey(code).StartsWith("gameAccess.", StringComparison.Ordinal);
    public static bool IsOptionalProcessIssue(string code) => code is
        nameof(PrerequisitesCheckResultCode.OPTIONAL_GAME_ACCESS_DENIED) or nameof(PrerequisitesCheckResultCode.OPTIONAL_GAME_ELEVATED);

    public static bool CanRestartElevated(PrerequisitesCheckResultCode? code) =>
        code is PrerequisitesCheckResultCode.GAME_ELEVATED or PrerequisitesCheckResultCode.OPTIONAL_GAME_ELEVATED;

    public bool IsFailure { get; init; }

    public static bool CanRepair(PrerequisitesCheckResult result) => result.RepairAvailable ?? result.Code is
        PrerequisitesCheckResultCode.PORT_NOT_OPEN or PrerequisitesCheckResultCode.PORT_NOT_MATCH or
        PrerequisitesCheckResultCode.CONFIG_FILE_ABNORMAL or PrerequisitesCheckResultCode.SETUP_REQUIRED;

    public static bool CanSelectSafeUdpPort(IGame game, PrerequisitesCheckResult result) =>
        result.RepairAvailable != false &&
        result.Code is PrerequisitesCheckResultCode.PORT_ACCESS_DENIED or PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE &&
        game.GameConfigurations.Values.OfType<UdpGameConfig>().FirstOrDefault() is { } udp &&
        IPAddress.TryParse(udp.IPAddress, out _) &&
        (result.Params?.FirstOrDefault() is not int blocked || blocked == udp.Port);

    public static string Instructions(IGame game, PrerequisitesCheckResult result, Func<string, string> text)
    {
        if (string.IsNullOrWhiteSpace(result.SetupInstructionsKey)) return "";
        var udp = game.GameConfigurations.Values.OfType<UdpGameConfig>().FirstOrDefault();
        return string.Format(text(result.SetupInstructionsKey), udp is null ? "" : $"{udp.IPAddress}:{udp.Port}");
    }

    internal static bool IsBridgeUpdate(PrerequisitesCheckResult result) =>
        result.Code == PrerequisitesCheckResultCode.SETUP_REQUIRED &&
        result.Params?.FirstOrDefault() is "outdated-rally-bridge";

    public static GameSetupPrompt Create(IGame game, PrerequisitesCheckResult result, Func<string, string> text)
    {
        if (IsProcessIssue(result.Code.ToString()))
        {
            var detail = text(PrerequisiteLabelKey(result.Code.ToString()));
            var help = result.Code == PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED
                ? text("gameAccess.update") : text("gameAccess.normal");
            return new(game.Name, detail + "\n\n" + help) { IsFailure = true, ProcessIssue = result.Code };
        }

        if (result.Code == PrerequisitesCheckResultCode.GAME_NOT_INSTALLED &&
            result.Params is ["game.rbr.installation.status.missing"])
            return new(game.Name, text("game.rbr.installation.status.missing")) { IsFailure = true };

        if (result.Code == PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED &&
            result.Params is [_, string file, string messageKey, int line])
        {
            return new(game.Name, string.Format(text(messageKey), file, line)) { IsFailure = true };
        }

        var udp = game.GameConfigurations.Values.OfType<UdpGameConfig>().FirstOrDefault();
        var endpoint = udp is null ? game.Name : $"{udp.IPAddress}:{udp.Port}";
        if (result.Code is PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE or PrerequisitesCheckResultCode.PORT_ACCESS_DENIED &&
            result.Params?.FirstOrDefault() is int blockedPort)
            endpoint = blockedPort.ToString();
        var key = result.Code switch
        {
            PrerequisitesCheckResultCode.OK => "ready",
            PrerequisitesCheckResultCode.PORT_NOT_OPEN => "udpRequired",
            PrerequisitesCheckResultCode.PORT_NOT_MATCH => "udpRequired",
            PrerequisitesCheckResultCode.SETUP_REQUIRED => "setupRequired",
            PrerequisitesCheckResultCode.CONFIG_FILE_ABNORMAL => "abnormal",
            PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED => "corrupted",
            PrerequisitesCheckResultCode.GAME_NOT_INSTALLED => "missingSettings",
            PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE => "portInUse",
            PrerequisitesCheckResultCode.PORT_ACCESS_DENIED => "portDenied",
            _ => "unknown"
        };
        var message = string.Format(text("dialog.gameSetup." + key), game.Name, endpoint);
        if (result.Code == PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED &&
            result.Params is [_, string path]) message += "\n" + path;
        var reason = result.Params?.FirstOrDefault()?.ToString();
        if (reason == "missing-user-folder") message = text("game.beamng.bridge.setupUserFolderRequired");
        else if (reason == "missing-rally-bridge") message = text("game.beamng.bridge.setupBridgeRequired");
        else if (IsBridgeUpdate(result)) message = text("game.beamng.bridge.setupBridgeUpdateRequired");
        if (!string.IsNullOrWhiteSpace(result.Msg)) message += "\n\n" + result.Msg;
        var title = string.Format(text("dialog.gameSetup.title"), game.Name);
        if (IsBridgeUpdate(result) && CanRepair(result))
        {
            var running = game.IsRunning;
            if (running) message += "\n\n" + text("game.beamng.bridge.updateOnExitHint");
            return new(title, message, text(running ? "game.beamng.bridge.updateOnExit" : "game.beamng.bridge.updateNow"));
        }
        if (!string.IsNullOrWhiteSpace(result.SetupInstructionsKey)) message += "\n\n" + Instructions(game, result, text);
        var safePort = CanSelectSafeUdpPort(game, result);
        var repair = CanRepair(result) || safePort;
        if (repair && game.IsRunning) message += "\n\n" + text("dialog.gameSetup.deferExplanation");
        return new(title, message,
            repair ? text(game.IsRunning ? "dialog.gameSetup.configureOnExit"
                : safePort ? "exception.portAccessDenied.btn_useSafePort" : "dialog.gameSetup.configure") : null,
            result.Code == PrerequisitesCheckResultCode.PORT_NOT_MATCH)
        {
            IsFailure = result.Code != PrerequisitesCheckResultCode.OK
        };
    }
}
