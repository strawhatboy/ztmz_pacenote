using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsDamageMemoryTests
{
    private sealed class Memory
    {
        internal const ulong Image = 0x140000000, Participant = 0x10000, Vehicle = 0x20000,
            Owner = 0x40000, Head = 0x50000, Node = 0x60000, Part = 0x70000, Name = 0x80000, Manager = 0x90000, Race = 0xa0000, Timer = 0xb0000;
        private readonly Dictionary<ulong, byte> bytes = new();
        internal void Put(ulong a, byte[] b) { for (var i = 0; i < b.Length; i++) bytes[a + (ulong)i] = b[i]; }
        internal void Pointer(ulong a, ulong v) => Put(a, BitConverter.GetBytes(v));
        internal void Float(ulong a, float v) => Put(a, BitConverter.GetBytes(v));
        internal byte[] Read(ulong a, int n) => Enumerable.Range(0, n).Select(i => bytes.TryGetValue(a + (ulong)i, out var b) ? b : throw new IOException("Unavailable")).ToArray();
        internal Memory()
        {
            Pointer(Image + 0x1c61660, Manager); Pointer(Manager + 0x48, Race); Pointer(Image + 0x1d61938, Race);
            Put(Manager + 0x12d0, BitConverter.GetBytes(7)); Put(Manager + 0x12e0, BitConverter.GetBytes(0)); Put(Manager + 0x1380, [1]);
            // Player 1 is active; slot 0 is intentionally absent.
            Pointer(Race + 0x4f0, Timer); Put(Timer + 0x9f, [0]); Pointer(Timer + 0xa0, Participant);
            Pointer(Participant + 0x38, Timer); Pointer(Participant + 0x70, Vehicle);
            Pointer(Vehicle, Image + 0x1744518); Pointer(Vehicle + 0x80, Participant);
            Pointer(Participant + 0x9b0, Owner); Pointer(Owner, Image + 0x1747968); Pointer(Owner + 0x40, Vehicle); Pointer(Owner + 0xf8, Participant);
            Pointer(Owner + 0xd0, Head); Pointer(Owner + 0xd8, 1); Pointer(Head + 8, Node);
            Put(Node, new byte[48]); Pointer(Node, Head); Pointer(Node + 16, Head); Pointer(Node + 32, Name); Pointer(Node + 40, Part);
            Pointer(Part, Name); Float(Part + 8, 100); Float(Part + 12, 35); Float(Part + 16, .7f); Float(Part + 20, .3f);
            Put(Name, new byte[64]); Put(Name, Encoding.ASCII.GetBytes("Engine"));
        }
        internal CarDamageSnapshot? Damage(Func<ulong, int, byte[]>? read = null) => WrcGenerationsSessionMemory.ReadDamage(read ?? Read, Image, Timer);
    }

    private const ulong Leaks = Memory.Vehicle + 0x1b8c;
    private const ulong Bursts = Memory.Vehicle + 0x1b9c;

    [Theory]
    [InlineData(0, "front-left", "system_puncture_front_left")]
    [InlineData(1, "front-right", "system_puncture_front_right")]
    [InlineData(2, "rear-left", "system_puncture_rear_left")]
    [InlineData(3, "rear-right", "system_puncture_rear_right")]
    public void PunctureAndBurstUseTheSameCornerAndOnlyWarnOnceUntilRepair(int index, string corner, string token)
    {
        var m = new Memory();
        m.Put(Leaks, new byte[20]);
        var healthy = m.Damage()!;
        Assert.True(healthy.Groups.Single(g => g.Id == CarDamageIds.Tyre).IsComplete);
        Assert.Equal(4, healthy.Components.Count(c => c.Kind == CarDamageIds.Tyre && c.IsAvailable && !c.IsActive));
        m.Float(Leaks + (ulong)index * 4, .00001f);
        var puncture = m.Damage()!;
        var tyre = Assert.Single(puncture.Components, c => c.Kind == CarDamageIds.Tyre && c.IsActive);
        Assert.Equal(corner, tyre.Location);
        Assert.Equal(3, tyre.Severity);
        Assert.Equal(3, puncture.Groups.Single(g => g.Id == corner).Severity);
        m.Put(Bursts + (ulong)index, [1]);
        var burst = m.Damage()!;
        Assert.Equal(4, burst.Components.Single(c => c.Id == tyre.Id).Severity);
        m.Put(Leaks, new byte[20]);
        var repaired = m.Damage()!;
        Assert.Equal(0, repaired.Components.Single(c => c.Id == tyre.Id).Severity);
        m.Put(Bursts + (ulong)index, [1]);
        var directBurst = m.Damage()!;

        var events = new KtMechanicalDamageEvents();
        var time = 10f;
        IReadOnlyList<CarDamageEvent> Update(CarDamageSnapshot? damage) =>
            events.Update(damage, "race", time += .05f, GameState.Racing, false);
        void AssertCall(CarDamageSnapshot damage)
        {
            var e = Assert.Single(Update(damage));
            Assert.Equal(CarDamage.Wheel, e.DamageType);
            Assert.True(CarDamageSystemSoundResolver.TryResolve(e, out var sound));
            Assert.Equal(token, sound.Token);
        }
        Assert.Empty(Update(healthy));
        AssertCall(puncture);
        Assert.Empty(Update(puncture));
        Assert.Empty(Update(burst));
        Assert.Empty(Update(repaired));
        AssertCall(directBurst);
        Assert.Empty(Update(null));
        Assert.Empty(Update(puncture));
        Assert.Empty(Update(repaired));
        Assert.Empty(Update(KtMechanicalDamage.Create([], "wrcg")));
        Assert.Empty(Update(puncture));
    }

    [Fact]
    public void DashboardSeparatesPunctureBurstAndInvalidTyreData()
    {
        var m = new Memory();
        m.Put(Leaks, new byte[20]);
        m.Float(Leaks, .001f);
        m.Put(Bursts + 1, [1]);
        m.Float(Leaks + 8, float.NaN);
        m.Put(Bursts + 3, [2]);
        var damage = m.Damage()!;
        Assert.Equal(3, damage.Dashboard.FrontLeftTyreSeverity);
        Assert.Equal(4, damage.Dashboard.FrontRightTyreSeverity);
        Assert.False(damage.Dashboard.FrontLeftWheelAvailable);
        Assert.False(damage.Dashboard.RearLeftTyreAvailable);
        Assert.False(damage.Dashboard.RearRightTyreAvailable);
        Assert.False(damage.Groups.Single(g => g.Id == CarDamageIds.Tyre).IsComplete);
        Assert.Contains(damage.Components, c => c.Kind == CarDamageIds.Engine);
        m.Float(Leaks, -1);
        Assert.False(m.Damage()!.Dashboard.FrontLeftTyreAvailable);
        var truncated = m.Damage((a, n) => a == Leaks ? new byte[n - 1] : m.Read(a, n));
        Assert.Equal(CarDamageIds.Engine, Assert.Single(truncated!.Components).Kind);
    }

    [Fact]
    public void TyresUseTheVerifiedVehicleIndependentlyOfTheWearTable()
    {
        var m = new Memory();
        m.Put(Leaks, new byte[20]);
        m.Pointer(Memory.Participant + 0x9b0, 0);
        Assert.True(m.Damage()!.Dashboard.RearRightTyreAvailable);
        var reads = 0;
        Assert.Null(m.Damage((a, n) => a == Memory.Participant + 0x70 && ++reads == 2
            ? BitConverter.GetBytes(0UL) : m.Read(a, n)));
    }

    [Fact]
    public void VerifiedTableUsesNativeThresholdsAndCapsAtFullDamage()
    {
        var m = new Memory(); var part = Assert.Single(m.Damage()!.Components);
        Assert.Equal(CarDamageIds.Engine, part.Kind); Assert.Equal(.35f, part.Magnitude); Assert.Equal(1, part.Severity);
        m.Float(Memory.Part + 12, 120);
        Assert.Equal(1, Assert.Single(m.Damage()!.Components).Magnitude);
    }

    [Theory]
    [InlineData("cycle")] [InlineData("count")] [InlineData("count-mismatch")]
    [InlineData("owner")] [InlineData("reciprocal")] [InlineData("vtable")]
    [InlineData("name")] [InlineData("unterminated")] [InlineData("nan")]
    [InlineData("negative")] [InlineData("threshold")] [InlineData("maximum")]
    public void InvalidTablesAreBoundedAndUnavailable(string fault)
    {
        var m = new Memory();
        switch (fault)
        {
            case "cycle": m.Pointer(Memory.Node, Memory.Node); break;
            case "count": m.Pointer(Memory.Owner + 0xd8, 65); break;
            case "count-mismatch": m.Pointer(Memory.Owner + 0xd8, 2); break;
            case "owner": m.Pointer(Memory.Owner + 0x40, 0); break;
            case "reciprocal": m.Pointer(Memory.Vehicle + 0x80, 0); break;
            case "vtable": m.Pointer(Memory.Owner, 0); break;
            case "name": m.Pointer(Memory.Node + 32, 0); break;
            case "unterminated": m.Put(Memory.Name, Enumerable.Repeat((byte)'A', 64).ToArray()); break;
            case "nan": m.Float(Memory.Part + 12, float.NaN); break;
            case "negative": m.Float(Memory.Part + 12, -1); break;
            case "threshold": m.Float(Memory.Part + 16, float.PositiveInfinity); break;
            case "maximum": m.Float(Memory.Part + 8, 0); break;
        }
        var reads = 0;
        byte[] Read(ulong a, int n) { Assert.True(++reads < 100); return m.Read(a, n); }
        Assert.Null(m.Damage(Read));
    }

    [Theory]
    [InlineData(0x9b0, true)] [InlineData(0xd0, false)] [InlineData(0xd8, false)]
    [InlineData(0xf8, false)]
    public void ChangedOwnershipOrTableDuringReadIsDiscarded(int offset, bool participant)
    {
        var m = new Memory(); var reads = 0;
        var address = (participant ? Memory.Participant : Memory.Owner) + (ulong)offset;
        byte[] Read(ulong a, int n) => a == address && ++reads == 2 ? BitConverter.GetBytes(0UL) : m.Read(a, n);
        Assert.Null(m.Damage(Read));
    }

    [Fact]
    public void StaleTimerIsRejectedEvenIfCurrentCarIsValid()
    {
        var m = new Memory();
        Assert.Null(WrcGenerationsSessionMemory.ReadDamage(m.Read, Memory.Image, Memory.Timer + 8));
        m.Put(Memory.Timer + 0x9f, [1]); Assert.Null(m.Damage());
    }

    [Theory]
    [InlineData(0x1380)] [InlineData(0x12d0)] [InlineData(0x12e0)]
    public void ChangingPlayerSelectionDuringReadIsRejected(int offset)
    {
        var m = new Memory(); var reads = 0;
        byte[] Read(ulong a, int n)
        {
            var b = m.Read(a, n);
            if (a == Memory.Manager + (ulong)offset && ++reads == 2) b[0]++;
            return b;
        }
        Assert.Null(m.Damage(Read));
    }

    [Fact]
    public void UnreadableOptionalDamageIsUnavailable()
    {
        var m = new Memory();
        Assert.Null(m.Damage((_, _) => throw new IOException("Stage unloading")));
    }
}
