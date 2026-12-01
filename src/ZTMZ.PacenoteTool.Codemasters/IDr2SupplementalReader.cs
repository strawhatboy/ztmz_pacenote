using System;
namespace ZTMZ.PacenoteTool.Codemasters;

internal interface IDr2SupplementalReader : IDisposable
{
    Dr2StartLightsSnapshot? ReadStartLights();
    Dr2RaceStateSnapshot? ReadRaceState();
    Dr2StageIdentity? ReadStageIdentity(ulong raceRecord);
}
