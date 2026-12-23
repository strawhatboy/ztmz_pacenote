using System;

namespace ZTMZ.PacenoteTool.Codemasters;

// Registration returns the previous count. Each registry allocates count * pointer size.
// RVAs from the supported builds, independent of the process load address.
internal static class DirtRegistry
{
    // drt.exe allocation at 0x273a82 (services) and 0x594e0c (components).
    internal const uint Dr1ServiceCount = 0xefb13c;
    internal const uint Dr1ComponentCount = 0xeb01a0;
    // dirtrally2.exe allocation at 0x51c24b (services) and 0x940c0b (components).
    internal const uint Dr2ServiceCount = 0x1f96110;
    internal const uint Dr2ComponentCount = 0x1f58478;

    internal static bool Contains(Func<ulong, int, byte[]> read, ulong imageBase, uint countRva, int slot)
        => slot >= 0 && slot < BitConverter.ToInt32(read(imageBase + countRva, 4));
}
