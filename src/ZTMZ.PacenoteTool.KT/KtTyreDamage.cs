using System.Buffers.Binary;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal readonly record struct KtTyreDamage(string Location, float Leak, byte Burst)
{
    internal int Severity => Burst == 1 ? 4 : Leak > 0 ? 3 : 0;

    // Native tyre selectors in WRC7, WRC9 and Generations all use this order.
    // It also matches the core's SYSTEM_PUNCTURE sound indices.
    private static readonly string[] Locations =
        [CarDamageIds.FrontLeft, CarDamageIds.FrontRight, CarDamageIds.RearLeft, CarDamageIds.RearRight];

    internal static IReadOnlyList<KtTyreDamage> Read(Func<ulong, int, byte[]> read, ulong vehicle, ulong offset)
    {
        // Four per-wheel leak rates followed by independent burst flags.
        // A repair clears both fields for the affected corner.
        const int flags = 4 * sizeof(float);
        const int size = flags + 4;
        try
        {
            var address = checked(vehicle + offset);
            var data = read(address, size);
            if (data.Length != size) return [];
            var tyres = new List<KtTyreDamage>(4);
            for (var i = 0; i < Locations.Length; i++)
            {
                var leak = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(i * sizeof(float)));
                var burst = data[flags + i];
                if (float.IsFinite(leak) && leak >= 0 && burst <= 1)
                    tyres.Add(new(Locations[i], leak, burst));
            }
            return tyres;
        }
        catch (IOException) { return []; }
        catch (OverflowException) { return []; }
    }

    internal static void AppendComponents(IReadOnlyList<KtTyreDamage>? tyres, string source,
        List<CarDamageComponentSnapshot> components, List<CarDamageRawComponentSnapshot> raw)
    {
        if (tyres is null) return;
        foreach (var tyre in tyres)
        {
            var id = CarDamageIds.ComponentId(CarDamageIds.Tyre, tyre.Location);
            var active = tyre.Severity > 0;
            components.Add(new(id, CarDamageIds.Tyre, tyre.Location, true, active, tyre.Severity, active ? 1 : 0));
            raw.Add(new(id, source, id, true, active, tyre.Severity, null, tyre.Leak, tyre.Burst,
                [tyre.Leak], [tyre.Burst], string.Empty));
        }
    }

    internal static void AppendEvents(CarDamageSnapshot before, CarDamageSnapshot current, List<CarDamageEvent> events)
    {
        foreach (var tyre in current.Components)
        {
            // Only a known healthy -> damaged transition is a new incident.
            if (tyre.Kind != CarDamageIds.Tyre || !tyre.IsAvailable || !tyre.IsActive) continue;
            var index = Array.IndexOf(Locations, tyre.Location);
            if (index >= 0 && before.Components.Any(c => c.Id == tyre.Id && c.IsAvailable && !c.IsActive))
                events.Add(new() { DamageType = CarDamage.Wheel, Parameters = new() { [CarDamageConstants.WHEELINDEX] = index } });
        }
    }
}
