using System.Reflection.PortableExecutable;
using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.KT;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class KtGameImageTests
{
    [Fact]
    public void InvalidImagesAndUnexpectedGameNamesAreRejected()
    {
        var game = KtProtonGame.Wrc9;
        Assert.Throws<InvalidDataException>(() => KtGameImage.Inspect(new MemoryStream(new byte[80]), "WRC9.exe", game));
        var fixture = new Image(game);
        Assert.Throws<InvalidDataException>(() => fixture.Inspect("WRC7.exe"));
        Assert.Throws<InvalidDataException>(() => fixture.Inspect("WRC9.exe.bak"));
        WriteUInt16LittleEndian(fixture.Bytes.AsSpan(Image.Coff), (ushort)Machine.Arm64);
        Assert.Throws<InvalidDataException>(() => fixture.Inspect());
        WriteUInt16LittleEndian(fixture.Bytes.AsSpan(Image.Coff), (ushort)Machine.Amd64);
        WriteUInt16LittleEndian(fixture.Bytes.AsSpan(Image.Coff + 18), (ushort)Characteristics.Dll);
        Assert.Throws<InvalidDataException>(() => fixture.Inspect());
    }

    [Theory]
    [InlineData("wrc7")]
    [InlineData("wrc9")]
    [InlineData("wrcg")]
    public void PackagingChangesLeaveCompatibleFeaturesAvailable(string id)
    {
        var fixture = new Image(KtProtonGame.FromId(id));
        var initial = fixture.Inspect();
        Assert.Equal(id != "wrcg", initial.LiveAudio);
        Assert.True(initial.Telemetry);
        fixture.Bytes[Image.Coff + 4] ^= 1; // COFF timestamp
        fixture.Bytes[^1] ^= 1; // Unreferenced package data
        Assert.Equal(initial, fixture.Inspect());
    }

    [Theory]
    [InlineData("wrc7")]
    [InlineData("wrc9")]
    public void DriverAndSessionChecksAreIndependent(string id)
    {
        var fixture = new Image(KtProtonGame.FromId(id));
        fixture.At(fixture.ManagerTable)[..8].Clear();
        var audioOnly = fixture.Inspect();
        Assert.True(audioOnly.LiveAudio);
        Assert.False(audioOnly.Telemetry);

        fixture = new Image(KtProtonGame.FromId(id));
        fixture.At(fixture.Driver)[0] ^= 1;
        var telemetryOnly = fixture.Inspect();
        Assert.False(telemetryOnly.LiveAudio);
        Assert.True(telemetryOnly.Telemetry);
    }

    [Fact]
    public void Wrc9RequiresExactExportNameAddressAndOrdinal()
    {
        var image = new Image(KtProtonGame.Wrc9);
        image.At(Image.Name)[KtGameImage.Wrc9Audio.Length] = (byte)'x';
        Assert.False(image.Inspect().LiveAudio);
        image.At(Image.Name)[KtGameImage.Wrc9Audio.Length] = 0;
        WriteInt32LittleEndian(image.At(Image.Functions), image.Driver + 1);
        Assert.False(image.Inspect().LiveAudio);
        WriteInt32LittleEndian(image.At(Image.Functions), image.Driver);
        WriteUInt16LittleEndian(image.At(Image.Ordinals), 1);
        Assert.False(image.Inspect().LiveAudio);
    }

    [Theory]
    [InlineData("wrc9", KtGameImage.Wrc9Profile)]
    [InlineData("wrcg", KtGameImage.GenerationsSession)]
    public void RejectsMismatchedTelemetryGetter(string id, int getter)
    {
        var fixture = new Image(KtProtonGame.FromId(id));
        fixture.At(getter)[0] ^= 1;
        var result = fixture.Inspect();
        Assert.False(result.Telemetry);
        Assert.Equal(id == "wrc9", result.LiveAudio);
    }

    // Sparse in-memory data for PEHeaders. No entry point, imports or runnable functions.
    private sealed class Image
    {
        public const int Coff = 0x84;
        private const int Optional = Coff + 20, Page = 4096, Exports = Page;
        public const int Functions = Exports + 40, Ordinals = Exports + 48, Name = Exports + 64;
        private const ulong ImageBase = 0x140000000;
        private readonly KtProtonGame game;
        private readonly Dictionary<int, int> pages = new();
        public readonly byte[] Bytes = new byte[Page * 7];
        public readonly int Driver, ManagerTable;

        public Image(KtProtonGame game)
        {
            this.game = game;
            "MZ"u8.CopyTo(Bytes);
            WriteInt32LittleEndian(Bytes.AsSpan(60), Coff - 4);
            "PE\0\0"u8.CopyTo(Bytes.AsSpan(Coff - 4));
            WriteUInt16LittleEndian(Bytes.AsSpan(Coff), (ushort)Machine.Amd64);
            WriteUInt16LittleEndian(Bytes.AsSpan(Coff + 16), 240);
            WriteUInt16LittleEndian(Bytes.AsSpan(Coff + 18), (ushort)Characteristics.ExecutableImage);
            WriteUInt16LittleEndian(Bytes.AsSpan(Optional), (ushort)PEMagic.PE32Plus);
            WriteUInt64LittleEndian(Bytes.AsSpan(Optional + 24), ImageBase);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 32), Page);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 36), Page);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 56), 0x2000000);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 60), Page);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 108), 16);
            if (game == KtProtonGame.Generations)
            {
                AddPage(KtGameImage.GenerationsSession, SectionCharacteristics.MemExecute);
                KtGameImage.GenerationsGetter.CopyTo(At(KtGameImage.GenerationsSession));
                return;
            }

            var seven = game == KtProtonGame.Wrc7;
            Driver = seven ? KtGameImage.Wrc7Driver : KtGameImage.Wrc9Driver;
            ManagerTable = seven ? 0xdb1b60 : 0x13f3398;
            AddPage(Exports, 0);
            if (!seven)
            {
                AddPage(KtGameImage.Wrc9Profile, SectionCharacteristics.MemExecute);
                KtGameImage.Wrc9Getter.CopyTo(At(KtGameImage.Wrc9Profile));
            }
            AddPage(Driver, SectionCharacteristics.MemExecute);
            AddPage(ManagerTable, 0);
            AddPage(seven ? 0x1091b80 : 0x1a4e820, SectionCharacteristics.MemWrite);
            WriteUInt64LittleEndian(At(ManagerTable), ImageBase + (ulong)Driver);
            (seven ? KtGameImage.Wrc7Entry : KtGameImage.Wrc9Entry).CopyTo(At(Driver));
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 112), Exports);
            WriteInt32LittleEndian(Bytes.AsSpan(Optional + 116), Page);
            // One named export with ordinal index zero.
            WriteInt32LittleEndian(At(Exports + 20), 1);
            WriteInt32LittleEndian(At(Exports + 24), 1);
            WriteInt32LittleEndian(At(Exports + 28), Functions);
            WriteInt32LittleEndian(At(Exports + 32), Functions + 4);
            WriteInt32LittleEndian(At(Exports + 36), Ordinals);
            WriteInt32LittleEndian(At(Functions), Driver);
            WriteInt32LittleEndian(At(Functions + 4), Name);
            Encoding.ASCII.GetBytes(seven ? KtGameImage.Wrc7Audio : KtGameImage.Wrc9Audio).CopyTo(At(Name));
        }

        private void AddPage(int address, SectionCharacteristics flags)
        {
            var start = address / Page * Page;
            var raw = (pages.Count + 1) * Page;
            var section = Bytes.AsSpan(Optional + 240 + pages.Count * 40);
            WriteInt32LittleEndian(section[8..], Page);
            WriteInt32LittleEndian(section[12..], start);
            WriteInt32LittleEndian(section[16..], Page);
            WriteInt32LittleEndian(section[20..], raw);
            WriteUInt32LittleEndian(section[36..], (uint)(SectionCharacteristics.MemRead | flags));
            pages.Add(start, raw);
            WriteUInt16LittleEndian(Bytes.AsSpan(Coff + 2), (ushort)pages.Count);
        }

        public Span<byte> At(int address) => Bytes.AsSpan(pages[address / Page * Page] + address % Page);
        public KtGameImage Inspect(string? name = null) =>
            KtGameImage.Inspect(new MemoryStream(Bytes, writable: false), name ?? game.Executable + ".exe", game);
    }
}
