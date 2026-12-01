using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Codemasters;

internal readonly record struct Dr1Identity(string? TrackName, string? CarName, string? CarClass);

internal static class Dr1IdentityMemory
{
    internal static readonly IReadOnlyDictionary<string, string> Routes =
        JsonSerializer.Deserialize(StringHelper.ReadContentFromResource(typeof(DirtRally).Assembly, "route_names_dr1.json"),
            DirtLookupJsonContext.Default.RouteNames) ?? throw new InvalidDataException("Missing DR1 route names.");
    private static readonly Dictionary<string, string[]> Cars =
        JsonSerializer.Deserialize(StringHelper.ReadContentFromResource(typeof(DirtRally).Assembly, "car_codes_dr1.json"),
            DirtLookupJsonContext.Default.CarCodes) ?? throw new InvalidDataException("Missing DR1 car codes.");

    public static Dr1Identity Read(Func<ulong, int, byte[]> read, ulong imageBase, ulong vehicleAddress)
    {
        string? track = null;
        string[]? car = null;
        try { track = ReadTrack(read, imageBase); }
        catch (IOException) { /* The route can unload while the vehicle still exists. */ }
        try { car = ReadCar(read, vehicleAddress); }
        catch (IOException) { /* The next frame retries the model after a vehicle change. */ }
        return new(track, car?[0], car?[1]);
    }

    private static string? ReadTrack(Func<ulong, int, byte[]> read, ulong imageBase)
    {
        // The scene loader passes file_string, folder_string and route_string from
        // track_model to 0x760440, which retains the three pointers in its singleton.
        var address = imageBase + 0xd8a050;
        var names = read(address, 12);
        var model = ReadToken(read, BitConverter.ToUInt32(names, 0));
        var route = ReadToken(read, BitConverter.ToUInt32(names, 8));
        if (model != null && route != null && names.AsSpan().SequenceEqual(read(address, 12)) &&
            Routes.TryGetValue(model + "_" + route, out var name))
            return name.Replace(',', '_');
        return null;
    }

    private static string[]? ReadCar(Func<ulong, int, byte[]> read, ulong vehicle)
    {
        // The vehicle constructor (0x9852f0) copies the model code to the model
        // object and links the entity and physics vehicle in both directions.
        if (vehicle == 0) return null;
        uint Pointer(ulong address) => BitConverter.ToUInt32(read(address, 4));
        ulong entity = Pointer(vehicle + 1484);
        if (entity == 0) return null;
        var links = read(entity + 64, 8);
        var model = BitConverter.ToUInt32(links, 4);
        if (BitConverter.ToUInt32(links) != vehicle || model == 0) return null;
        var code = read(model, 4);
        if (code[3] != 0 || !links.AsSpan().SequenceEqual(read(entity + 64, 8)) ||
            Pointer(vehicle + 1484) != entity) return null;
        return Cars.GetValueOrDefault(Encoding.ASCII.GetString(code, 0, 3).ToLowerInvariant());
    }

    private static string? ReadToken(Func<ulong, int, byte[]> read, ulong address)
    {
        if (address < 0x10000) return null;
        var bytes = read(address, 32);
        var length = Array.IndexOf(bytes, (byte)0);
        if (length < 1) return null;
        foreach (var c in bytes.AsSpan(0, length))
            if (!char.IsAsciiLetterOrDigit((char)c) && c != '_') return null;
        return Encoding.ASCII.GetString(bytes, 0, length).ToLowerInvariant();
    }
}
