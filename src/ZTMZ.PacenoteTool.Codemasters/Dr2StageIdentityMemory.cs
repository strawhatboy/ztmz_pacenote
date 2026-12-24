using System;
using System.IO;

namespace ZTMZ.PacenoteTool.Codemasters;

public readonly record struct Dr2StageIdentity(float? TrackLength, string? RouteId, string? CarCode)
{
    public ulong StageAddress { get; init; }
}

internal static class Dr2StageIdentityMemory
{
    public static Dr2StageIdentity Read(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        float? length = null;
        ulong stageAddress = 0;
        string? code = null, route = null;
        try { route = ReadRouteId(read, imageBase); }
        catch (IOException) { /* The scene loader clears these buffers during transitions. */ }
        try { length = ReadTrackLength(read, imageBase, out stageAddress); }
        catch (IOException) { /* Track and vehicle load independently. */ }
        try
        {
            var vehicle = Dr2VehicleMemory.FindLocalVehicle(read, imageBase);
            if (vehicle != 0)
            {
                var physics = BitConverter.ToUInt64(read(vehicle + 8, 8));
                var car = Dr2VehicleMemory.ReadCarCode(read, physics);
                if (BitConverter.ToUInt64(read(vehicle + 8, 8)) == physics &&
                    Dr2VehicleMemory.FindLocalVehicle(read, imageBase) == vehicle)
                {
                    code = car;
                }
            }
        }
        catch (IOException) { /* Local car is being replaced. */ }
        return new(length, route, code) { StageAddress = stageAddress };
    }

    internal static string? ReadRouteId(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        // The scene loader (0x487480) sets both 64-byte strings before constructing
        // the active track path. The game's getters return these same two buffers.
        var address = imageBase + 0x168cb80;
        var pair = read(address, 128);
        var location = ReadToken(pair.AsSpan(0, 64));
        var route = ReadToken(pair.AsSpan(64, 64));
        if (location is null || route is null or "route_" || !route.StartsWith("route_", StringComparison.Ordinal) ||
            !pair.AsSpan().SequenceEqual(read(address, 128))) return null;
        return location + "_" + route;
    }

    private static string? ReadToken(ReadOnlySpan<byte> buffer)
    {
        var end = buffer.IndexOf((byte)0);
        if (end <= 0) return null;
        foreach (var c in buffer[..end])
            if (!char.IsAsciiLetterOrDigit((char)c) && c != '_') return null;
        return System.Text.Encoding.ASCII.GetString(buffer[..end]).ToLowerInvariant();
    }

    private static float? ReadTrackLength(Func<ulong, int, byte[]> read, ulong imageBase, out ulong stageAddress)
    {
        stageAddress = 0;
        ulong Ptr(ulong at) => BitConverter.ToUInt64(read(at, 8));
        uint U32(ulong at) => BitConverter.ToUInt32(read(at, 4));
        var manager = Ptr(imageBase + 0x1588800);
        if (manager == 0) return null;
        var activeId = U32(manager + 0x280);
        // The stage map owns a circular list. Match its active key before reading
        // segment zero, the same segment used by the game's telemetry exporter.
        var sentinel = manager + 0xc0;
        var node = Ptr(sentinel + 8);
        for (int i = 0; i < 256 && node != 0 && node != sentinel; i++, node = Ptr(node + 8))
        {
            if (U32(node + 16) != activeId) continue;
            var stage = Ptr(node + 24);
            if (stage == 0) return null;
            var segmentCount = U32(stage + 48);
            if (segmentCount == 0) return null;
            var segments = Ptr(stage + 32);
            if (segments == 0) return null;
            var first = Ptr(segments);
            if (first == 0) return null;
            var length = BitConverter.ToSingle(read(first + 0xc8, 4));
            if (float.IsFinite(length) && length > 0 && Ptr(imageBase + 0x1588800) == manager &&
                U32(manager + 0x280) == activeId && Ptr(node + 24) == stage &&
                U32(stage + 48) == segmentCount && Ptr(stage + 32) == segments && Ptr(segments) == first)
            {
                stageAddress = stage;
                return length;
            }
            break;
        }
        return null;
    }
}
