#nullable enable
namespace ZTMZ.PacenoteTool.Base.Game;

/// <summary>Tracks attempts within one loaded stage, including attachment after GO.</summary>
public sealed class GameStageVisit
{
    private ulong stageAddress;
    private string? track;
    private bool started;
    public bool IsRestart { get; private set; }

    public bool IsDifferentStage(ulong address, string? trackName) =>
            (address != 0 && stageAddress != 0 && address != stageAddress) ||
            (!string.IsNullOrEmpty(trackName) && track != null && track != trackName);

    public bool Observe(ulong address, string? trackName, bool attemptInProgress = false)
    {
        bool changed = IsDifferentStage(address, trackName);
        if (changed)
        {
            Reset();
            started = attemptInProgress;
        }
        if (address != 0) stageAddress = address;
        if (!string.IsNullOrEmpty(trackName)) track = trackName;
        return changed;
    }

    public void MarkStart(GameStateChangeEvent change)
    {
        if (change.NewGameState is not (GameState.RaceBegin or GameState.AdHocRaceBegin)) return;
        IsRestart = started;
        if (IsRestart) change.Parameters[GameStateRaceBeginProperty.IS_RESTART] = true;
        started = true;
    }

    public void Reset()
    {
        stageAddress = 0;
        track = null;
        started = false;
        IsRestart = false;
    }
}
