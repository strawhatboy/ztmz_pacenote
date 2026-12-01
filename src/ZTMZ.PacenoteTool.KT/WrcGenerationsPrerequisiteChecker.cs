using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsPrerequisiteChecker : IGamePrerequisiteChecker
{
    public PrerequisitesCheckResult CheckPrerequisites(IGame game) =>
        new() { Code = PrerequisitesCheckResultCode.OK, RepairAvailable = false };

    public void ForceFix(IGame game) { }
}
