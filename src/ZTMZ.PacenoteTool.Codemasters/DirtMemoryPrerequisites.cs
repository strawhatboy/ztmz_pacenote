using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class DirtMemoryPrerequisites : ProcessGamePrerequisites
{
    protected override (int Pid, bool Unsupported)? ReaderFailure(IGame game) =>
        (game.GameDataReader as DirtMemoryGameDataReader)?.ProcessFailure is { } failure
            ? (failure.Pid, failure.Unsupported) : null;
}

internal sealed record DirtProcessFailure(int Pid, bool Unsupported);

internal interface IDirtProcessStatus
{
    DirtProcessFailure? ProcessFailure { get; }
}
