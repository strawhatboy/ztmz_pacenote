using System;
using System.IO;
using System.Runtime.Versioning;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed record Dr1Frame(Dr1RaceSnapshot Race, Dr1Identity Identity, bool HasMotion)
{
    public float? HandBrake { get; init; }
}

[SupportedOSPlatform("windows")]
internal sealed class Dr1MemoryReader : IDisposable, IDirtProcessStatus
{
    public DirtProcessFailure? ProcessFailure => connection.ProcessFailure;
    internal const string SupportedHash = "0B0650F67045E360053FBE61F2F9619C48D7D81F19BB7358AE46438BB7624ED8";
    private readonly DirtProcessConnection connection = new("drt", SupportedHash);
    private readonly Dr1MotionMemory motion = new();
    private ulong previousRecord;
    private float previousTime;
    private ulong identityVehicle;
    private Dr1Identity cachedIdentity;
    public bool Verified => connection.Verified;
    public string? Error => connection.Error;

    public Dr1Frame? Read()
    {
        var session = connection.Current();
        try
        {
            if (session is not null && Dr1RaceMemory.Read(session.Read, session.ImageBase) is { } race)
            {
                var newAttempt = race.RecordAddress != previousRecord || race.Timing.LapTime < previousTime;
                if (newAttempt || race.Paused == true) motion.Reset();
                if (newAttempt || identityVehicle != race.VehicleAddress || race.State != Dr2RaceState.Racing)
                    cachedIdentity = default;
                identityVehicle = race.VehicleAddress;
                previousRecord = race.RecordAddress;
                previousTime = race.Timing.LapTime;
                var data = race.Timing;
                var moving = race.State == Dr2RaceState.Racing && race.VehicleAddress != 0 &&
                    motion.TryRead(session.Read, race.VehicleAddress, ref data);
                if (race.State == Dr2RaceState.Racing && (cachedIdentity.TrackName is null || cachedIdentity.CarName is null))
                {
                    try { cachedIdentity = Dr1IdentityMemory.Read(session.Read, session.ImageBase, race.VehicleAddress); }
                    catch (IOException) { /* Metadata can appear later than the physics frame. */ }
                }
                return new(race with { Timing = data }, cachedIdentity, moving) { HandBrake = moving ? motion.HandBrake : null };
            }
        }
        catch (IOException) { /* A stage can unload between two reads. */ }
        motion.Reset();
        previousRecord = identityVehicle = 0;
        cachedIdentity = default;
        return null;
    }

    public void Dispose() => connection.Dispose();
}
