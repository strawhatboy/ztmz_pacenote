using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1PhaseMemoryTest
{
    private const uint Image = 0x10000000, Registry = 0x200000, Table = 0x210000,
        Cutscenes = 0x220000, Lights = 0x230000;
    private readonly Dictionary<ulong, byte[]> memory = new()
    {
        [Image + 0xefb13c] = BitConverter.GetBytes(21),
        [Image + 0xdc6038] = BitConverter.GetBytes(Registry), [Registry + 4] = BitConverter.GetBytes(Table),
        [Image + 0xdc5e98] = BitConverter.GetBytes(10), [Table + 40] = BitConverter.GetBytes(Cutscenes),
        [Image + 0xdc5e0c] = BitConverter.GetBytes(20), [Table + 80] = BitConverter.GetBytes(Lights)
    };
    private readonly byte[] sequence = new byte[0x3c0];

    public Dr1PhaseMemoryTest()
    {
        BitConverter.GetBytes(Image + 0xc73b60).CopyTo(sequence, 0);
        BitConverter.GetBytes(Image + 0xc73b00).CopyTo(sequence, 8);
        BitConverter.GetBytes(7).CopyTo(sequence, 120);
        for (int i = 0; i < 7; i++)
            BitConverter.GetBytes(i == 0 ? 0 : i == 6 ? 2 : 1).CopyTo(sequence, 224 + 104 * i);
        memory[Cutscenes + 4889] = [0];
    }

    private byte[] Read(ulong address, int count) => address >= Lights && address < Lights + (uint)sequence.Length
        ? sequence.AsSpan((int)(address - Lights), count).ToArray()
        : memory.TryGetValue(address, out var value) ? value : throw new IOException();

    [Fact]
    public void OutOfRangeLightServiceDoesNotSuppressPause()
    {
        memory[Image + 0xefb13c] = BitConverter.GetBytes(20);
        var sample = Dr1PhaseMemory.Read(Read, Image);
        Assert.False(sample.Paused);
        Assert.Null(sample.StartLightPhase);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(6)]
    public void ReadsNativeCountdownAndPauseSeparately(int index)
    {
        BitConverter.GetBytes(index).CopyTo(sequence, 16);
        Assert.Equal(((bool?)false, (int?)index), Dr1PhaseMemory.Read(Read, Image));
        memory[Cutscenes + 4889] = [1];
        Assert.Equal(((bool?)true, (int?)index), Dr1PhaseMemory.Read(Read, Image));
        BitConverter.GetBytes(0).CopyTo(sequence, 8);
        Assert.Equal(((bool?)true, (int?)null), Dr1PhaseMemory.Read(Read, Image));
    }

    [Fact]
    public void RejectsAReplacedServiceTable()
    {
        int reads = 0;
        byte[] Replace(ulong address, int count) => address == Registry + 4 && ++reads == 2
            ? BitConverter.GetBytes(0U) : Read(address, count);
        Assert.Equal(default, Dr1PhaseMemory.Read(Replace, Image));
    }
}
