using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace ZTMZ.PacenoteTool.RBR;

internal readonly record struct RBRImageRange(uint Start, int Size)
{
    public bool Contains(uint address, int length = 4) =>
        length > 0 && address >= Start && (long)address + length <= (long)Start + Size;
}

// Inspect the loaded images. Repackaging or updating resources can change the
// files on disk without affecting the fields used by any of the three readers.
internal sealed record RBRNativeImage(uint Base, RBRImageRange Code, RBRImageRange ReadOnlyData, RBRImageRange Data)
{
    internal const string RsfName = "RallySimFans.hu.dll";
    internal const uint GameBase = 0x400000;

    public static RBRNativeImage? Game(Process process, Func<uint, int, byte[]?> read, uint lastGlobal)
    {
        if (process.MainModule is not { } module || Inspect(module, false, read) is not { } game) return null;
        // All globals used by the optional readers lie in the game's writable data.
        const uint first = 0x7eaba8;
        return game.Base <= uint.MaxValue - (first - GameBase) &&
            game.Data.Contains(game.Base + (first - GameBase), checked((int)(lastGlobal - first) + 4))
            ? game : null;
    }

    public static RBRNativeImage? Rsf(Process process, Func<uint, int, byte[]?> read)
    {
        var module = process.Modules.Cast<ProcessModule>().FirstOrDefault(m =>
            string.Equals(m.ModuleName, RsfName, StringComparison.OrdinalIgnoreCase));
        return module == null ? null : Inspect(module, true, read);
    }

    private static RBRNativeImage? Inspect(ProcessModule module, bool rsf, Func<uint, int, byte[]?> read) =>
        Inspect(module.ModuleName, (ulong)(nuint)module.BaseAddress, module.ModuleMemorySize, rsf, read);

    internal static RBRNativeImage? Inspect(string? name, ulong address, int size, bool rsf, Func<uint, int, byte[]?> read)
    {
        if (rsf ? !string.Equals(name, RsfName, StringComparison.OrdinalIgnoreCase)
                : !RBRGameInstallPathResolver.IsGameExecutable(name)) return null;
        const int headerSize = 4096;
        if (address is < 0x10000 or > uint.MaxValue || size < headerSize ||
            address + (uint)size > (1UL << 32) || read((uint)address, headerSize) is not { Length: headerSize } bytes)
            return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var headers = new PEHeaders(stream, headerSize, isLoadedImage: true);
            if (headers.CoffHeader.Machine != Machine.I386 || headers.IsDll != rsf ||
                headers.PEHeader is not { Magic: PEMagic.PE32 } pe || pe.SizeOfImage != size) return null;

            RBRImageRange Section(string sectionName, SectionCharacteristics permissions)
            {
                const SectionCharacteristics mask = SectionCharacteristics.MemRead |
                    SectionCharacteristics.MemWrite | SectionCharacteristics.MemExecute;
                foreach (var section in headers.SectionHeaders)
                {
                    if (section.Name == sectionName && (section.SectionCharacteristics & mask) == permissions &&
                        section.VirtualAddress >= headerSize && section.VirtualSize > 0 &&
                        section.VirtualAddress <= size - section.VirtualSize)
                        return new((uint)address + (uint)section.VirtualAddress, section.VirtualSize);
                }
                return default;
            }

            const SectionCharacteristics readable = SectionCharacteristics.MemRead;
            var code = Section(".text", readable | SectionCharacteristics.MemExecute);
            var constants = Section(".rdata", readable);
            var data = Section(".data", readable | SectionCharacteristics.MemWrite);
            if (data.Size == 0 || code.Size == 0 || (rsf && constants.Size == 0)) return null;
            return new((uint)address, code, constants, data);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    public static Func<uint, int, byte[]?> Reader(IntPtr handle) => (address, size) =>
    {
        var buffer = new byte[size];
        return ReadProcessMemory(handle, (nint)address, buffer, (nuint)size, out var count)
            && count == (nuint)size ? buffer : null;
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr process, nint address, [Out] byte[] buffer, nuint size, out nuint count);
}
