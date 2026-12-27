using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;
using System.Text;

namespace ZTMZ.PacenoteTool.KT;

/// <summary>Compatibility with the interfaces used by the KT readers. Storefront packaging is irrelevant.</summary>
internal sealed record KtGameImage(string Path, bool LiveAudio, bool Telemetry)
{
    // Same fixed interface and complete entry requirements as the shipped native bridges.
    // An export at a different address is NOT sufficient: these bridges cannot relocate it.
    internal const string Wrc7Audio = "?FModPlaySound@AudioDriverFModStudio@Audio@PlayAll@@IEAAKPEAUBaseSound@23@PEAVVector3@Math@3@PEBUSoundPlayDesc@23@_N3K@Z";
    internal const string Wrc9Audio = "?FModPlaySound@AudioDriverFModStudio@Audio@PlayAll@@IEAAIPEAUBaseSound@23@PEAVVector3@Math@3@PEBUSoundPlayDesc@23@_N3I@Z";
    internal const int Wrc7Driver = 0x5385d0, Wrc9Driver = 0xadcd30;
    internal static ReadOnlySpan<byte> Wrc7Entry => [0x4c,0x8b,0xdc,0x55,0x56,0x48,0x8d,0x6c,0x24,0x88,0x48,0x81,0xec,0x78,0x01,0,0];
    internal static ReadOnlySpan<byte> Wrc9Entry => [0x48,0x8b,0xc4,0x55,0x57,0x48,0x8d,0xa8,0x58,0xff,0xff,0xff,0x48,0x81,0xec,0x98,0x01,0,0];

    internal const int Wrc9Profile = 0x64e710, GenerationsSession = 0x837130;
    internal static ReadOnlySpan<byte> Wrc9Getter => [0x0f,0xb6,0xc2,0x0f,0xb6,0x94,0x08,0x30,0x11,0,0];
    internal static ReadOnlySpan<byte> GenerationsGetter => [0x48,0x8b,0x81,0x50,0x0d,0,0,0xc3];

    [SupportedOSPlatform("windows")]
    internal static KtGameImage Inspect(Process process, KtProtonGame game) =>
        Inspect(process.MainModule?.FileName ?? throw new IOException("Game executable unavailable"), game);

    internal static KtGameImage Inspect(string path, KtProtonGame game)
    {
        using var file = File.OpenRead(path);
        return Inspect(file, path, game);
    }

    internal static KtGameImage Inspect(Stream file, string path, KtProtonGame game)
    {
        if (!System.IO.Path.GetFileName(path).Equals(game.Id + ".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected KT game executable.");
        try
        {
            var image = new Image(file);
            if (game == KtProtonGame.Wrc7)
                return new(path, image.MatchesExport(Wrc7Audio, Wrc7Driver, Wrc7Entry),
                    image.HasSessionLayout(0x1091b80, 0xdb1b60));
            if (game == KtProtonGame.Wrc9)
                return new(path, image.MatchesExport(Wrc9Audio, Wrc9Driver, Wrc9Entry),
                    image.MatchesCode(Wrc9Profile, Wrc9Getter) && image.HasSessionLayout(0x1a4e820, 0x13f3398));
            // Generations checks its FMOD interface independently of the game's executable.
            return new(path, false, image.MatchesCode(GenerationsSession, GenerationsGetter));
        }
        catch (BadImageFormatException error)
        {
            throw new InvalidDataException("Invalid KT game image.", error);
        }
    }

    // Only read the requested ranges. PE section names and file offsets differ between stores.
    private sealed class Image
    {
        private readonly Stream file;
        private readonly PEHeaders headers;
        private readonly PEHeader pe;

        public Image(Stream file)
        {
            this.file = file;
            headers = new PEHeaders(file);
            if (headers.CoffHeader.Machine != Machine.Amd64 || headers.IsDll ||
                headers.PEHeader is not { Magic: PEMagic.PE32Plus } header || headers.CorHeader != null)
                throw new InvalidDataException("Expected a native x64 KT game.");
            pe = header;
        }

        private bool Locate(int rva, int count, out SectionHeader section, out int delta)
        {
            section = default;
            delta = 0;
            if (rva <= 0 || count <= 0 || (long)rva + count > pe.SizeOfImage) return false;
            var index = headers.GetContainingSectionIndex(rva);
            if (index < 0) return false;
            section = headers.SectionHeaders[index];
            delta = rva - section.VirtualAddress;
            return delta >= 0 && (long)delta + count <= section.VirtualSize &&
                section.SectionCharacteristics.HasFlag(SectionCharacteristics.MemRead);
        }

        private bool TryRead(int rva, Span<byte> data, bool code = false)
        {
            if (!Locate(rva, data.Length, out var section, out var delta) ||
                (long)delta + data.Length > section.SizeOfRawData ||
                (code && !section.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))) return false;
            var offset = (long)section.PointerToRawData + delta;
            if (offset < pe.SizeOfHeaders || offset + data.Length > file.Length) return false;
            file.Position = offset;
            file.ReadExactly(data);
            return true;
        }

        // Check storage for the single-player manager and the expected read-only type table.
        // Each actual sample still has to prove type, participant ownership and validity.
        public bool HasSessionLayout(int manager, int table)
        {
            if (!Locate(manager, 8, out var slot, out _) || !slot.SectionCharacteristics.HasFlag(SectionCharacteristics.MemWrite) ||
                !Locate(table, 8, out var type, out _) || type.SectionCharacteristics.HasFlag(SectionCharacteristics.MemWrite)) return false;
            Span<byte> address = stackalloc byte[8];
            if (!TryRead(table, address)) return false;
            var first = BinaryPrimitives.ReadUInt64LittleEndian(address);
            return first >= pe.ImageBase && first - pe.ImageBase <= int.MaxValue &&
                Locate((int)(first - pe.ImageBase), 1, out var method, out _) &&
                method.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute);
        }

        public bool MatchesCode(int rva, ReadOnlySpan<byte> expected)
        {
            Span<byte> actual = stackalloc byte[expected.Length];
            return TryRead(rva, actual, code: true) && actual.SequenceEqual(expected);
        }

        public bool MatchesExport(string name, int entry, ReadOnlySpan<byte> expected)
        {
            var directory = pe.ExportTableDirectory;
            Span<byte> table = stackalloc byte[40];
            if (directory.Size < table.Length || !TryRead(directory.RelativeVirtualAddress, table) ||
                (entry >= directory.RelativeVirtualAddress && (long)entry < (long)directory.RelativeVirtualAddress + directory.Size) ||
                !MatchesCode(entry, expected)) return false;
            var count = BinaryPrimitives.ReadInt32LittleEndian(table[20..]);
            var names = BinaryPrimitives.ReadInt32LittleEndian(table[24..]);
            var functionsRva = BinaryPrimitives.ReadInt32LittleEndian(table[28..]);
            var namesRva = BinaryPrimitives.ReadInt32LittleEndian(table[32..]);
            var ordinalsRva = BinaryPrimitives.ReadInt32LittleEndian(table[36..]);
            if (count <= 0 || names <= 0 || !ValidArray(functionsRva, count, 4) ||
                !ValidArray(namesRva, names, 4) || !ValidArray(ordinalsRva, names, 2)) return false;

            // PE export names are sorted. Compare the complete decorated name, including its terminator.
            var wanted = Encoding.ASCII.GetBytes(name + "\0");
            Span<byte> candidate = stackalloc byte[wanted.Length];
            Span<byte> value = stackalloc byte[4];
            int low = 0, high = names;
            while (low < high)
            {
                var index = low + (high - low) / 2;
                if (!TryRead(namesRva + index * 4, value) ||
                    !TryRead(BinaryPrimitives.ReadInt32LittleEndian(value), candidate)) return false;
                var cmp = candidate.SequenceCompareTo(wanted);
                if (cmp < 0) low = index + 1;
                else if (cmp > 0) high = index;
                else
                {
                    if (!TryRead(ordinalsRva + index * 2, value[..2])) return false;
                    var ordinal = BinaryPrimitives.ReadUInt16LittleEndian(value);
                    return ordinal < count && TryRead(functionsRva + ordinal * 4, value) &&
                        BinaryPrimitives.ReadInt32LittleEndian(value) == entry;
                }
            }
            return false;

            bool ValidArray(int start, int length, int stride) =>
                start > 0 && (long)start + (long)length * stride <= pe.SizeOfImage;
        }
    }
}
