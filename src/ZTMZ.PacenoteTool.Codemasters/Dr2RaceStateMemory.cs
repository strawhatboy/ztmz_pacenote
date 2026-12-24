using System;
using System.IO;

namespace ZTMZ.PacenoteTool.Codemasters;

// Names/order come from native state-name accessor RVA 0x4c6060.
public enum Dr2RaceState
{
    Finished, TimedOut, Eliminated, Racing, TerminalDamage, Retired,
    Disqualified, Griefing, Disconnected, Spectated, None
}

public readonly record struct Dr2RaceStateSnapshot(ulong RecordAddress, Dr2RaceState State)
{
    public bool? Paused { get; init; }
    public float? StageSeconds { get; init; }
    public float? FinishSeconds { get; init; }
    public Dr2VehicleTelemetry? Vehicle { get; init; }
    public Dr2RaceTiming Timing { get; init; }
    public Dr2StageProgress? Progress { get; init; }
}

public readonly record struct Dr2RaceTiming(int Lap, int TotalLaps, int Position, int Sector,
    float Split1, float Split2, float? Completion)
{
    public float? SessionSeconds { get; init; }
}

/// <summary>Read-only counterpart of native local-player result lookup 0x42abc0.
/// The caller must gate this layout with Dr2VehicleMemory.SupportedHash.</summary>
public static class Dr2RaceStateMemory
{
    // Career Rally has been observed with 150 entries. Bound a single pointer
    // table snapshot by the transport's read size, not a guessed field size.
    private const int MaxTableEntries = DirtMemoryLimits.MaxReadBytes / sizeof(ulong);

    public static Dr2RaceStateSnapshot? Read(Func<ulong, int, byte[]> read, ulong imageBase) =>
        Read(read, imageBase, out _);

    internal static Dr2RaceStateSnapshot? Read(Func<ulong, int, byte[]> read, ulong imageBase, out string? waitingFor)
    {
        static ulong CheckedPointer(ulong value)
        {
            if (value < 0x10000 || value > 0x7fffffffffff || value % 8 != 0)
                throw new IOException("DR2 race-state pointer is unavailable.");
            return value;
        }
        ulong Ptr(ulong address) => CheckedPointer(BitConverter.ToUInt64(read(address, 8)));
        int Int(ulong address) => BitConverter.ToInt32(read(address, 4));
        ushort Short(ulong address) => BitConverter.ToUInt16(read(address, 2));

        waitingFor = "player list";
        var players = Ptr(imageBase + 0x16951e8);
        var playerCount = Int(players + 0x40);
        if (playerCount is < 1 or > MaxTableEntries) return null;
        var playerList = Ptr(players + 0x30);
        waitingFor = "local player service";
        var services = Ptr(imageBase + 0x1695150);
        var serviceIndex = Int(imageBase + 0x16940c4);
        if (!DirtRegistry.Contains(read, imageBase, DirtRegistry.Dr2ServiceCount, serviceIndex)) return null;
        var serviceTable = Ptr(services + 8);
        var localService = Ptr(serviceTable + (ulong)serviceIndex * 8);
        var localId = Short(localService + 0x2a);
        waitingFor = "one matching local player";
        var playerPointers = read(playerList, playerCount * sizeof(ulong));
        ulong player = 0, playerSlot = 0;
        for (var i = 0; i < playerCount; i++)
        {
            var candidate = CheckedPointer(BitConverter.ToUInt64(playerPointers, i * sizeof(ulong)));
            if (Int(candidate + 0x2c) != 3 || Short(candidate + 0xbc) != localId) continue;
            if (player != 0) return null;
            player = candidate;
            playerSlot = playerList + (ulong)i * sizeof(ulong);
        }
        if (player == 0) return null;

        waitingFor = "race results table";
        var race = Ptr(imageBase + 0x1695240);
        var count = BitConverter.ToUInt64(read(race + 0xacb0, 8));
        if (count is < 1 or > MaxTableEntries) return null;
        var records = Ptr(race + 0xaca0);
        waitingFor = "one matching local race record";
        var recordPointers = read(records, (int)count * sizeof(ulong));
        ulong record = 0, recordSlot = 0;
        for (int i = 0; i < (int)count; i++)
        {
            var candidate = BitConverter.ToUInt64(recordPointers, i * sizeof(ulong));
            if (candidate == 0) continue;
            if (Ptr(candidate + 0x40) != player) continue;
            if (record != 0) return null;
            record = candidate;
            recordSlot = records + (ulong)i * sizeof(ulong);
        }
        if (record == 0) return null;
        waitingFor = "recognized race state";
        // 0x4c5110 decodes record+0x18 with the process key from 0xa0c00.
        var key = Int(imageBase + 0x15d8510);
        var state = Int(record + 0x18) ^ key;
        if (state is < 0 or > (int)Dr2RaceState.None) return null;
        bool? paused = null;
        try
        {
            // The pause screen calls 0x4d3f50 on entry and resume.
            var slot = Int(imageBase + 0x169406c);
            if (DirtRegistry.Contains(read, imageBase, DirtRegistry.Dr2ServiceCount, slot))
            {
                var service = Ptr(serviceTable + (ulong)slot * 8);
                var flag = read(service + 1365, 1)[0];
                if (flag <= 1 && Ptr(serviceTable + (ulong)slot * 8) == service)
                    paused = flag == 1;
            }
        }
        catch (IOException) { /* Optional service during scene transitions. */ }

        (float? stage, float? finish, Dr2RaceTiming timing) = (null, null, default);
        try { (stage, finish, timing) = ReadTimes(read, imageBase, key); }
        catch (IOException) { /* Result and pause can outlive the timing component. */ }
        Dr2StageProgress? progress = null;
        if (state == (int)Dr2RaceState.Racing)
        {
            try { progress = Dr2StageProgressMemory.Read(read, imageBase); }
            catch (IOException) { /* The track can unload before the race record. */ }
        }
        // Reject ownership changes or teardown during the multi-read snapshot.
        waitingFor = "consistent race snapshot";
        if (Ptr(imageBase + 0x16951e8) != players || Ptr(imageBase + 0x1695240) != race ||
            Ptr(players + 0x30) != playerList || Int(players + 0x40) != playerCount ||
            Ptr(race + 0xaca0) != records || BitConverter.ToUInt64(read(race + 0xacb0, 8)) != count ||
            Ptr(imageBase + 0x1695150) != services || Ptr(services + 8) != serviceTable ||
            Int(imageBase + 0x16940c4) != serviceIndex ||
            Ptr(serviceTable + (ulong)serviceIndex * 8) != localService || Short(localService + 0x2a) != localId ||
            BitConverter.ToUInt64(read(playerSlot, 8)) != player || BitConverter.ToUInt64(read(recordSlot, 8)) != record ||
            Int(player + 0x2c) != 3 || Short(player + 0xbc) != localId ||
            Ptr(record + 0x40) != player || Int(imageBase + 0x15d8510) != key) return null;
        waitingFor = null;
        return new(record, (Dr2RaceState)state) { Paused = paused, StageSeconds = stage, FinishSeconds = finish, Progress = progress, Timing = timing };
    }

    private static (float? Stage, float? Finish, Dr2RaceTiming Timing) ReadTimes(Func<ulong, int, byte[]> read, ulong imageBase, int key)
    {
        ulong U64(ulong at) => BitConverter.ToUInt64(read(at, 8));
        int I32(ulong at) => BitConverter.ToInt32(read(at, 4));
        // First local racer, then its VehicleRaceInformation component, as in 0x534770.
        var manager = U64(imageBase + 0x1695220);
        if (manager == 0) return default;
        var first = U64(manager + 288);
        if (first == 0 || U64(manager + 296) <= first) return default;
        var entity = U64(first);
        if (entity == 0) return default;
        var registry = U64(entity + 40);
        if (registry == 0) return default;
        var components = U64(registry + 8);
        var slot = I32(imageBase + 0x1f58490);
        if (components == 0 || !DirtRegistry.Contains(read, imageBase, DirtRegistry.Dr2ComponentCount, slot)) return default;
        var info = U64(components + (ulong)slot * 8);
        if (info == 0 || U64(info) != imageBase + 0x1390500) return default;

        // 0x92aa40 returns the current lap clock; 0x92aac0 returns the last completed lap.
        var timeKey = U64(imageBase + 0x15e3500);
        var inactive = read(info + 25084, 1)[0] != 0
            ? (BitConverter.ToUInt16(read(info + 24878, 2)) & 0x7ff) == 0x7ff
            : (I32(info + 36) ^ key) == -1;
        ulong elapsed = 0;
        float? sessionSeconds = null;
        if (!inactive || read(info + 24856, 1)[0] != 0 || I32(info + 24860) == 0)
        {
            var clocks = read(info + 56, 24);
            var sessionTime = BitConverter.ToUInt64(clocks, 0) ^ timeKey;
            if (sessionTime <= long.MaxValue) sessionSeconds = (float)(sessionTime * 0.000001);
            elapsed = unchecked(sessionTime -
                                (BitConverter.ToUInt64(clocks, 16) ^ timeKey));
        }
        var last = U64(info + 128) ^ timeKey;
        var timing = default(Dr2RaceTiming);
        try
        {
            var lap = I32(info + 32) ^ key;
            var completed = I32(info + 36) ^ key;
            var currentLap = read(info + 25084, 1)[0] != 0 ? BitConverter.ToUInt16(read(info + 24876, 2)) & 1023 : lap;
            var position = (I32(info + 12) ^ key) + 1;
            var track = U64(imageBase + 0x1588800);
            var total = track == 0 ? 0 : I32(track + 876) ^ key;
            var lapInfo = info + 1424 + 232 * (unchecked((ulong)currentLap) % 101);
            var sector = read(lapInfo + 112, 1)[0];
            float Split(int index) => sector > index ? (float)((U64(lapInfo + 16 + (ulong)index * 8) ^ timeKey) * 0.000001) : 0;
            var fraction = BitConverter.Int32BitsToSingle(I32(info + 1404) ^ I32(imageBase + 0x1683878));
            var completion = (completed >= 0 ? completed : lap - 1) + fraction;
            timing = new(currentLap, total, position, sector, Split(0), Split(1), float.IsFinite(completion) ? completion : null);
        }
        catch (IOException) { /* Split data can unload before the stage clock. */ }
        if (U64(manager + 288) != first || U64(first) != entity ||
            U64(components + (ulong)slot * 8) != info) return default;
        return (elapsed <= long.MaxValue ? (float)(elapsed * 0.000001) : null,
                last is > 0 and <= long.MaxValue ? (float)(last * 0.000001) : null, timing with { SessionSeconds = sessionSeconds });
    }
}
