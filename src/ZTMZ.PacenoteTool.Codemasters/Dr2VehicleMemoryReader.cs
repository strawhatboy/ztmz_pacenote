using System;
using System.IO;
using System.Runtime.Versioning;
using NLog;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

// Only record changes. Scene transitions can alternate between incomplete
// snapshots many times a second, so limit the frequency of these log entries.
internal sealed class Dr2ReadDiagnostics
{
    private (Dr2RaceState? State, bool Progress, string? WaitingFor)? last;
    private long nextLog;

    internal bool Observe(Dr2RaceState? state, bool progress, string? waitingFor, long now)
    {
        var current = (state, progress, waitingFor);
        if (last == current || now < nextLog) return false;
        last = current;
        nextLog = now + 5000;
        return true;
    }
}

[SupportedOSPlatform("windows")]
internal sealed class Dr2VehicleMemoryReader : IDr2SupplementalReader, IDirtProcessStatus
{
    public DirtProcessFailure? ProcessFailure => connection.ProcessFailure;
    private readonly object gate = new();
    private readonly Logger logger = LogManager.GetCurrentClassLogger();
    private readonly DirtProcessConnection connection = new("dirtrally2", Dr2VehicleMemory.SupportedHash);
    private readonly Dr2ReadDiagnostics diagnostics = new();
    private bool disposed;
    private bool available;
    public bool Verified { get { lock (gate) return connection.Verified; } }
    public string? Error => connection.Error;
    private ulong damagePhysics;
    private long nextDamageRead;
    private CarDamageSnapshot? damage;

    public Dr2StartLightsSnapshot? ReadStartLights()
    {
        lock (gate)
        {
            if (disposed) return null;
            var session = connection.Current();
            if (session is null) return null;
            try { return Dr2StartLightsMemory.Read(session.Read, session.ImageBase); }
            catch (IOException) { return null; }
        }
    }

    public Dr2RaceStateSnapshot? ReadRaceState()
    {
        lock (gate)
        {
            if (disposed) return null;
            var session = connection.Current();
            if (session is null) return null;
            string? waitingFor = null;
            Dr2RaceStateSnapshot? race = null;
            try
            {
                race = Dr2RaceStateMemory.Read(session.Read, session.ImageBase, out waitingFor);
                if (race?.Progress is not { } progress) return race;
                var vehicle = Read();
                return race.Value with { Vehicle = vehicle?.PhysicsAddress == progress.PhysicsAddress ? vehicle : null };
            }
            catch (IOException) { return null; }
            finally
            {
                if (diagnostics.Observe(race?.State, race?.Progress != null, waitingFor, Environment.TickCount64))
                {
                    if (race.HasValue)
                        logger.Info("DR2 race state: {0}, stage progress available={1}.", race.Value.State, race.Value.Progress.HasValue);
                    else
                        logger.Info("DR2 telemetry connected, waiting for {0}.", waitingFor ?? "race data");
                }
            }
        }
    }

    public Dr2StageIdentity? ReadStageIdentity(ulong raceRecord)
    {
        lock (gate)
        {
            if (disposed || connection.Current() is not { } session) return null;
            var identity = Dr2StageIdentityMemory.Read(session.Read, session.ImageBase);
            return Dr2RaceStateMemory.Read(session.Read, session.ImageBase)?.RecordAddress == raceRecord ? identity : null;
        }
    }

    public Dr2VehicleTelemetry? Read()
    {
        lock (gate)
        {
            if (disposed) return null;
            var session = connection.Current();
            Dr2VehicleTelemetry? snapshot = null;
            if (session is not null)
            {
                try { snapshot = Dr2VehicleMemory.Read(session.Read, session.ImageBase); }
                catch (IOException) { /* Stage loading and vehicle replacement invalidate pointers. */ }
                if (snapshot is { } vehicle)
                {
                    var now = Environment.TickCount64;
                    if (vehicle.PhysicsAddress != damagePhysics || now >= nextDamageRead)
                    {
                        damagePhysics = vehicle.PhysicsAddress;
                        nextDamageRead = now + 200;
                        damage = null;
                        try { damage = Dr2CarDamage.Read(session.Read, damagePhysics); }
                        catch (IOException) { /* Optional damage must not disable handbrake/RPM. */ }
                    }
                    snapshot = vehicle with { Damage = damage };
                }
                else { damagePhysics = 0; damage = null; }
            }
            if (available != snapshot.HasValue)
            {
                available = snapshot.HasValue;
                logger.Info("DR2 supplemental vehicle telemetry {0}.", available ? "available" : "unavailable");
            }
            return snapshot;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            connection.Dispose();
        }
    }
}
