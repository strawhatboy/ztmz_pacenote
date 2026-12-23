using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace ZTMZ.PacenoteTool.KT;

/// <summary>
/// Reads telemetry and session metadata from the supported Windows executable.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WrcGenerationsMemorySession : IWrcGenerationsSessionSource
{
    private const string SupportedHash = "C2D711BE210F4E1EA0E97882D070C359E66703CC6C40D39D9FC0E5FAF7824D2D";
    private readonly SafeProcessHandle handle;
    private readonly ulong imageBase;
    private readonly WrcGenerationsSessionCatalog catalog;

    internal static ProcessModule Verify(Process process)
    {
        var module = process.MainModule ?? throw new InvalidDataException("WRCG module unavailable");
        if (!Path.GetFileName(module.FileName).Equals("WRCG.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Not a WRCG process");
        using (var file = File.OpenRead(module.FileName))
            if (Convert.ToHexString(SHA256.HashData(file)) != SupportedHash)
                throw new NotSupportedException("WRCG executable build is not verified for memory telemetry");
        return module;
    }

    internal WrcGenerationsMemorySession(Process process)
    {
        var module = Verify(process);
        imageBase = (ulong)module.BaseAddress.ToInt64();
        handle = OpenProcess(0x1010, false, process.Id); // QUERY_LIMITED_INFORMATION | VM_READ
        if (handle.IsInvalid) { handle.Dispose(); throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); }
        try
        {
            // Verify the loaded image as well as the on-disk executable (ASLR supported).
            if (!ReadBytes(imageBase + 0x837130, 8).AsSpan().SequenceEqual(new byte[] { 0x48, 0x8b, 0x81, 0x50, 0x0d, 0, 0, 0xc3 }))
                throw new InvalidDataException("WRCG loaded session getter does not match the verified build");
            catalog = WrcGenerationsSessionCatalog.Load(Path.GetDirectoryName(module.FileName)!);
        }
        catch { handle.Dispose(); throw; }
    }

    public WrcGenerationsSessionSnapshot? Read()
    {
        try { return WrcGenerationsSessionMemory.Decode(ReadBytes, imageBase, catalog); }
        catch (IOException) { return null; } // Scene teardown/process exit is normal.
        catch (OverflowException) { return null; } // A torn/invalid pointer is never dereferenced.
    }

    public ZTMZ.PacenoteTool.Base.Game.CarDamageSnapshot? ReadDamage(ulong timer) =>
        WrcGenerationsSessionMemory.ReadDamage(ReadBytes, imageBase, timer);

    public ZTMZ.PacenoteTool.Base.Game.HybridTelemetrySnapshot? ReadHybrid(ulong timer) =>
        WrcGenerationsSessionMemory.ReadHybrid(ReadBytes, imageBase, timer);

    public float? ReadHandBrake() => WrcGenerationsSessionMemory.ReadHandBrake(ReadBytes, imageBase);

    public WrcGenerationsMemoryFrame? ReadTelemetry(WrcGenerationsSessionSnapshot session) =>
        WrcGenerationsSessionMemory.ReadTelemetry(ReadBytes, imageBase, session);

    private byte[] ReadBytes(ulong address, int length)
    {
        if (address < 0x10000 || address > 0x7fffffffffffUL - (ulong)length || length is < 1 or > 8192)
            throw new IOException("Invalid WRCG memory range");
        var bytes = new byte[length];
        if (!ReadProcessMemory(handle, (nint)address, bytes, (nuint)length, out var count) || count != (nuint)length)
            throw new IOException("WRCG session is unavailable");
        return bytes;
    }

    public void Dispose() => handle.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, nint address, [Out] byte[] buffer, nuint size, out nuint read);
}

/// <summary>Bounded portable decoder, separately testable without Win32 or a game.</summary>
internal static class WrcGenerationsSessionMemory
{
    private const int TimerSlotCount = 50; // 0x817718 rejects slot >= 0x32.

    internal static WrcGenerationsMemoryFrame? ReadTelemetry(Func<ulong, int, byte[]> read, ulong imageBase,
        WrcGenerationsSessionSnapshot session)
    {
        if (session.VehicleTimerAddress is not { } timer || session.StageAddress == 0 ||
            session.NativeResult?.TimerFailed == true) return null;

        return ReadVehicleOptional<WrcGenerationsMemoryFrame>(read, imageBase, timer, (participant, vehicle) =>
        {
            ulong Pointer(ulong address) => BinaryPrimitives.ReadUInt64LittleEndian(read(address, 8));
            var manager = Pointer(imageBase + 0x1c61660);
            if (manager == 0 || Pointer(manager + 0xd50) != session.StageAddress) return null;

            // 0x911d16–0x9122c6 fills the legacy UDP packet from these roots.
            var car = read(vehicle, 0x1744);
            var drive = BinaryPrimitives.ReadUInt64LittleEndian(car.AsSpan(0xa0));
            var wheels = BinaryPrimitives.ReadUInt64LittleEndian(car.AsSpan(0xa8));
            if (drive == 0 || wheels == 0) return null;
            var inputs = read(drive, 0xb28);
            var configuration = BinaryPrimitives.ReadUInt64LittleEndian(inputs.AsSpan(0x30));
            var dynamics = BinaryPrimitives.ReadUInt64LittleEndian(inputs.AsSpan(0x60));
            if (configuration == 0 || dynamics == 0) return null;

            var position = ReadPosition(read, imageBase, participant);

            var length = BinaryPrimitives.ReadSingleLittleEndian(read(session.StageAddress + 0x98, 4));
            if (length == 0) length = BinaryPrimitives.ReadSingleLittleEndian(read(session.StageAddress + 0x29c, 4));
            var distance = BinaryPrimitives.ReadSingleLittleEndian(read(timer + 0x88, 4));
            var flags = read(timer + 0x9c, 4);
            if (flags[1] > 1 || flags[3] != 0) return null;
            var data = WrcGenerationsVehicleTelemetry.Decode(car, inputs, read(configuration, 0x284),
                read(wheels, 0x2b4), read(dynamics, 0x30), position, distance, length);
            if (data is null) return null;

            var managerData = read(manager, 0x1381);
            var timing = ReadTiming(read, imageBase, manager, managerData);
            var freshTiming = timing?.TimerAddress == timer ? timing : null;
            if (freshTiming is null && (session.Timing is not null || flags[1] == 1 ||
                BinaryPrimitives.ReadInt32LittleEndian(read(timer + 0x3c, 4)) != 0)) return null;
            var frame = data.Value;
            frame.LapTime = (freshTiming?.RawLapMilliseconds ?? 0) / 1000f;
            // 0xcd1750 uses the process-wide QueryPerformanceCounter epoch.
            var timeOwner = Pointer(imageBase + 0x1c9df60);
            if (timeOwner != 0)
            {
                var start = BinaryPrimitives.ReadInt64LittleEndian(read(timeOwner + 8, 8));
                var epoch = BinaryPrimitives.ReadInt64LittleEndian(read(imageBase + 0x1c9df70, 8));
                var counter = Stopwatch.GetTimestamp();
                if (epoch >= 0 && start >= 0 && counter >= epoch && counter - epoch >= start)
                    frame.Time = (counter - epoch - start) / (float)Stopwatch.Frequency;
            }

            if (Pointer(manager + 0xd50) != session.StageAddress || Pointer(vehicle + 0xa0) != drive ||
                Pointer(vehicle + 0xa8) != wheels || Pointer(drive + 0x30) != configuration ||
                Pointer(drive + 0x60) != dynamics || !read(timer + 0x9c, 4).AsSpan().SequenceEqual(flags)) return null;
            float? finish = flags[1] == 1 && freshTiming is { LapEnded: true } && frame.LapTime > 0 ? frame.LapTime : null;
            return new(frame, finish);
        });
    }

    // World position is optional. Losing its transform must not drop the vehicle
    // frame that drives the stage clock and live pacenote playback.
    private static byte[] ReadPosition(Func<ulong, int, byte[]> read, ulong imageBase, ulong participant)
    {
        try
        {
            ulong Pointer(ulong address) => BinaryPrimitives.ReadUInt64LittleEndian(read(address, 8));
            var owner = Pointer(participant + 0x28);
            if (owner == 0) return [];
            var handle = Pointer(owner + 0x58);
            if (handle == 0) return [];

            int Index() => BinaryPrimitives.ReadInt32LittleEndian(read(handle + 0x48, 4));
            var index = Index();
            if (index < 0) return []; // WRCG clears the index to -1 on release.

            // The transform allocator grows in groups of 128. Check both its logical
            // capacity and the backing buffer, whose committed bytes include padding.
            const int stride = 0x30;
            ulong PositionTable()
            {
                var pool = read(imageBase + 0x1cf62d0, 0xc8);
                var table = BinaryPrimitives.ReadUInt64LittleEndian(pool.AsSpan(0x10));
                var buffer = BinaryPrimitives.ReadUInt64LittleEndian(pool.AsSpan(0x40));
                var committedBytes = BinaryPrimitives.ReadInt32LittleEndian(pool.AsSpan(0x48));
                var groups = BinaryPrimitives.ReadInt32LittleEndian(pool.AsSpan(0xc4));
                return table == buffer && index / 128 < groups && index < committedBytes / stride ? table : 0;
            }

            var table = PositionTable();
            if (table == 0) return [];
            var position = read(checked(table + (ulong)index * stride), stride);
            if (Pointer(participant + 0x28) != owner || Pointer(owner + 0x58) != handle ||
                Index() != index || PositionTable() != table) return [];
            return position;
        }
        catch (IOException) { return []; }
        catch (OverflowException) { return []; }
    }

    internal static ZTMZ.PacenoteTool.Base.Game.CarDamageSnapshot? ReadDamage(
        Func<ulong, int, byte[]> read, ulong imageBase, ulong expectedTimer) =>
        ReadVehicleOptional(read, imageBase, expectedTimer,
            (participant, vehicle) => KtMechanicalDamage.Read(read, imageBase, participant, vehicle, 0x9b0, 0x1747968, "wrcg",
                KtTyreDamage.Read(read, vehicle, 0x1b8c)));

    internal static ZTMZ.PacenoteTool.Base.Game.HybridTelemetrySnapshot? ReadHybrid(
        Func<ulong, int, byte[]> read, ulong imageBase, ulong expectedTimer) =>
        ReadVehicleOptional(read, imageBase, expectedTimer,
            (participant, vehicle) => WrcGenerationsHybrid.Read(read, participant, vehicle));

    private static T? ReadVehicleOptional<T>(Func<ulong, int, byte[]> read, ulong imageBase,
        ulong expectedTimer, Func<ulong, ulong, T?> decode) where T : class
    {
        try
        {
            ulong Pointer(ulong address) => BinaryPrimitives.ReadUInt64LittleEndian(read(address, 8));
            int Integer(ulong address) => BinaryPrimitives.ReadInt32LittleEndian(read(address, 4));
            var manager = Pointer(imageBase + 0x1c61660);
            if (manager == 0 || expectedTimer == 0) return null;
            var race = Pointer(manager + 0x48);
            if (race == 0 || race != Pointer(imageBase + 0x1d61938)) return null;
            var mode = Integer(manager + 0x12d0);
            var submode = Integer(manager + 0x12e0);
            var index = mode == 7 && submode != 5 ? read(manager + 0x1380, 1)[0] : 0;
            if (index >= TimerSlotCount) return null;
            var slot = race + 0x4e8 + (ulong)index * 8;
            var timer = Pointer(slot);
            if (timer != expectedTimer || read(timer + 0x9f, 1)[0] != 0) return null;
            var participant = Pointer(timer + 0xa0);
            if (participant == 0 || Pointer(participant + 0x38) != timer) return null;
            var vehicle = Pointer(participant + 0x70);
            if (vehicle == 0 || Pointer(vehicle) != imageBase + 0x1744518 || Pointer(vehicle + 0x80) != participant) return null;
            var value = decode(participant, vehicle);
            if (Pointer(imageBase + 0x1c61660) != manager || Pointer(manager + 0x48) != race ||
                Pointer(imageBase + 0x1d61938) != race || Pointer(slot) != timer ||
                Pointer(timer + 0xa0) != participant || Pointer(participant + 0x38) != timer ||
                Pointer(participant + 0x70) != vehicle || Pointer(vehicle + 0x80) != participant ||
                Integer(manager + 0x12d0) != mode || Integer(manager + 0x12e0) != submode ||
                (mode == 7 && submode != 5 && read(manager + 0x1380, 1)[0] != index)) return null;
            return value;
        }
        catch (IOException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static float? ReadHandBrake(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        try
        {
            ulong Pointer(ulong address) => BinaryPrimitives.ReadUInt64LittleEndian(read(address, 8));
            int Integer(ulong address) => BinaryPrimitives.ReadInt32LittleEndian(read(address, 4));
            var manager = Pointer(imageBase + 0x1c61660);
            if (manager == 0) return null;
            var race = Pointer(manager + 0x48);
            if (race == 0 || race != Pointer(imageBase + 0x1d61938)) return null;
            var mode = Integer(manager + 0x12d0);
            var submode = Integer(manager + 0x12e0);
            var index = mode == 7 && submode != 5 ? read(manager + 0x1380, 1)[0] : 0;
            if (index >= TimerSlotCount) return null;
            var slot = race + 0x4e8 + (ulong)index * 8;
            var timer = Pointer(slot);
            if (timer == 0 || read(timer + 0x9f, 1)[0] != 0) return null;
            // Timer -> participant must agree in both directions. The UDP
            // producer reads participant+0x70 -> vehicle+0xa0 -> controls+0x170.
            // Debug HUD at 0x1199dba labels input index 2 as Handbrake;
            // getter 0x11dce40 reads controls[index] without conversion.
            var participant = Pointer(timer + 0xa0);
            if (participant == 0 || Pointer(participant + 0x38) != timer) return null;
            var vehicle = Pointer(participant + 0x70);
            if (vehicle == 0) return null;
            var drive = Pointer(vehicle + 0xa0);
            if (drive == 0) return null;
            var value = BinaryPrimitives.ReadSingleLittleEndian(read(drive + 0x178, 4));
            if (!float.IsFinite(value) || value is < 0 or > 1) return null;
            if (Pointer(imageBase + 0x1c61660) != manager || Pointer(manager + 0x48) != race ||
                Pointer(imageBase + 0x1d61938) != race || Pointer(slot) != timer ||
                Pointer(timer + 0xa0) != participant || Pointer(participant + 0x38) != timer ||
                Pointer(participant + 0x70) != vehicle || Pointer(vehicle + 0xa0) != drive ||
                Integer(manager + 0x12d0) != mode || Integer(manager + 0x12e0) != submode ||
                (mode == 7 && submode != 5 && read(manager + 0x1380, 1)[0] != index)) return null;
            return value;
        }
        catch (IOException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static WrcGenerationsSessionSnapshot? Decode(Func<ulong, int, byte[]> read, ulong imageBase,
        WrcGenerationsSessionCatalog catalog)
    {
        static ulong Pointer(byte[] data, int offset = 0) => BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8));
        static int Integer(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
        var manager = Pointer(read(imageBase + 0x1c61660, 8));
        if (manager == 0) return null;
        var race = read(manager, 0x1381);
        var stageAddress = Pointer(race, 0xd50);
        var rallyAddress = Pointer(race, 0xd58);
        var profiles = Pointer(race, 0x1378);
        var count = Integer(race, 0x1374);
        var index = race[0x1380]; // The game's player-0 -> profile-index mapping, not first loaded car.
        // 0x837140 checks the mapped byte against the live signed profile count.
        if (stageAddress == 0 || rallyAddress == 0 || profiles == 0 || index >= count) return null;
        var profileAddress = checked(profiles + (ulong)index * 0x210);
        var profile = read(profileAddress, 0x210);
        var carAddress = Pointer(profile, 0x30);
        if (carAddress == 0) return null;
        var stage = read(stageAddress, 0x20);
        var rally = read(rallyAddress, 0x18);
        var car = read(carAddress, 0x20);
        float? shiftWarning = null;
        try
        {
            // CARS.CFG loader 0x51d6a5/0x51d6dd: HudMaxRpm/HudRedRpm.
            // Tachometer 0x57de00 normalizes red/max; 0x57fe55 triggers
            // its warning animation when the current ratio crosses red/max.
            var hud = read(carAddress + 0x1f8, 8);
            var hudMax = Integer(hud, 0);
            var hudRed = Integer(hud, 4);
            if (hudRed >= 100 && hudRed <= hudMax && hudMax <= 30000) shiftWarning = hudRed;
        }
        catch (IOException) { /* Optional HUD metadata must not suppress telemetry. */ }
        var stageIndex = Integer(stage, 8);
        var rallyIndex = Integer(rally, 8);
        var carNameId = Integer(car, 0x14);
        var trackName = catalog.Name(Integer(stage, 0xc));
        var rallyName = catalog.Name(Integer(rally, 0x10));
        var carName = catalog.Name(carNameId);
        // These IDs form the session identity. Neither indexes an array here.
        if (stageIndex < 0 || rallyIndex < 0 ||
            trackName.Length == 0 || rallyName.Length == 0 || carName.Length == 0) return null;
        var timing = ReadTiming(read, imageBase, manager, race);
        var nativeResult = ReadNativeResult(read, imageBase, manager, profileAddress, profile);
        // Reject mixed snapshots while the game replaces scene/profile objects.
        if (Pointer(read(imageBase + 0x1c61660, 8)) != manager ||
            Pointer(read(manager + 0xd50, 8)) != stageAddress || Pointer(read(manager + 0xd58, 8)) != rallyAddress ||
            Integer(read(manager + 0x1374, 4), 0) != count || Pointer(read(manager + 0x1378, 8)) != profiles ||
            read(manager + 0x1380, 1)[0] != index ||
            Pointer(read(profileAddress + 0x30, 8)) != carAddress) return null;
        var raw = Integer(profile, 0x19c);
        var total = Integer(profile, 0x1a0);
        var ready = profile[0x1a4] == 1 && profile[0x1a5] == 0 && raw is > 0 and < 86_400_000 && total >= raw && total < 86_400_000;
        return new($"{rallyIndex}:{stageIndex}:{carNameId}:{profileAddress:x}",
            $"{rallyName} - {trackName}", carName, catalog.Class(carNameId), ready, raw, total, timing)
        { ShiftWarningRpm = shiftWarning, NativeResult = nativeResult, StageAddress = stageAddress };
    }

    private static WrcGenerationsNativeResult? ReadNativeResult(Func<ulong, int, byte[]> read,
        ulong imageBase, ulong manager, ulong profileAddress, byte[] profile)
    {
        try
        {
            ulong Pointer(ulong address) => BinaryPrimitives.ReadUInt64LittleEndian(read(address, 8));
            int Integer(ulong address) => BinaryPrimitives.ReadInt32LittleEndian(read(address, 4));
            var race = Pointer(manager + 0x48);
            if (race == 0 || Pointer(imageBase + 0x1d61938) != race) return null;
            var mode = Integer(manager + 0x12d0);
            var submode = Integer(manager + 0x12e0);
            // Giveup uses another player's timer selection in mode 5. Until
            // that mapping is verified, never classify that mode's failure.
            if (mode == 5) return null;
            var index = mode == 7 && submode != 5 ? read(manager + 0x1380, 1)[0] : 0;
            if (index >= TimerSlotCount) return null;
            var slot = race + 0x4e8 + (ulong)index * 8;
            var timer = Pointer(slot);
            if (timer == 0) return null;
            var participant = Pointer(timer + 0xa0);
            if (participant == 0 || Pointer(participant + 0x38) != timer) return null;
            var flags = read(timer + 0x9c, 4);
            if (flags[0] > 1 || flags[1] > 1 || flags[3] > 1 || profile[0x1a4] > 1 || profile[0x1a5] > 1) return null;
            // Giveup writes timer+9f; ProcessRaceStats copies it to profile+1a5.
            // Read failures/torn results must not manufacture a retirement.
            if (Pointer(manager + 0x48) != race || Pointer(imageBase + 0x1d61938) != race ||
                Pointer(slot) != timer || Pointer(timer + 0xa0) != participant ||
                Pointer(participant + 0x38) != timer || Integer(manager + 0x12d0) != mode ||
                Integer(manager + 0x12e0) != submode ||
                (mode == 7 && submode != 5 && read(manager + 0x1380, 1)[0] != index) ||
                !read(timer + 0x9c, 4).AsSpan().SequenceEqual(flags) ||
                !read(profileAddress + 0x19c, 10).AsSpan().SequenceEqual(profile.AsSpan(0x19c, 10))) return null;
            return new(race, timer, flags[0] == 1, flags[1] == 1, flags[3] == 1, profile[0x1a4] == 1, profile[0x1a5] == 1);
        }
        catch (IOException) { return null; }
        catch (OverflowException) { return null; }
    }

    private static WrcGenerationsTimingSnapshot? ReadTiming(Func<ulong, int, byte[]> read, ulong imageBase,
        ulong manager, byte[] managerData)
    {
        // Optional: a torn timing read must not discard otherwise valid names.
        try
        {
            ulong Pointer(ulong p) => BinaryPrimitives.ReadUInt64LittleEndian(read(p, 8));
            int Integer(ulong p) => BinaryPrimitives.ReadInt32LittleEndian(read(p, 4));
            var race = BinaryPrimitives.ReadUInt64LittleEndian(managerData.AsSpan(0x48, 8));
            if (race == 0 || Pointer(imageBase + 0x1d61938) != race) return null;
            // Match the game's active-timer getter (0x8176d0), including its
            // player mapping in mode 7 (except submode 5).
            var mode = BinaryPrimitives.ReadInt32LittleEndian(managerData.AsSpan(0x12d0, 4));
            var submode = BinaryPrimitives.ReadInt32LittleEndian(managerData.AsSpan(0x12e0, 4));
            var index = mode == 7 && submode != 5 ? managerData[0x1380] : 0;
            if (index >= TimerSlotCount) return null;
            var slot = race + 0x4e8 + (ulong)index * 8;
            var timer = Pointer(slot);
            if (timer == 0) return null;
            var timerData = read(timer, 0xe0);
            if (timerData[0x9f] != 0) return null;
            var count = BinaryPrimitives.ReadInt32LittleEndian(timerData.AsSpan(0x3c, 4));
            var laps = BinaryPrimitives.ReadUInt64LittleEndian(timerData.AsSpan(0x40, 8));
            // 0x9121E1 selects count - 1 when positive. 0x1160AF0 uses a 0x250 stride.
            if (count < 1 || laps == 0) return null;
            var lap = checked(laps + (ulong)(count - 1) * 0x250);
            if (lap > ulong.MaxValue - (0x250 - 1)) return null;
            var start = ReadProtectedInteger(read, imageBase, lap + 0x10);
            var end = ReadProtectedInteger(read, imageBase, lap + 0x20);
            var clock = Pointer(race + 0x898);
            if (start is null || end is null || (end == 0 && clock == 0)) return null;
            var now = end != 0 ? end : ReadProtectedInteger(read, imageBase, clock + 0x2f0);
            var penalty = ReadProtectedInteger(read, imageBase, timer + 0xc8);
            if (now is null || penalty is null || penalty < 0 || penalty >= 86_400_000) return null;
            long raw = (long)now.Value - start.Value;
            if (raw is < 0 or >= 86_400_000) return null;
            // Validate ownership and lap identity again after the numeric reads.
            if (Pointer(manager + 0x48) != race || Pointer(imageBase + 0x1d61938) != race ||
                Pointer(slot) != timer || Integer(timer + 0x3c) != count || Pointer(timer + 0x40) != laps ||
                ReadProtectedInteger(read, imageBase, lap + 0x10) != start ||
                ReadProtectedInteger(read, imageBase, lap + 0x20) != end) return null;
            return new(timer, (int)raw, penalty.Value) { LapEnded = end != 0 };
        }
        catch (IOException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static int? ReadProtectedInteger(Func<ulong, int, byte[]> read, ulong imageBase, ulong address)
    {
        // Read-only equivalent of the value extraction in 0x415310. The game
        // relocates slots even when reading them; never execute its getter or
        // mutate its table. Retry boundedly if the slot moves during our read.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var table = BinaryPrimitives.ReadUInt64LittleEndian(read(imageBase + 0x1bbf030, 8));
            var index = BinaryPrimitives.ReadUInt32LittleEndian(read(address + 8, 4));
            if (table == 0 || index >= 1_000_000) return null;
            var value = BinaryPrimitives.ReadUInt32LittleEndian(read(checked(table + index * 4UL), 4));
            if (BinaryPrimitives.ReadUInt32LittleEndian(read(address + 8, 4)) != index ||
                BinaryPrimitives.ReadUInt64LittleEndian(read(imageBase + 0x1bbf030, 8)) != table ||
                BinaryPrimitives.ReadUInt32LittleEndian(read(checked(table + index * 4UL), 4)) != value) continue;
            var mask = unchecked(((uint)(address + 8) + index) * 0x159a55e5u + 0x159ae628u);
            return unchecked((int)(value ^ (mask == 0 ? 0xb10be924u : mask)));
        }
        return null;
    }
}
