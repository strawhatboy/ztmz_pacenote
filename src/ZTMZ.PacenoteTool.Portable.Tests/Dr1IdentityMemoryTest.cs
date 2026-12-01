using System.Text;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1IdentityMemoryTest
{
    private const uint Image = 0x400000, Vehicle = 0x1a000000, Entity = 0x20000000,
        Model = 0x21000000, Location = 0x22000000, Route = 0x23000000;
    private readonly Dictionary<ulong, byte[]> fields = new();

    public Dr1IdentityMemoryTest()
    {
        fields[Image + 0xd8a050] = Words(Location, 0, Route);
        fields[Location] = Token("hafren_rally_01");
        fields[Route] = Token("route_3");
        fields[Vehicle + 1484] = Words(Entity);
        fields[Entity + 64] = Words(Vehicle, Model);
        fields[Model] = Encoding.ASCII.GetBytes("cme\0");
    }

    [Theory]
    [InlineData("route_3", "UK_ Powys_ Pant Mawr Reverse")]
    [InlineData("route_4", "UK_ Powys_ Bidno Moorland")]
    public void ResolvesNamedRouteAndVehicleWithoutLengthOrRpm(string route, string name)
    {
        fields[Route] = Token(route);
        Assert.Equal(new Dr1Identity(name, "Ford Escort Mk II", "1970s"),
            Dr1IdentityMemory.Read(Read, Image, Vehicle));
    }

    [Theory]
    [InlineData("route_2", "MC_ Monte Carlo_ Gordolon – Courte montee")]
    [InlineData("route_3", "MC_ Monte Carlo_ Col de Turini – Descente")]
    public void DistinguishesBoth5175MetreMonteCarloStages(string route, string expected)
    {
        fields[Location] = Token("col_de_turini_rally_01");
        fields[Route] = Token(route);
        Assert.Equal(expected, Dr1IdentityMemory.Read(Read, Image, Vehicle).TrackName);
    }

    [Fact]
    public void CarRemainsAvailableWhenRouteIsUnloaded()
    {
        fields.Remove(Route);
        Assert.Equal(new Dr1Identity(null, "Ford Escort Mk II", "1970s"),
            Dr1IdentityMemory.Read(Read, Image, Vehicle));
    }

    [Fact]
    public void RejectsChangingVehicleAndPreservesRoute()
    {
        byte[] ReadDuringReplacement(ulong address, int count)
        {
            var value = Read(address, count);
            if (address == Model) fields[Entity + 64] = Words(Vehicle + 256, Model);
            return value;
        }
        Assert.Equal(new Dr1Identity("UK_ Powys_ Pant Mawr Reverse", null, null),
            Dr1IdentityMemory.Read(ReadDuringReplacement, Image, Vehicle));
    }

    private byte[] Read(ulong address, int size) =>
        fields.TryGetValue(address, out var bytes) && bytes.Length == size ? bytes : throw new IOException();

    private static byte[] Words(params uint[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] Token(string value) => Encoding.ASCII.GetBytes(value.PadRight(32, '\0'));
}
