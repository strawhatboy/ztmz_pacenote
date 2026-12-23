using System;
using System.IO;

namespace ZTMZ.PacenoteTool.Codemasters;

internal static class Dr1PhaseMemory
{
    internal static (bool? Paused, int? StartLightPhase) Read(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        // The global game-service registry is used by StateResetStartLights (0x52a060).
        ulong root = imageBase + 0xdc6038;
        ulong Ptr(ulong address) => BitConverter.ToUInt32(read(address, 4));
        try
        {
            var registry = Ptr(root);
            if (registry == 0) return default;
            var table = Ptr(registry + 4);
            if (table == 0) return default;
            int? ReadService(uint slotRva, Func<ulong, int?> decode)
            {
                try
                {
                    var slot = BitConverter.ToInt32(read(imageBase + slotRva, 4));
                    if (!DirtRegistry.Contains(read, imageBase, DirtRegistry.Dr1ServiceCount, slot)) return null;
                    var cell = table + 4UL * (ulong)slot;
                    if (cell > uint.MaxValue - 3) return null;
                    var service = Ptr(cell);
                    if (service == 0) return null;
                    var value = decode(service);
                    return Ptr(cell) == service ? value : null;
                }
                catch (IOException) { return null; }
            }
            // The pause state's enter and exit methods (0x5233b0, 0x532b50)
            // set and clear this CutsceneManager flag. The game registry
            // binds the same instance at its CutsceneManager slot (0x675820).
            int? pause = ReadService(0xdc5e98, service => read(service + 4889, 1)[0]);
            int? phase = ReadService(0xdc5e0c, service =>
            {
                var data = read(service, 0x3c0);
                if (BitConverter.ToUInt32(data) != imageBase + 0xc73b60 ||
                    BitConverter.ToUInt32(data, 8) != imageBase + 0xc73b00) return null;
                int index = BitConverter.ToInt32(data, 16);
                int count = BitConverter.ToInt32(data, 120);
                if (count is < 2 or > 8 || index < 0 || index >= count ||
                    Ptr(service + 16) != (uint)index || Ptr(service + 120) != (uint)count) return null;
                // Native HUD 0x7056d0 displays count - index - 1 for numbered
                // lights. Normalize to the reader's wait / 5..1 / GO phases.
                int kind = BitConverter.ToInt32(data, 224 + index * 104);
                int remaining = count - index - 1;
                return kind switch
                {
                    0 => 0,
                    1 when remaining is >= 1 and <= 5 => 6 - remaining,
                    2 when remaining == 0 => 6,
                    _ => null
                };
            });
            if (Ptr(root) != registry || Ptr(registry + 4) != table) return default;
            return (pause is 0 or 1 ? pause == 1 : null, phase);
        }
        catch (IOException) { return default; }
    }
}
