using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

public sealed class KtTyreDamageTests
{
    [Theory]
    [InlineData(7, 0, "front-left", "system_puncture_front_left")]
    [InlineData(7, 1, "front-right", "system_puncture_front_right")]
    [InlineData(7, 2, "rear-left", "system_puncture_rear_left")]
    [InlineData(7, 3, "rear-right", "system_puncture_rear_right")]
    [InlineData(9, 0, "front-left", "system_puncture_front_left")]
    [InlineData(9, 1, "front-right", "system_puncture_front_right")]
    [InlineData(9, 2, "rear-left", "system_puncture_rear_left")]
    [InlineData(9, 3, "rear-right", "system_puncture_rear_right")]
    public void NativeTyresWorkWithoutTheMechanicalTable(int game, int index, string corner, string token)
    {
        const ulong vehicle = 0x20000;
        var bytes = new byte[20];
        byte[] Read(ulong address, int size) =>
            address == vehicle + (game == 7 ? 0xf14UL : 0x151cUL) && size == bytes.Length
                ? bytes : throw new IOException("No mechanical table");
        CarDamageSnapshot Sample() => (game == 7
            ? Wrc7Damage.Read(Read, 0, 0x10000, vehicle)
            : Wrc9Damage.Read(Read, 0, 0x10000, vehicle))!;

        var seven = new Wrc7DamageEvents();
        var nine = new Wrc9DamageEvents();
        var time = 1000;
        IReadOnlyList<CarDamageEvent> Frame(CarDamageSnapshot damage, bool restart = false)
        {
            time += 50;
            var data = new GameData { CarDamage = damage };
            return game == 7
                ? seven.Update(new("a", "track", "car", "class", time) { Telemetry = data }, GameState.Racing, restart)
                : nine.Update(new("a", "track", "car", "class", time) { Telemetry = data }, GameState.Racing, restart);
        }
        void AssertCall(CarDamageSnapshot damage)
        {
            var e = Assert.Single(Frame(damage));
            Assert.Equal(CarDamage.Wheel, e.DamageType);
            Assert.True(CarDamageSystemSoundResolver.TryResolve(e, out var sound));
            Assert.Equal(token, sound.Token);
        }
        var healthy = Sample();
        Assert.True(healthy.Groups.Single(g => g.Id == CarDamageIds.Tyre).IsComplete);
        Assert.Empty(Frame(healthy));
        BitConverter.GetBytes(.0001f).CopyTo(bytes, 4 * index);
        var puncture = Sample();
        var tyre = Assert.Single(puncture.Components, c => c.IsActive);
        Assert.Equal(corner, tyre.Location);
        Assert.Equal(3, tyre.Severity);
        AssertCall(puncture);
        Assert.Empty(Frame(puncture));
        bytes[16 + index] = 1;
        Assert.Empty(Frame(Sample()));
        Array.Clear(bytes);
        Assert.Empty(Frame(Sample()));
        bytes[16 + index] = 1;
        var burst = Sample();
        Assert.Equal(4, burst.Groups.Single(g => g.Id == corner).Severity);
        AssertCall(burst);
        Assert.Empty(Frame(healthy));
        Assert.Empty(Frame(puncture, restart: true));
        Assert.Empty(Frame(healthy));
        bytes[16 + index] = 2;
        var invalid = Sample();
        Assert.Equal(3, invalid.Components.Count);
        Assert.Empty(Frame(invalid));
        Assert.Empty(Frame(burst));
    }
}
