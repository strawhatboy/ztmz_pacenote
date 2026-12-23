using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1RaceMemoryTest
{
    private const uint Image = 0x700000, App = 0x100000, World = 0x110000,
        Manager = 0x120000, Track = 0x130000, List = 0x140000, Entity = 0x150000,
        Vehicle = 0x160000, Registry = 0x180000, Components = 0x190000, Info = 0x1a0000,
        Entries = 0x1b0000, Entry = 0x1c0000, Origin = 0x1d0000, Shape = 0x1e0000,
        Routes = 0x1f0000, Segment = 0x200000, Key = 0xabcdefab;
    private const ulong TimeKey = 0xabcd1234fedc9876;
    private readonly Dictionary<uint, byte> memory = new();

    public Dr1RaceMemoryTest()
    {
        U32(Image + 0xdc8760, App); U32(App + 160, World); U32(World, Image + 0xc86f98);
        U32(World + 5108, Manager); U32(World + 5136, Track);
        U32(Manager + 196, List); U32(Manager + 200, List + 4); U32(List, Entity);
        U32(Entity + 64, Vehicle); U32(Entity + 60, Registry); U32(Registry + 4, Components);
        U32(Image + 0xeb01a0, 6);
        U32(Image + 0xeb0258, 5); U32(Components + 20, Info); U32(Info, Image + 0xcf0b68);
        U32(Track + 240, Entries); U32(Track + 244, Entries + 4); U32(Entries, Entry);
        U32(Entry + 256, Entity); U32(Entry + 20, Origin); U32(Entry + 108, Shape); U32(Origin + 52, Shape);
        memory[Shape + 1] = 1;
        Float(Entry + 112, 256.5f); Float(Origin + 56, 10f); Float(Shape + 4, 5000f);
        U32(Track + 120, Routes); U32(Track + 128, 1); U32(Routes, Segment); Float(Segment + 120, 5000f);
        U32(Image + 0xdb2720, Key); U32(Track + 364, Key ^ 1);
        U32(Info + 8, Key ^ 2); U32(Info + 24, Key); U32(Info + 28, Key);
        Put(Image + 0xdb6550, BitConverter.GetBytes(TimeKey));
        Clock(48, 14000000); Clock(56, 2000000); Clock(112, 0);
        memory[Info + 1400 + 220] = 1;
        Clock(1400 + 16, 1000000);
    }

    [Fact]
    public void ComponentMustBeWithinRegisteredCountEvenWhenItsPointerIsReadable()
    {
        U32(Image + 0xeb0258, 4096);
        U32(Components + 4096 * 4, Info);
        U32(Image + 0xeb01a0, 4096);
        Assert.Null(Dr1RaceMemory.Read(Read, Image));
        U32(Image + 0xeb01a0, 4097);
        Assert.NotNull(Dr1RaceMemory.Read(Read, Image));
    }

    [Theory]
    [InlineData(1, 8, Dr2RaceState.Finished)]
    [InlineData(2, 8, Dr2RaceState.Disqualified)]
    [InlineData(3, 8, Dr2RaceState.Retired)]
    [InlineData(3, 4, Dr2RaceState.TerminalDamage)]
    public void ReadsNativePlayerResultAfterTheRouteUnloads(uint result, uint damage, Dr2RaceState expected)
    {
        U32(World + 5136, 0);
        U32(Entity + 580, result);
        U32(Vehicle + 66396, damage);
        Clock(112, 12000000);
        var snapshot = Dr1RaceMemory.Read(Read, Image);
        Assert.NotNull(snapshot);
        Assert.Equal(expected, snapshot.Value.State);
        if (expected == Dr2RaceState.Finished) Assert.Equal(12f, snapshot.Value.Timing.LastLapTime);
    }

    [Fact]
    public void ReadsLocalRouteAndSplitTimesOnAnActiveStage()
    {
        var snapshot = Dr1RaceMemory.Read(Read, Image);
        Assert.NotNull(snapshot);
        Assert.Equal(Dr2RaceState.Racing, snapshot.Value.State);
        var timing = snapshot.Value.Timing;
        Assert.Equal(246.5f, timing.LapDistance);
        Assert.Equal(5000f, timing.TrackLength);
        Assert.Equal(12f, timing.LapTime);
        Assert.Equal(14f, timing.Time);
        Assert.Equal(1f, timing.Sector1Time);
        Assert.Equal(0f, timing.Sector2Time);
        Assert.Equal(3f, timing.CarPos);
    }

    [Theory]
    [InlineData(false, false, 5, 10, 5)]
    [InlineData(false, true, 5, 10, -5)]
    [InlineData(false, true, 6500, 0, 5000)]
    [InlineData(true, true, 5, 10, 4995)]
    [InlineData(true, true, 5000, 0, 5000)]
    [InlineData(true, true, 10250, 0, 250)]
    public void CalculatesNativeForwardReverseAndLoopCoordinates(bool loop, bool forward, float now, float start, float expected)
    {
        memory[Shape] = (byte)(loop ? 1 : 0);
        memory[Shape + 1] = (byte)(forward ? 1 : 0);
        Float(Entry + 112, now);
        Float(Origin + 56, start);
        Assert.Equal(expected, Dr1RaceMemory.Read(Read, Image)!.Value.Timing.LapDistance);
    }

    [Fact]
    public void IgnoresOtherVehiclesAndInvalidCoordinates()
    {
        U32(Entry + 256, Entity + 4000);
        Assert.Null(Dr1RaceMemory.Read(Read, Image));
        U32(Entry + 256, Entity);
        U32(Origin + 52, Shape + 64);
        Assert.Null(Dr1RaceMemory.Read(Read, Image));
    }

    private void Clock(uint offset, ulong micros) => Put(Info + offset, BitConverter.GetBytes(TimeKey ^ micros));
    private void Float(uint address, float value) => Put(address, BitConverter.GetBytes(value));
    private void U32(uint address, uint value) => Put(address, BitConverter.GetBytes(value));

    private void Put(uint address, byte[] bytes)
    {
        foreach (var value in bytes) memory[address++] = value;
    }

    private byte[] Read(ulong address, int size)
    {
        var bytes = new byte[size];
        for (var i = 0; i < size; ++i) bytes[i] = memory.GetValueOrDefault(checked((uint)address + (uint)i));
        return bytes;
    }
}
