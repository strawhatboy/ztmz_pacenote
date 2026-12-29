using System;
using System.Collections.Generic;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

public class Dr2GameDataReader : DirtMemoryGameDataReader, IGamePreStartAudioSource
{
    private IDr2SupplementalReader? memory;
    private volatile bool _preStartAudioReady;
    public bool IsPreStartAudioReady => _preStartAudioReady;

    private protected override void ObserveStartPosition(Dr2RaceStateSnapshot? waiting)
    {
        // Phase 0 includes staging about 20 m back. Captured DR2 starts settle
        // 1.4–2.5 m behind the line. Allow a car length, including lap-zero wrap.
        const float gridLength = 5f;
        var length = CurrentGameData.TrackLength;
        _preStartAudioReady = waiting is { Paused: false, StageSeconds: 0, Progress: { } car } &&
            MathF.Abs(car.SpeedKmh) < 1 &&
            (car.Distance is >= -gridLength and <= 0 ||
             (waiting.Value.Timing.Lap == 0 && length > gridLength &&
              car.Distance >= length - gridLength && car.Distance <= length));
    }

    private protected override IDisposable? OpenSource(int interval) =>
        memory = OperatingSystem.IsWindows() ? new Dr2VehicleMemoryReader() :
            OperatingSystem.IsLinux() ? new Dr2ProtonMemoryReader(interval) : null;

    protected override Dr2StartLightsSnapshot? ReadStartLights() => memory?.ReadStartLights();
    protected override Dr2RaceStateSnapshot? ReadRaceState() => memory?.ReadRaceState();
    protected virtual Dr2StageIdentity? ReadStageIdentity(ulong record) => memory?.ReadStageIdentity(record);

    private protected override DirtStageMetadata? ReadMetadata(ulong record)
    {
        if (ReadStageIdentity(record) is not { } identity) return null;
        // A well-formed route token can still be provisional while the scene loads.
        // Keep it pending until we can identify the script, just like a missing token.
        var track = identity.RouteId is { } id && DRHelper.Instance.RouteNames_DR2.TryGetValue(id, out var name)
            ? name.Replace(',', '_') : null;
        var car = identity.CarCode is { } code ? DRHelper.Instance.CarCodes_DR2.GetValueOrDefault(code) : null;
        return new(identity.TrackLength, track, car?[0], car?[1], identity.StageAddress);
    }

    private protected override GameData ConvertMotion(DirtRawData raw, Dr2VehicleTelemetry? vehicle) =>
        DirtTelemetry.Convert(raw, Dr2VehicleMemory.AngularVelocityToRPM / 10f, 0.9f, vehicle);
}
