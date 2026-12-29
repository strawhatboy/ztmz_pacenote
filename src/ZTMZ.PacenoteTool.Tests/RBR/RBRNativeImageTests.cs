using System.Reflection.PortableExecutable;
using Xunit;
using ZTMZ.PacenoteTool.RBR;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ZTMZ.PacenoteTool.Tests.RBR;

public sealed class RBRNativeImageTests
{
    private const int Page = 4096, Size = 4 * Page, Coff = 0x84, Optional = Coff + 20;
    private const int Text = Optional + 224, Constants = Text + 40, Data = Constants + 40;
    private const uint Base = 0x50000000;
    private const string Game = "RichardBurnsRally_SSE.exe";
    private const SectionCharacteristics Read = SectionCharacteristics.MemRead;

    // Only a synthetic header page is available to the reader.
    private static byte[] Header(bool dll)
    {
        var bytes = new byte[Page];
        "MZ"u8.CopyTo(bytes);
        WriteInt32LittleEndian(bytes.AsSpan(60), Coff - 4);
        "PE\0\0"u8.CopyTo(bytes.AsSpan(Coff - 4));
        WriteUInt16LittleEndian(bytes.AsSpan(Coff), (ushort)Machine.I386);
        WriteUInt16LittleEndian(bytes.AsSpan(Coff + 2), 3);
        WriteUInt16LittleEndian(bytes.AsSpan(Coff + 16), 224);
        var flags = Characteristics.ExecutableImage;
        if (dll) flags |= Characteristics.Dll;
        WriteUInt16LittleEndian(bytes.AsSpan(Coff + 18), (ushort)flags);
        WriteUInt16LittleEndian(bytes.AsSpan(Optional), (ushort)PEMagic.PE32);
        WriteUInt32LittleEndian(bytes.AsSpan(Optional + 28), Base);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 32), Page);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 36), Page);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 56), Size);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 60), Page);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 92), 16);

        void Section(int offset, ReadOnlySpan<byte> name, int start, SectionCharacteristics access)
        {
            var section = bytes.AsSpan(offset, 40);
            name.CopyTo(section);
            WriteInt32LittleEndian(section[8..], Page);
            WriteInt32LittleEndian(section[12..], start);
            WriteUInt32LittleEndian(section[36..], (uint)access);
        }
        Section(Text, ".text"u8, Page, Read | SectionCharacteristics.MemExecute);
        Section(Constants, ".rdata"u8, 2 * Page, Read);
        Section(Data, ".data"u8, 3 * Page, Read | SectionCharacteristics.MemWrite);
        return bytes;
    }

    private static RBRNativeImage? Inspect(byte[] bytes, bool rsf = true, string? name = null) =>
        RBRNativeImage.Inspect(name ?? (rsf ? RBRNativeImage.RsfName : Game), Base, Size, rsf,
            (address, count) => address == Base && count == Page ? bytes : null);

    [Theory]
    [InlineData(false, Game)]
    [InlineData(false, "richardburnsrally.exe")]
    [InlineData(true, "Rallysimfans.HU.DLL")]
    public void CompatibleBuildsKeepTheirLoadedRanges(bool rsf, string name)
    {
        var bytes = Header(rsf);
        var first = Inspect(bytes, rsf, name);
        Assert.NotNull(first);
        Assert.Equal(new RBRImageRange(Base + Page, Page), first.Code);
        Assert.Equal(new RBRImageRange(Base + 2 * Page, Page), first.ReadOnlyData);
        Assert.True(first.Data.Contains(Base + Size - 4));
        Assert.False(first.Data.Contains(Base + Size - 3));
        WriteInt32LittleEndian(bytes.AsSpan(Coff + 4), 123456); // Different build timestamp and checksum.
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 64), 789);
        Assert.Equal(first, Inspect(bytes, rsf, name));
    }

    [Fact]
    public void RejectsWrongNamesImageKindsAndArchitectures()
    {
        Assert.Null(Inspect(Header(false), false, "RSFLauncher.exe"));
        Assert.Null(Inspect(Header(true), true, "PaceNote.dll"));
        Assert.Null(Inspect(Header(false), true));
        Assert.Null(Inspect(Header(true), false));
        var bytes = Header(true);
        WriteUInt16LittleEndian(bytes.AsSpan(Coff), (ushort)Machine.Amd64);
        Assert.Null(Inspect(bytes));
    }

    [Fact]
    public void RejectsUnreadableMalformedOrOutOfBoundsImages()
    {
        Assert.Null(RBRNativeImage.Inspect(Game, Base, Size, false, (_, _) => null));
        Assert.Null(RBRNativeImage.Inspect(Game, uint.MaxValue - Page, Size, false, (_, _) => throw new InvalidOperationException()));
        Assert.Null(Inspect(Header(true)[..^1]));
        Assert.Null(Inspect(new byte[Page]));
        var bytes = Header(true);
        WriteInt32LittleEndian(bytes.AsSpan(Optional + 56), Size + Page);
        Assert.Null(Inspect(bytes));
    }

    [Theory]
    [InlineData(Text + 36, (uint)Read)]
    [InlineData(Constants + 36, (uint)(Read | SectionCharacteristics.MemWrite))]
    [InlineData(Data + 36, (uint)Read)]
    [InlineData(Data + 8, 0u)]
    [InlineData(Data + 8, 0x7fffffffu)]
    [InlineData(Data + 12, 0u)]
    [InlineData(Data + 12, (uint)Size)]
    public void RejectsInvalidSectionPermissionsOrBounds(int offset, uint value)
    {
        var bytes = Header(true);
        WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        Assert.Null(Inspect(bytes));
    }
}
