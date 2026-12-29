using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace ZTMZ.PacenoteTool.RBR;

internal sealed record RBRLoadedPacenote(int MapId, string Title, string FilePath);

// RSF owns the displayed "Pacenote: ..." title. See Docs/RBRLoadedPacenoteTitle.md.
// Read on roadbook load, never scan the heap or consume the last log message.
internal sealed class RBRLoadedPacenoteReader(uint imageBase, RBRNativeImage rsf, Func<uint, int, byte[]?> read)
{
    // Relative to RSF's map ID. A rebuild can relocate the whole group and
    // string type without changing the actual layout of the selection.
    private const int PathOffset = 0x468, ReadyOffset = 0x521, TableOffset = 0x6a4, TableSize = 92;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    public static RBRLoadedPacenoteReader? Create(Process process, IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        var read = RBRNativeImage.Reader(handle);
        if (RBRNativeImage.Game(process, read, 0x1660804) is not { } game ||
            RBRNativeImage.Rsf(process, read) is not { } plugin) return null;
        return new(game.Base, plugin, read);
    }

    private uint? FindSelection(int mapId)
    {
        // Only the plugin's bounded data section, once per roadbook. Don't
        // follow any string pointers until there is exactly one candidate.
        if (rsf.Data.Size is < TableOffset + TableSize or > 2 * 1024 * 1024) return null;
        var data = Bytes(rsf.Data.Start, rsf.Data.Size);
        uint? match = null;
        for (int i = 0; i <= data.Length - TableOffset - TableSize; i += 4)
        {
            if (BitConverter.ToInt32(data, i) != mapId || data[i + ReadyOffset] != 1) continue;
            var headers = data.AsSpan(i + PathOffset, 32);
            var type = BitConverter.ToUInt32(headers);
            if (!rsf.ReadOnlyData.Contains(type) || type != BitConverter.ToUInt32(headers[16..]) ||
                !ValidString(headers[..16]) || !ValidString(headers[16..])) continue;
            if (match != null) return null;
            match = checked(rsf.Data.Start + (uint)i);
        }
        return match;
    }

    public RBRLoadedPacenote? Read(int expectedMapId)
    {
        try
        {
            uint Game(uint va) => UInt(checked(imageBase + (va - RBRNativeImage.GameBase)));
            var app = Game(0x7eac48);
            if (app < 0x10000 || expectedMapId < 0) return null;
            var state = Bytes(checked(app + 0x724), 8);
            // Titles may remain after leaving a stage; never accept them in menus/loading.
            if (BitConverter.ToInt32(state, 0) != 0 || BitConverter.ToInt32(state, 4) is not (1 or 2 or 8 or 16)) return null;
            if (Game(0x1660804) != expectedMapId) return null;
            if (RBRPacenoteTable.ReadHeader(imageBase, read) is not { } notes) return null;
            if (FindSelection(expectedMapId) is not { } selection) return null;
            var headers = Bytes(selection + PathOffset, 32);
            var type = BitConverter.ToUInt32(headers);
            if (!rsf.ReadOnlyData.Contains(type) || type != BitConverter.ToUInt32(headers, 16) ||
                !rsf.Code.Contains(UInt(type), 1)) return null;
            var key = Bytes(selection + TableOffset, TableSize);
            var pathBytes = ReadString(headers.AsSpan(0, 16));
            var titleBytes = ReadString(headers.AsSpan(16, 16));
            var path = Decode(pathBytes, key);
            var title = Decode(titleBytes, key);
            if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) || path.Any(char.IsControl)
                || !Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".ini", StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileNameWithoutExtension(path).Equals(title, StringComparison.OrdinalIgnoreCase)) return null;

            // Reject visible stage/selection changes and in-place string replacement during the read.
            if (app != Game(0x7eac48) || !state.AsSpan().SequenceEqual(Bytes(checked(app + 0x724), 8))
                || Game(0x1660804) != expectedMapId || UInt(selection) != expectedMapId
                || RBRPacenoteTable.ReadHeader(imageBase, read) != notes
                || Bytes(selection + ReadyOffset, 1)[0] != 1
                || !headers.AsSpan().SequenceEqual(Bytes(selection + PathOffset, 32))
                || !key.AsSpan().SequenceEqual(Bytes(selection + TableOffset, TableSize))
                || !pathBytes.AsSpan().SequenceEqual(ReadString(headers.AsSpan(0, 16)))
                || !titleBytes.AsSpan().SequenceEqual(ReadString(headers.AsSpan(16, 16)))) return null;
            return new(expectedMapId, title, path);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    private static bool ValidString(ReadOnlySpan<byte> header)
    {
        var capacity = BitConverter.ToUInt32(header[8..]);
        var length = BitConverter.ToUInt32(header[12..]);
        return length is > 0 and <= 4096 && capacity >= length && capacity <= 65536 &&
            BitConverter.ToUInt32(header[4..]) >= 0x10000;
    }

    private byte[] ReadString(ReadOnlySpan<byte> header)
    {
        if (!ValidString(header)) throw new InvalidDataException();
        return Bytes(BitConverter.ToUInt32(header[4..]), (int)BitConverter.ToUInt32(header[12..]));
    }

    private static string Decode(byte[] data, byte[] key)
    {
        var plain = new byte[data.Length];
        for (var i = 0; i < data.Length; i++) plain[i] = (byte)(data[i] ^ key[i % key.Length]);
        return Utf8.GetString(plain);
    }

    private byte[] Bytes(uint address, int size)
    {
        if (address < 0x10000 || (ulong)address + (uint)size > 0x100000000UL) throw new InvalidDataException();
        var bytes = read(address, size);
        if (bytes == null || bytes.Length != size) throw new InvalidDataException();
        return bytes;
    }
    private uint UInt(uint address) => BitConverter.ToUInt32(Bytes(address, 4));
}
