using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr2RaceStateMemoryTest
{
    private const ulong Image = 0x140000000, Players = 0x200000, PlayerList = 0x210000,
        Services = 0x220000, ServiceTable = 0x230000, Local = 0x240000,
        Player = 0x250000, Opponent = 0x260000, Race = 0x270000,
        Records = 0x280000, Record = 0x290000, OtherRecord = 0x300000;
    private const int Key = unchecked((int)0xbe1258ff);
    private readonly Dictionary<ulong, byte> memory = new();

    public Dr2RaceStateMemoryTest()
    {
        I32(Image + 0x1f96110, 9);
        I32(Image + 0x1f58478, 4);
        U64(Image + 0x16951e8, Players); I32(Players + 0x40, 2); U64(Players + 0x30, PlayerList);
        U64(Image + 0x1695150, Services); I32(Image + 0x16940c4, 7);
        U64(Services + 8, ServiceTable); U64(ServiceTable + 7 * 8, Local);
        Put(Local + 0x2a, BitConverter.GetBytes((ushort)12));
        U64(PlayerList, Opponent); U64(PlayerList + 8, Player);
        I32(Player + 0x2c, 3); Put(Player + 0xbc, BitConverter.GetBytes((ushort)12));
        I32(Opponent + 0x2c, 3); Put(Opponent + 0xbc, BitConverter.GetBytes((ushort)13));
        U64(Image + 0x1695240, Race); U64(Race + 0xacb0, 2); U64(Race + 0xaca0, Records);
        U64(Records, OtherRecord); U64(Records + 8, Record);
        U64(OtherRecord + 0x40, Opponent); U64(Record + 0x40, Player);
        I32(Image + 0x15d8510, Key);
        I32(Image + 0x169406c, -1);
        I32(Image + 0x201b930, 0);
        U64(Image + 0x1588800, 0);
        U64(Image + 0x1695220, 0);
        I32(OtherRecord + 0x18, Key ^ (int)Dr2RaceState.Retired);
        I32(Record + 0x18, Key ^ (int)Dr2RaceState.Racing);
    }

    [Fact]
    public void LocalServiceOutsideRegistryCannotSupplyRaceState()
    {
        I32(Image + 0x1f96110, 7);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
        I32(Image + 0x1f96110, 8);
        Assert.NotNull(Dr2RaceStateMemory.Read(Read, Image));
    }

    [Theory]
    [InlineData(Dr2RaceState.Racing)]
    [InlineData(Dr2RaceState.Retired)]
    [InlineData(Dr2RaceState.TerminalDamage)]
    [InlineData(Dr2RaceState.Finished)]
    [InlineData(Dr2RaceState.None)]
    public void DecodesLocalPlayerAndIgnoresOpponent(Dr2RaceState state)
    {
        I32(Record + 0x18, Key ^ (int)state);
        Assert.Equal(new Dr2RaceStateSnapshot(Record, state), Dr2RaceStateMemory.Read(Read, Image));
    }

    [Theory]
    [InlineData(false, 123000000L, 223960000L)]
    [InlineData(true, 3600000000L, 3601500000L)]
    public void ReadsPauseAndTimingFromTheActiveNativeServices(bool alternate, long lapMicros, long finishMicros)
    {
        const ulong pause = 0x310000, manager = 0x320000, list = 0x330000, entity = 0x340000,
            registry = 0x350000, components = 0x360000, info = 0x370000, timeKey = 0x12345678;
        I32(Image + 0x169406c, 8); U64(ServiceTable + 8 * 8, pause); Put(pause + 1365, [1]);
        U64(Image + 0x1695220, manager); U64(manager + 288, list); U64(manager + 296, list + 8);
        U64(list, entity); U64(entity + 40, registry); U64(registry + 8, components);
        I32(Image + 0x1f58490, 3); U64(components + 3 * 8, info); U64(info, Image + 0x1390500);
        U64(Image + 0x15e3500, timeKey); Put(info + 25084, [alternate ? (byte)1 : (byte)0]); I32(info + 36, Key);
        Put(info + 24876, new byte[4]);
        U64(info + 56, (ulong)(lapMicros + 1000000) ^ timeKey); U64(info + 64, 0); U64(info + 72, 1000000 ^ timeKey);
        U64(info + 128, (ulong)finishMicros ^ timeKey);
        I32(info + 32, Key); I32(info + 12, Key ^ 1);
        I32(Image + 0x1683878, 0); I32(info + 1404, BitConverter.SingleToInt32Bits(.25f));
        Put(info + 1424 + 112, [1]); U64(info + 1424 + 16, 34000000 ^ timeKey);
        var sample = Dr2RaceStateMemory.Read(Read, Image)!.Value;
        var lapSeconds = (float)(lapMicros / 1_000_000d);
        Assert.Equal(new Dr2RaceTiming(0, 0, 2, 1, 34, 0, .25f) { SessionSeconds = lapSeconds + 1 }, sample.Timing);
        Assert.True(sample.Paused);
        Assert.Equal(lapSeconds, sample.StageSeconds);
        Assert.Equal((float)(finishMicros / 1_000_000d), sample.FinishSeconds);
        Put(pause + 1365, [0]); U64(info + 128, timeKey);
        sample = Dr2RaceStateMemory.Read(Read, Image)!.Value;
        Assert.False(sample.Paused);
        Assert.Null(sample.FinishSeconds);
    }

    [Fact]
    public void MultiplayerUsesLocalDistanceAndResultWhenOpponentFinishesFirst()
    {
        const ulong manager = 0x400000, entries = 0x410000;
        I32(Image + 0x201b930, 2);
        U64(Image + 0x1588800, manager);
        U64(manager + 0x290, entries);
        U64(manager + 0x298, entries + 16);

        void AddCar(ulong slot, ulong vehicle, int driver, float distance)
        {
            var physics = vehicle + 0x10000;
            var entry = vehicle + 0x20000;
            var owner = entry + 0x1000;
            var reference = entry + 0x2000;
            U64(Image + 0x201b7b0 + slot * 8, vehicle);
            U64(vehicle, Image + 0x1400c30);
            U64(vehicle + 8, physics);
            I32(vehicle + 0xd48, driver);
            Put(physics, new byte[0x250c]);
            Put(vehicle + 51504, new byte[12]);
            U64(entries + slot * 8, entry);
            U64(entry + 0x120, owner);
            U64(owner + 0x30, vehicle);
            U64(entry + 0x18, reference);
            var coordinate = new byte[12];
            BitConverter.GetBytes(5000f).CopyTo(coordinate, 0);
            coordinate[5] = 1;
            Put(reference + 0x80, coordinate);
            BitConverter.GetBytes(distance).CopyTo(coordinate, 8);
            Put(entry + 0x7c, coordinate);
        }

        const ulong localVehicle = 0x600000;
        AddCar(0, 0x500000, 1, 4999);
        AddCar(1, localVehicle, 0, 0);
        foreach (var (other, distance) in new[]
        {
            (Dr2RaceState.Racing, 0f),
            (Dr2RaceState.Finished, 270f),
            (Dr2RaceState.Disconnected, 305f)
        })
        {
            I32(OtherRecord + 0x18, Key ^ (int)other);
            Put(localVehicle + 0x20000 + 0x7c + 8, BitConverter.GetBytes(distance));
            var local = Dr2RaceStateMemory.Read(Read, Image)!.Value;
            Assert.Equal(Record, local.RecordAddress);
            Assert.Equal(Dr2RaceState.Racing, local.State);
            Assert.Equal(distance, local.Progress?.Distance);
            // Leaderboard order changes independently of player order.
            U64(Records, Record);
            U64(Records + 8, OtherRecord);
        }
        I32(Record + 0x18, Key ^ (int)Dr2RaceState.Finished);
        Assert.Equal(Dr2RaceState.Finished, Dr2RaceStateMemory.Read(Read, Image)?.State);
    }

    [Fact]
    public void RejectsAmbiguousLocalPlayer()
    {
        Put(Opponent + 0xbc, BitConverter.GetBytes((ushort)12));
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
    }

    [Fact]
    public void RejectsDuplicateResultRecords()
    {
        U64(OtherRecord + 0x40, Player);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image, out var reason));
        Assert.Equal("one matching local race record", reason);
    }

    [Fact]
    public void DiagnosticChangesAreRateLimitedAndRecoveryIsReported()
    {
        var diagnostics = new Dr2ReadDiagnostics();
        Assert.True(diagnostics.Observe(null, false, "player list", 0));
        Assert.False(diagnostics.Observe(null, false, "race results table", 200));
        Assert.False(diagnostics.Observe(null, false, "player list", 6000));
        Assert.True(diagnostics.Observe(Dr2RaceState.Racing, false, null, 6100));
        Assert.True(diagnostics.Observe(Dr2RaceState.Racing, true, null, 12000));
        Assert.False(diagnostics.Observe(Dr2RaceState.Racing, true, null, 20000));
        Assert.True(diagnostics.Observe(null, false, "player list", 21000));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(int.MaxValue)]
    public void RejectsUnknownState(int value)
    {
        I32(Record + 0x18, Key ^ value);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(DirtMemoryLimits.MaxReadBytes / sizeof(ulong) + 1)]
    public void BoundsPlayerCountBeforeFollowingEntries(int count)
    {
        I32(Players + 0x40, count);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image, out var reason));
        Assert.Equal("player list", reason);
    }

    [Theory]
    [InlineData(65, 64, 64)]
    [InlineData(150, 30, 30)] // Live Career Rally, Ascenso por valle el Gualet
    [InlineData(150, 149, 128)]
    [InlineData(151, 0, 150)]
    public void ReadsLocalDriverAndResultInLargeFields(int count, int playerIndex, int recordIndex)
    {
        I32(Players + 0x40, count);
        U64(Race + 0xacb0, (ulong)count);
        I32(Opponent + 0x2c, 0);
        for (int i = 0; i < count; i++)
        {
            U64(PlayerList + (ulong)i * 8, i == playerIndex ? Player : Opponent);
            U64(Records + (ulong)i * 8, i == recordIndex ? Record : OtherRecord);
        }
        var state = Dr2RaceStateMemory.Read(Read, Image);
        Assert.Equal(new Dr2RaceStateSnapshot(Record, Dr2RaceState.Racing), state);
    }

    [Fact]
    public void RejectsOversizedResultTableBeforeComputingByteCount()
    {
        U64(Race + 0xacb0, ulong.MaxValue);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
    }

    [Fact]
    public void RejectsReplacedLocalPlayerSlotDuringRead()
    {
        byte[] ChangingRead(ulong address, int count)
        {
            var bytes = Read(address, count);
            if (address == Record + 0x18) U64(PlayerList + 8, Opponent);
            return bytes;
        }
        Assert.Null(Dr2RaceStateMemory.Read(ChangingRead, Image));
    }

    [Fact]
    public void RejectsReplacedLocalResultSlotDuringRead()
    {
        byte[] ChangingRead(ulong address, int count)
        {
            var bytes = Read(address, count);
            if (address == Record + 0x18) U64(Records + 8, OtherRecord);
            return bytes;
        }
        Assert.Null(Dr2RaceStateMemory.Read(ChangingRead, Image));
    }

    [Fact]
    public void RejectsReassignedDriverIdDuringRead()
    {
        byte[] ChangingRead(ulong address, int count)
        {
            var bytes = Read(address, count);
            if (address == Record + 0x18) Put(Player + 0xbc, BitConverter.GetBytes((ushort)13));
            return bytes;
        }
        Assert.Null(Dr2RaceStateMemory.Read(ChangingRead, Image));
    }

    [Fact]
    public void RejectsOwnershipChangeDuringRead()
    {
        byte[] ChangingRead(ulong address, int count)
        {
            var bytes = Read(address, count);
            if (address == Record + 0x18) U64(Record + 0x40, Opponent);
            return bytes;
        }
        Assert.Null(Dr2RaceStateMemory.Read(ChangingRead, Image));
    }

    private void U64(ulong address, ulong value) => Put(address, BitConverter.GetBytes(value));
    private void I32(ulong address, int value) => Put(address, BitConverter.GetBytes(value));
    private void Put(ulong address, byte[] bytes)
    {
        for (var i = 0; i < bytes.Length; i++) memory[address + (ulong)i] = bytes[i];
    }
    private byte[] Read(ulong address, int count) => Enumerable.Range(0, count).Select(i => memory[address + (ulong)i]).ToArray();
}
