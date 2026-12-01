using System;
using System.IO;
using System.Runtime.Versioning;
using NLog;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

[SupportedOSPlatform("windows")]
internal sealed class Dr2VehicleMemoryReader : IDr2SupplementalReader
{
    private readonly object gate = new();
    private readonly Logger logger = LogManager.GetCurrentClassLogger();
    private readonly DirtProcessConnection connection = new("dirtrally2", Dr2VehicleMemory.SupportedHash);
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
            try
            {
                var race = Dr2RaceStateMemory.Read(session.Read, session.ImageBase);
                if (race?.Progress is not { } progress) return race;
                var vehicle = Read();
                return race.Value with { Vehicle = vehicle?.PhysicsAddress == progress.PhysicsAddress ? vehicle : null };
            }
            catch (IOException) { return null; }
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
