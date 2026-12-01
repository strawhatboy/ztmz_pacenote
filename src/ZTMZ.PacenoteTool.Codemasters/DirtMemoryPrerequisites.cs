using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class DirtMemoryPrerequisites : IGamePrerequisiteChecker
{
    public PrerequisitesCheckResult CheckPrerequisites(IGame game) =>
        new() { Code = PrerequisitesCheckResultCode.OK, RepairAvailable = false };

    public void ForceFix(IGame game) { }
}
