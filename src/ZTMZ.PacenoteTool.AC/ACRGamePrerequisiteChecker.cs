using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

/// <summary>
/// Prerequisite checker for Assetto Corsa Rally.
/// ACR uses shared memory for telemetry which is automatically available when the game runs,
/// so no special configuration or setup is required.
/// </summary>
public class ACRGamePrerequisiteChecker : ProcessGamePrerequisites
{
    protected override bool Optional => true;

    protected override PrerequisitesCheckResult CheckConfiguration(IGame game)
    {
        // ACR uses shared memory which is automatically created by the game when it runs.
        // No configuration files or port setup is required.
        // The SharedMemoryGameReader will handle connection attempts automatically.
        return new PrerequisitesCheckResult
        {
            Code = PrerequisitesCheckResultCode.OK,
            IsOK = true,
            Msg = I18NLoader.Instance[OperatingSystem.IsWindows()
                ? "game.acr.prerequisite.sharedMemoryReady"
                : "game.acr.prerequisite.protonBridgeReady"]
        };
    }

    public override void ForceFix(IGame game)
    {
        // Nothing to fix for ACR since it uses shared memory.
        // If shared memory is not available, it means the game is not running.
    }
}
