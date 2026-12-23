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
    public void RejectsAmbiguousLocalPlayer()
    {
        Put(Opponent + 0xbc, BitConverter.GetBytes((ushort)12));
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
    }

    [Fact]
    public void RejectsDuplicateResultRecords()
    {
        U64(OtherRecord + 0x40, Player);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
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
    [InlineData(65)]
    public void BoundsPlayerCountBeforeFollowingEntries(int count)
    {
        I32(Players + 0x40, count);
        Assert.Null(Dr2RaceStateMemory.Read(Read, Image));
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
