using System;
namespace ZTMZ.PacenoteTool.Codemasters;

internal interface IDr2SupplementalReader : IDisposable
{
    Dr2StartLightsSnapshot? ReadStartLights();
    Dr2RaceStateSnapshot? ReadRaceState();
    Dr2VehicleTelemetry? Read(float idle, float maximum);
}
