using System;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

public sealed class Dr1GameDataReader : DirtMemoryGameDataReader
{
    private Func<Dr1Frame?>? read;
    private Dr1Frame? current;

    public Dr1GameDataReader() { }
    internal Dr1GameDataReader(Func<Dr1Frame?> read) => this.read = read;

    private protected override IDisposable? OpenSource(int interval)
    {
        if (OperatingSystem.IsWindows())
        {
            var memory = new Dr1MemoryReader();
            read = memory.Read;
            return memory;
        }
        if (OperatingSystem.IsLinux())
        {
            var relay = new Dr2ProtonMemoryReader(interval, ProtonGameCatalog.DirtRally);
            read = relay.ReadDr1;
            return relay;
        }
        return null;
    }

    protected override Dr2RaceStateSnapshot? ReadRaceState()
    {
        current = read?.Invoke();
        if (current is null) return null;
        var race = current.Race;
        var data = race.Timing;
        return new(race.RecordAddress, race.State)
        {
            Paused = race.Paused, StageSeconds = data.LapTime, FinishSeconds = data.LastLapTime,
            Timing = new((int)data.CurrentLap, (int)data.TotalLaps, (int)data.CarPos, (int)data.Sector,
                data.Sector1Time, data.Sector2Time, data.CompletionRate) { SessionSeconds = data.Time },
            Progress = current.HasMotion ? new Dr2StageProgress(data.LapDistance, data.Speed, data.PosX, data.PosY, data.PosZ)
                { Motion = data, PhysicsAddress = race.VehicleAddress } : null
        };
    }

    protected override Dr2StartLightsSnapshot? ReadStartLights()
    {
        if (current is null) return null;
        var race = current.Race;
        if (race.StartPhase is int phase) return new(race.RecordAddress, phase);
        return race.State == Dr2RaceState.Racing && race.Timing.TrackLength > 0
            ? new(race.RecordAddress, race.Timing.LapTime > 0 ? 6 : 0) : null;
    }

    private protected override DirtStageMetadata? ReadMetadata(ulong record) =>
        current is { } frame && frame.Race.RecordAddress == record
            ? new(frame.Race.Timing.TrackLength, frame.Identity.TrackName, frame.Identity.CarName, frame.Identity.CarClass,
                frame.Race.StageAddress) : null;

    private protected override GameData ConvertMotion(DirtRawData raw, Dr2VehicleTelemetry? vehicle)
    {
        var data = DirtTelemetry.Convert(raw, 1, DRHelper.Instance.GetCarShiftPercentage(
            DRHelper.Instance.CarMap_DR1, raw.IdleRPM, raw.MaxRPM, raw.MaxGears));
        if (current?.HandBrake is float handBrake)
        {
            data.HandBrake = handBrake;
            data.HandBrakeValid = true;
        }
        return data;
    }
}
