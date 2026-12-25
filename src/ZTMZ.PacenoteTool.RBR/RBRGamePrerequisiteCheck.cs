//
// UDP Configuretion File: [rbrRoot]\RichardBurnsRally.ini  
//
// [NGP]
// udpTelemetry=1
// udpTelemetryEndpoints=127.0.0.1
// udpTelemetryPort=6776
//
// 
// 1. resolve the selected game, running game or launcher, then a validated registry folder
// 2. check if the udpTelemetry is 1 (port opened)
// 3. check if the Port matches that in game configuration
//

using System;
using System.IO;
using System.Linq;
using IniParser;
using IniParser.Model;
using IniParser.Exceptions;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.RBR;

public class RBRGamePrerequisiteChecker : ProcessGamePrerequisites
{
    private NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();

    public string RBRRootDir { set; get; } = "";
    protected override bool QueryRequired => false;

    protected override PrerequisitesCheckResult CheckConfiguration(IGame game)
    {
        _logger.Info("Checking RBR Prerequisites");

        if (!RBRGameInstallPathResolver.TryResolveRoot(game, out var rootDirectory, out var source))
        {
            RBRRootDir = string.Empty;
            _logger.Info("No unambiguous RBR installation could be located.");
            return new PrerequisitesCheckResult
            {
                Code = PrerequisitesCheckResultCode.GAME_NOT_INSTALLED,
                IsOK = false, Params = ["game.rbr.installation.status.missing"]
            };
        }

        RBRRootDir = rootDirectory;
        _logger.Info("Resolved RBR installation at {0} from {1}.", RBRRootDir, source);

        var iniFilePath = Path.Combine(RBRRootDir, "RichardBurnsRally.ini");
        var failure = ReadConfiguration(game, iniFilePath, out var data);
        if (failure != null) return failure;

        var trackFilePath = Path.Combine(RBRRootDir, "Maps", "Tracks.ini");
        failure = ReadConfiguration(game, trackFilePath, out _);
        if (failure != null) return failure;

        var ngp = data["NGP"];
        var udpConfig = game.GameConfigurations[UdpGameConfig.Name] as UdpGameConfig;
        if (udpConfig == null) 
        {
            _logger.Error("UDP Configuration not found in game configurations.");
            return new PrerequisitesCheckResult { Code = PrerequisitesCheckResultCode.UNKNOWN };
        }

        var target = $"{udpConfig.IPAddress}:{udpConfig.Port}";
        var endpoints = ngp.ContainsKey("udpTelemetryEndpoints")
            ? ngp["udpTelemetryEndpoints"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : null;
        var matches = endpoints?.Count(address => address.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (!ngp.ContainsKey("udpTelemetry") || ngp["udpTelemetry"] != "1" || matches == 0)
            return new() { Code = PrerequisitesCheckResultCode.PORT_NOT_OPEN, IsOK = false, Params = [game.Name, iniFilePath] };
        if (matches > 1)
            return new() { Code = PrerequisitesCheckResultCode.CONFIG_FILE_ABNORMAL, IsOK = false, Params = [game.Name, iniFilePath] };

        return new PrerequisitesCheckResult { Code = PrerequisitesCheckResultCode.OK };
    }

    private PrerequisitesCheckResult? ReadConfiguration(IGame game, string path, out IniData data)
    {
        PrerequisitesCheckResult Failure(string reason, int line = 0)
        {
            _logger.Warn("RBR configuration check failed for {0} ({1}, line {2}).", path, reason, line);
            // Startup passes only Code and Params to the setup dialog.
            return new()
            {
                Code = PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED,
                IsOK = false,
                RepairAvailable = false,
                Params = [game.Name, path, "game.rbr.installation." + reason, line]
            };
        }

        data = null!;
        try
        {
            data = new FileIniDataParser().ReadFile(path);
            return data.Sections.Count == 0 ? Failure("noSections") : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ParsingException)
        {
            // IniParser can wrap file system errors in a ParsingException.
            // For syntax errors the outer exception carries the actual line number.
            return error.GetBaseException() switch
            {
                FileNotFoundException or DirectoryNotFoundException => Failure("fileMissing"),
                UnauthorizedAccessException => Failure("accessDenied"),
                IOException io when (io.HResult & 0xffff) is 32 or 33 => Failure("fileBusy"),
                ParsingException when error is ParsingException { LineNumber: > 0 } syntax =>
                    Failure("invalidLine", syntax.LineNumber),
                _ => Failure("readFailed")
            };
        }
    }

    public override void ForceFix(IGame game)
    {
        if (!RBRGameInstallPathResolver.TryResolveRoot(game, out var rootDirectory, out _))
        {
            _logger.Error("Cannot configure RBR telemetry because the RBR installation was not found.");
            return;
        }

        RBRRootDir = rootDirectory;
        var parser = new FileIniDataParser();
        var iniFilePath = Path.Join(RBRRootDir, "RichardBurnsRally.ini");
        IniData data = parser.ReadFile(iniFilePath);
        var ngp = data["NGP"];
        var udpConfig = game.GameConfigurations[UdpGameConfig.Name] as UdpGameConfig;
        if (udpConfig == null) 
        {
            _logger.Error("UDP Configuration not found in game configurations.");
            return;
        }
        ngp["udpTelemetry"] = "1";
        // append udp configuration
        var udpAddress = $"{udpConfig.IPAddress}:{udpConfig.Port}";
        if (ngp.ContainsKey("udpTelemetryEndpoints")) 
        {
            var originalAddress = ngp["udpTelemetryEndpoints"];
            var originalAddresses = originalAddress.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            // Other devices can legitimately receive telemetry on the same port.
            originalAddresses.RemoveAll(a => a.Equals(udpAddress, StringComparison.OrdinalIgnoreCase));
            // then append
            originalAddresses.Add(udpAddress);
            ngp["udpTelemetryEndpoints"] = string.Join(',', originalAddresses);
        } else {
            ngp.AddKey("udpTelemetryEndpoints", udpAddress);
        }
        // Shit! why this breaks the game? because it's using UTF8 as defaut, but not system default...
        // so create bak incase...
        var bakFilePath = Path.Join(RBRRootDir, "RichardBurnsRally.ini.bak");
        if (!File.Exists(bakFilePath))
        {
            File.Copy(iniFilePath, bakFilePath);
        }
        parser.WriteFile(Path.Join(RBRRootDir, "RichardBurnsRally.ini"), data, System.Text.Encoding.Default);
    }


}
