using System;
using System.IO;

namespace ZTMZ.PacenoteTool.Codemasters;

internal readonly record struct Dr1RaceSnapshot(ulong VehicleAddress, ulong RecordAddress, Dr2RaceState State,
    bool? Paused, int? StartPhase, DirtRawData Timing)
{
    public ulong StageAddress { get; init; }
}

internal static class Dr1RaceMemory
{
    // WinMain stores the application at VA 0x11c8760. The physics exporter's update
    // (VA 0x6770f0) uses the first local entity and its owned track-coordinate entry.
    internal static Dr1RaceSnapshot? Read(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        uint U32(ulong address) => BitConverter.ToUInt32(read(address, 4));
        ulong Ptr(ulong address) => U32(address);
        var app = Ptr(imageBase + 0xdc8760);
        if (app == 0) return null;
        var world = Ptr(app + 160);
        if (world == 0 || Ptr(world) != imageBase + 0xc86f98) return null;
        var manager = Ptr(world + 5108);
        var track = Ptr(world + 5136);
        if (manager == 0) return null;
        var list = Ptr(manager + 196);
        var end = Ptr(manager + 200);
        if (list == 0 || end <= list || (end - list) % 4 != 0) return null;
        var entity = Ptr(list);
        if (entity == 0) return null;
        var vehicle = Ptr(entity + 64);
        var registry = Ptr(entity + 60);
        if (vehicle == 0 || registry == 0) return null;
        var components = Ptr(registry + 4);
        var slot = BitConverter.ToInt32(read(imageBase + 0xeb0258, 4));
        if (components == 0 || !DirtRegistry.Contains(read, imageBase, DirtRegistry.Dr1ComponentCount, slot)) return null;
        var cell = components + (ulong)slot * 4;
        if (cell > uint.MaxValue - 3) return null;
        var info = Ptr(cell);
        if (info == 0 || Ptr(info) != imageBase + 0xcf0b68) return null;
        // The stage script's Result condition (0x59dae0) reads this player's status.
        // Its data table at 0x10706fc names the four values. Retired (0x59dca0)
        // also tests the damage reason to distinguish terminal damage.
        var state = U32(entity + 580) switch
        {
            0 => Dr2RaceState.Racing,
            1 => Dr2RaceState.Finished,
            2 => Dr2RaceState.Disqualified,
            3 => U32(vehicle + 66396) == 8 ? Dr2RaceState.Retired : Dr2RaceState.TerminalDamage,
            _ => Dr2RaceState.None
        };
        bool SamePlayer() => Ptr(imageBase + 0xdc8760) == app && Ptr(app + 160) == world &&
            Ptr(world + 5108) == manager && Ptr(manager + 196) == list && Ptr(list) == entity &&
            Ptr(entity + 64) == vehicle && Ptr(entity + 60) == registry && Ptr(registry + 4) == components &&
            Ptr(cell) == info && Ptr(manager + 200) == end;
        if (state != Dr2RaceState.Racing)
        {
            // The results screen can tear down the route before the player result.
            var result = new DirtRawData();
            if (state == Dr2RaceState.Finished)
            {
                try
                {
                    var key = BitConverter.ToUInt64(read(imageBase + 0xdb6550, 8));
                    result.LastLapTime = Seconds(BitConverter.ToUInt64(read(info + 112, 8)) ^ key);
                }
                catch (IOException) { /* The result can precede a readable finish time. */ }
            }
            return SamePlayer() ? new(vehicle, info, state, null, null, result) : null;
        }
        if (track == 0) return null;
        var entries = Ptr(track + 240);
        var entriesEnd = Ptr(track + 244);
        if (entries == 0 || entriesEnd <= entries || entriesEnd - entries > 4096 ||
            (entriesEnd - entries) % 4 != 0) return null;
        float? distance = null;
        var pointers = read(entries, (int)(entriesEnd - entries));
        for (var i = 0; i < pointers.Length; i += 4)
        {
            ulong entry = BitConverter.ToUInt32(pointers, i);
            if (entry == 0) continue;
            var owner = Ptr(entry + 256);
            if (owner == 0 || Ptr(owner + 64) != vehicle) continue;
            var reference = Ptr(entry + 20);
            if (reference == 0 || distance.HasValue) return null;
            var current = read(entry + 108, 8);
            var origin = read(reference + 52, 8);
            var currentShape = BitConverter.ToUInt32(current);
            var originShape = BitConverter.ToUInt32(origin);
            if (currentShape == 0 || originShape == 0) return null;
            distance = CoordinateDistance(read(currentShape, 8), current, read(originShape, 8), origin);
            if (distance is null || Ptr(entry + 20) != reference || Ptr(entry + 256) != owner ||
                Ptr(owner + 64) != vehicle || Ptr(entries + (uint)i) != entry) return null;
        }
        if (distance is null) return null;
        // Track's first route and its first segment (0x9e7350).
        var routes = Ptr(track + 96 + 24);
        if (routes == 0 || U32(track + 96 + 32) == 0) return null;
        var segment = Ptr(routes);
        if (segment == 0) return null;
        var length = BitConverter.ToSingle(read(segment + 120, 4));
        if (!float.IsFinite(length) || length <= 0) return null;
        var timing = ReadTiming(read, imageBase, info, U32(track + 364));
        timing.LapDistance = distance.Value;
        timing.TrackLength = length;
        var phase = Dr1PhaseMemory.Read(read, imageBase);
        if (!SamePlayer() || Ptr(world + 5136) != track || Ptr(track + 240) != entries ||
            Ptr(track + 244) != entriesEnd || Ptr(track + 120) != routes || Ptr(routes) != segment) return null;
        return new(vehicle, info, state, phase.Item1, phase.Item2, timing) { StageAddress = segment };
    }

    private static float Seconds(ulong micros) => micros <= long.MaxValue ? (float)(micros * .000001) : 0;

    // Native coordinate subtraction (0x9e38f0). Both points must belong to the same
    // route geometry. Reverse stages and closed circuits have distinct conventions.
    internal static float? CoordinateDistance(ReadOnlySpan<byte> shape, ReadOnlySpan<byte> current,
        ReadOnlySpan<byte> otherShape, ReadOnlySpan<byte> origin)
    {
        var length = BitConverter.ToSingle(shape[4..]);
        if (!shape[..3].SequenceEqual(otherShape[..3]) || length != BitConverter.ToSingle(otherShape[4..]) ||
            !float.IsFinite(length) || length <= 0) return null;
        var delta = BitConverter.ToSingle(current[4..]) - BitConverter.ToSingle(origin[4..]);
        if (!float.IsFinite(delta)) return null;
        if (shape[1] == 0) delta = -delta;
        if (shape[0] == 0) return Math.Clamp(delta, -length, length);
        var wrapped = delta % length;
        return wrapped < 0 ? wrapped + length : wrapped == 0 && delta > 0 ? length : wrapped;
    }

    private static DirtRawData ReadTiming(Func<ulong, int, byte[]> read, ulong imageBase, ulong info, uint totalLaps)
    {
        uint key = BitConverter.ToUInt32(read(imageBase + 0xdb2720, 4));
        ulong timeKey = BitConverter.ToUInt64(read(imageBase + 0xdb6550, 8));
        uint floatKey = BitConverter.ToUInt32(read(imageBase + 0xdb5fc0, 4));
        var clock = read(info + 8, 112);
        int Number(int at) => unchecked((int)(BitConverter.ToUInt32(clock, at - 8) ^ key));
        ulong Time(int at) => BitConverter.ToUInt64(clock, at - 8) ^ timeKey;
        bool alternate = read(info + 24252, 1)[0] != 0;
        var lap = alternate ? BitConverter.ToUInt16(read(info + 24044, 2)) & 1023 : (ushort)Number(24);
        var completed = Number(28);
        var inactive = alternate ? (BitConverter.ToUInt16(read(info + 24046, 2)) & 2047) == 2047 : completed == -1;
        var hasTime = !inactive || read(info + 24024, 1)[0] != 0 || BitConverter.ToUInt32(read(info + 24028, 4)) == 0;
        var lapInfo = info + 1400 + 224u * ((uint)lap % 101);
        var sector = read(lapInfo + 220, 1)[0];
        float Split(int index) => sector > index ? Seconds(BitConverter.ToUInt64(read(lapInfo + 16 + (uint)index * 8, 8)) ^ timeKey) : 0;
        var fraction = BitConverter.UInt32BitsToSingle(BitConverter.ToUInt32(read(info + 1388, 4)) ^ floatKey);
        return new()
        {
            Time = Seconds(Time(48)), LapTime = hasTime ? Seconds(unchecked(Time(48) - Time(56))) : 0,
            LastLapTime = Seconds(Time(112)), CurrentLap = lap, LapsComplete = lap, TotalLaps = totalLaps ^ key,
            Sector = sector, Sector1Time = Split(0), Sector2Time = Split(1), CarPos = Number(8) + 1,
            CompletionRate = (completed >= 0 ? completed : Number(24) - 1) + fraction
        };
    }
}
