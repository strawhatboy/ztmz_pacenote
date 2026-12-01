using System;

namespace ZTMZ.PacenoteTool.Codemasters;

public readonly record struct Dr2StageProgress(float Distance, float SpeedKmh, float X, float Y, float Z)
{
    public DirtRawData Motion { get; init; }
    public ulong PhysicsAddress { get; init; }
}

internal static class Dr2StageProgressMemory
{
    internal static Dr2StageProgress? Read(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        ulong Ptr(ulong address) => BitConverter.ToUInt64(read(address, 8));
        var vehicle = Dr2VehicleMemory.FindLocalVehicle(read, imageBase);
        var manager = Ptr(imageBase + 0x1588800);
        if (vehicle == 0 || manager == 0) return null;
        var physics = Ptr(vehicle + 8);
        var begin = Ptr(manager + 0x290);
        var end = Ptr(manager + 0x298);
        if (physics == 0 || begin == 0 || end <= begin || end - begin > 4096 || (end - begin) % 8 != 0)
            return null;
        var entries = read(begin, (int)(end - begin));
        float? distance = null;
        for (int i = 0; i < entries.Length; i += 8)
        {
            var entry = BitConverter.ToUInt64(entries, i);
            if (entry == 0) continue;
            var owner = Ptr(entry + 0x120);
            if (owner == 0 || Ptr(owner + 0x30) != vehicle) continue;
            var reference = Ptr(entry + 0x18);
            if (distance.HasValue || reference == 0) return null;
            distance = CalculateDistance(read(entry + 0x7c, 12), read(reference + 0x80, 12));
            if (!distance.HasValue || Ptr(entry + 0x18) != reference || Ptr(entry + 0x120) != owner ||
                Ptr(owner + 0x30) != vehicle || Ptr(begin + (ulong)i) != entry) return null;
        }
        if (distance is null) return null;
        var motion = Dr2MotionMemory.Read(read(physics, 0x250c), read(vehicle + 51504, 12));
        var (speed, x, y, z) = (motion.Speed, motion.PosX, motion.PosY, motion.PosZ);
        if (!float.IsFinite(speed) || !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) ||
            Ptr(vehicle + 8) != physics || Ptr(imageBase + 0x1588800) != manager ||
            Ptr(manager + 0x290) != begin || Ptr(manager + 0x298) != end) return null;
        return new(distance.Value, speed, x, y, z) { Motion = motion, PhysicsAddress = physics };
    }

    // Native track-coordinate subtraction (0x920b50), including reverse and closed tracks.
    internal static float? CalculateDistance(ReadOnlySpan<byte> current, ReadOnlySpan<byte> origin)
    {
        if (!current[..7].SequenceEqual(origin[..7])) return null;
        var length = BitConverter.ToSingle(current);
        var delta = BitConverter.ToSingle(current[8..]) - BitConverter.ToSingle(origin[8..]);
        if (!float.IsFinite(length) || length <= 0 || !float.IsFinite(delta)) return null;
        if (current[5] == 0) delta = -delta;
        if (current[4] == 0) return Math.Clamp(delta, -length, length);
        var remainder = delta % length;
        if (remainder < 0) return remainder + length;
        return remainder == 0 && delta > 0 ? length : remainder;
    }
}
