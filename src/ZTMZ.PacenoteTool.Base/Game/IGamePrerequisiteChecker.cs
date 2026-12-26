
using System.Collections.Generic;

namespace ZTMZ.PacenoteTool.Base.Game;

public interface IGamePrerequisiteChecker
{
    PrerequisitesCheckResult CheckPrerequisites(IGame game);
    void ForceFix(IGame game);
}

public enum PrerequisitesCheckResultCode
{
    OK = 100,
    SETUP_REQUIRED = 200,
    GAME_NOT_INSTALLED = 300,
    PORT_NOT_OPEN = 400,
    PORT_NOT_MATCH = 401,
    PORT_ALREADY_IN_USE = 402,
    PORT_ACCESS_DENIED = 403,
    CONFIG_FILE_CORRUPTED = 500,
    CONFIG_FILE_ABNORMAL = 501, // e.g. duplicate entries
    GAME_ACCESS_DENIED = 600,
    GAME_ELEVATED = 601,
    OPTIONAL_GAME_ACCESS_DENIED = 602,
    OPTIONAL_GAME_ELEVATED = 603,
    GAME_VERSION_UNSUPPORTED = 604,
    UNKNOWN = 800,
}
public class PrerequisitesCheckResult
{
    public PrerequisitesCheckResultCode Code { set; get; }
    // Some game providers only populate Code. Never report a setup error as healthy.
    private bool isOk = true;
    public bool IsOK
    {
        get => isOk && Code == PrerequisitesCheckResultCode.OK;
        set => isOk = value;
    }
    public bool? RepairAvailable { get; set; }
    public string SetupInstructionsKey { get; set; }
    public string Msg { set; get; } = "";
    public List<object> Params { set; get; }
}
