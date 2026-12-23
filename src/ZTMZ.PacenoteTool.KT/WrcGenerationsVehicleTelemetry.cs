using System.Buffers.Binary;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal static class WrcGenerationsVehicleTelemetry
{
    internal static GameData? Decode(ReadOnlySpan<byte> vehicle, ReadOnlySpan<byte> drive,
        ReadOnlySpan<byte> configuration, ReadOnlySpan<byte> wheelStates, ReadOnlySpan<byte> dynamics,
        ReadOnlySpan<byte> position, float distance, float lengthKilometres)
    {
        static float Single(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);
        static int Int32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
        var length = lengthKilometres * 1000f;
        var gear = Int32(drive, 0x1b8) - 1;
        var maxGears = Int32(drive, 0xb24) - 1;
        if (!float.IsFinite(distance) || !float.IsFinite(length) || length <= 0) return null;

        // The overlay builds one element per gear. Keep its safety limit local
        // to the display data so an invalid gearbox cannot silence pacenotes.
        const int displayGearLimit = 20;
        if (maxGears is < 1 or > displayGearLimit) maxGears = 0;
        if (gear < -1 || gear > maxGears || maxGears == 0) gear = 0;

        // Wheel arrays are FL, FR, RL, RR. The UDP writer emits RL, RR, FL, FR.
        Span<float> travel = stackalloc float[4];
        Span<float> travelSpeed = stackalloc float[4];
        Span<float> wheelSpeed = stackalloc float[4];
        for (var corner = 0; corner < 4; ++corner)
        {
            var state = corner * 0xb0;
            travel[corner] = 2f * Single(configuration, corner * 0x70 + 0x2c) - Single(wheelStates, state + 0x5c);
            travelSpeed[corner] = Single(wheelStates, state + 0x60);
            wheelSpeed[corner] = Single(wheelStates, state + 0xa0);
        }

        // 0x1197c80 computes vehicle speed from wheel radii and angular velocities.
        // The producer exposes the separate wheel-state values directly at slots 25–28.
        Span<float> surfaceSpeeds = stackalloc float[4];
        for (var corner = 0; corner < 4; ++corner)
            surfaceSpeeds[corner] = MathF.Abs(Single(configuration, 0x1c0 + corner * 0x40) * Single(dynamics, 0x20 + corner * 4));
        var speed = Int32(vehicle, 0x1740) == 1
            ? MathF.Max(surfaceSpeeds[1], surfaceSpeeds[3])
            : MathF.Max(MathF.Min(surfaceSpeeds[0], surfaceSpeeds[1]), MathF.Min(surfaceSpeeds[2], surfaceSpeeds[3]));

        var throttle = Single(drive, 0x170);
        var brake = Single(drive, 0x174);
        var handbrake = Single(drive, 0x178);
        var steering = Single(drive, 0x180);
        var clutch = Single(drive, 0x184);
        var rpm = Single(drive, 0x1c4) * 60f / (2f * MathF.PI);
        var maxRpm = Single(vehicle, 0x1398) * 10f;
        var idleRpm = Single(vehicle, 0x13b8) * 10f;
        var lateral = Single(drive, 0x3b8);
        var longitudinal = Single(drive, 0x3bc);
        var (x, y, z) = position.Length >= 0x30
            ? (Single(position, 0xc), Single(position, 0x1c), Single(position, 0x2c))
            : (0f, 0f, 0f);
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) x = y = z = 0f;
        foreach (var value in (ReadOnlySpan<float>)
            [speed, throttle, brake, handbrake, steering, clutch, rpm, maxRpm, idleRpm, lateral, longitudinal])
            if (!float.IsFinite(value)) return null;
        for (var corner = 0; corner < 4; ++corner)
            if (!float.IsFinite(travel[corner]) || !float.IsFinite(travelSpeed[corner]) || !float.IsFinite(wheelSpeed[corner])) return null;

        return new GameData
        {
            TimeStamp = DateTime.Now,
            LapDistance = distance, TrackLength = length, CompletionRate = Math.Clamp(distance / length, 0, 1),
            PosX = x, PosY = y, PosZ = z, Speed = speed * 3.6f,
            Throttle = Math.Clamp(throttle, 0, 1), Brake = Math.Clamp(brake, 0, 1),
            HandBrake = Math.Clamp(handbrake, 0, 1), HandBrakeValid = handbrake is >= 0 and <= 1,
            Steering = -Math.Clamp(steering, -1, 1), Clutch = Math.Clamp(clutch, 0, 1),
            Gear = gear, MaxGears = maxGears, RPM = rpm, MaxRPM = maxRpm, IdleRPM = idleRpm,
            G_lat = lateral, G_long = longitudinal,
            SuspensionFrontLeft = travel[0], SuspensionFrontRight = travel[1],
            SuspensionRearLeft = travel[2], SuspensionRearRight = travel[3],
            SuspensionSpeedFrontLeft = travelSpeed[0], SuspensionSpeedFrontRight = travelSpeed[1],
            SuspensionSpeedRearLeft = travelSpeed[2], SuspensionSpeedRearRight = travelSpeed[3],
            SpeedFrontLeft = wheelSpeed[0], SpeedFrontRight = wheelSpeed[1],
            SpeedRearLeft = wheelSpeed[2], SpeedRearRight = wheelSpeed[3]
        };
    }
}
