using System;
using System.Diagnostics;
using System.IO;

namespace ZTMZ.PacenoteTool.RBR;

// Private native layout, verified against the executable and live RSF captures.
// RSF mode names and its stale saved result floats are deliberately not used.
internal readonly record struct RBRNativeResultSnapshot(
    uint RaceData, int MapId, int RawState, int Transition, int Mode, int PluginStage,
    bool OwnsMenu, int? CurrentPage, int? UnderlyingPage, int RaceFinished,
    int FinishLinePassed, float Countdown, float RaceTime)
{
    public bool Started => RawState == 1 && Transition == 0 && Mode == 1 && PluginStage == 1
        && RaceFinished == 0 && float.IsFinite(Countdown) && Countdown <= 0
        && float.IsFinite(RaceTime) && RaceTime >= 0;

    public bool Failed => RawState is 9 or 6 && Transition is 0 or 2
        && Mode == 1 && PluginStage == 1 && OwnsMenu
        && CurrentPage == 18 && UnderlyingPage == 18
        && RaceFinished == 1 && FinishLinePassed == 0;
}

internal sealed class RBRNativeResultReader(uint imageBase, Func<uint, int, byte[]?> read)
{
    public static RBRNativeResultReader? Create(Process process, IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        var read = RBRNativeImage.Reader(handle);
        var game = RBRNativeImage.Game(process, read, 0x1660804);
        return game == null ? null : new(game.Base, read);
    }

    public RBRNativeResultSnapshot? Read()
    {
        try
        {
            uint Global(uint va) => UInt(checked(imageBase + (va - RBRNativeImage.GameBase)));
            var app = Global(0x7eac48);
            var race = Global(0x165fc68);
            var flow = Global(0x165fa90);
            var menu = Global(0x165fc48);
            var owner = Global(0x7eac44);
            var map = Global(0x1660804);
            // Check roots before adding offsets. A low pointer can otherwise
            // produce a readable address inside an unrelated allocation.
            if (app < 0x10000 || race < 0x10000 || flow < 0x10000 || menu < 0x10000 || map > int.MaxValue)
                return null;
            var state = Bytes(checked(app + 0x724), 8);
            var transition = BitConverter.ToInt32(state, 0);
            var rawState = BitConverter.ToInt32(state, 4);
            if (transition < 0 || !Enum.IsDefined((RBRGameState)rawState)) return null;
            var mode = UInt(flow);
            var pluginOwner = UInt(checked(flow + 0xc98));
            if (pluginOwner < 0x10000) return null;
            var plugin = UInt(checked(pluginOwner + 0x1785c));
            var pages = Bytes(menu, 0xcc); // current/underlying page and failure-page slot
            var data = Bytes(race, 0x2c8);
            var raceTime = BitConverter.ToSingle(data, 0x140);
            var raceFinished = BitConverter.ToInt32(data, 0x144);
            var countdown = BitConverter.ToSingle(data, 0x244);
            var finishLinePassed = BitConverter.ToInt32(data, 0x2c4);
            if (!float.IsFinite(raceTime) || raceTime < 0 || !float.IsFinite(countdown) ||
                raceFinished is not (0 or 1) || finishLinePassed is not (0 or 1)) return null;
            var failurePage = BitConverter.ToUInt32(pages, 0xc8);
            int? Page(int offset) => failurePage >= 0x10000 && BitConverter.ToUInt32(pages, offset) == failurePage ? 18 : null;

            // Reject observed tearing. This is not an atomic read or a result-generation counter.
            if (app != Global(0x7eac48) || race != Global(0x165fc68) || flow != Global(0x165fa90)
                || menu != Global(0x165fc48) || owner != Global(0x7eac44) || map != Global(0x1660804)
                || mode != UInt(flow) || pluginOwner != UInt(checked(flow + 0xc98))
                || plugin != UInt(checked(pluginOwner + 0x1785c))
                || !state.AsSpan().SequenceEqual(Bytes(checked(app + 0x724), 8))
                || !pages.AsSpan(8, 8).SequenceEqual(Bytes(checked(menu + 8), 8))
                || failurePage != UInt(checked(menu + 0xc8))
                || raceFinished != UInt(checked(race + 0x144))
                || finishLinePassed != UInt(checked(race + 0x2c4))) return null;

            return new(race, (int)map, rawState, transition, (int)mode, (int)plugin, owner == menu,
                Page(8), Page(12), raceFinished, finishLinePassed, countdown, raceTime);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException)
        {
            return null; // No fabricated zero result when memory is unavailable.
        }
    }

    private byte[] Bytes(uint address, int size)
    {
        if (address < 0x10000 || (ulong)address + (uint)size > 0x100000000UL)
            throw new InvalidDataException();
        var bytes = read(address, size);
        if (bytes == null || bytes.Length != size) throw new InvalidDataException();
        return bytes;
    }

    private uint UInt(uint address) => BitConverter.ToUInt32(Bytes(address, 4));
}
