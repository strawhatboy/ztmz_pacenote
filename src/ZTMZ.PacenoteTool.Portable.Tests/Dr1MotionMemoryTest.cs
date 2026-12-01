using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr1MotionMemoryTest
{
    private const int Vehicle = 0x10000, Owner = 0x20000, Body = 0x30000;
    private readonly byte[] memory = new byte[Body + 0x400];
    private readonly Dr1MotionMemory reader = new();

    public Dr1MotionMemoryTest()
    {
        Int(Vehicle + 0x1448, Owner);
        Int(Owner + 12, Body);
        Float(Body + 0x180, 1);
        Float(Body + 0x1a8, 1);
    }

    [Fact]
    public void ReadsMotionWithNativeCornerOrderAndEngineTable()
    {
        Float(Body + 0x1b4, 45);
        Float(Body + 0x1d0, 5);
        Float(Vehicle + 0x54d0, .25f);
        Float(Vehicle + 0x4bd0, .75f);
        Float(Vehicle + 0x5338, .5f);
        Float(Vehicle + 0x4bec, 1);
        Float(Vehicle + 0x4be0, .625f);
        Int(Vehicle + 0x55fc, 6);
        Int(Vehicle + 0x55e4, 2);
        Int(Vehicle + 0x5464, 3);
        Float(Vehicle + 0x5364 + 3 * 4, 150);
        Float(Vehicle + 0x5364 + 47 * 4, 800);
        Float(Vehicle + 0x5544, 900);
        for (int i = 0; i < 4; i++)
        {
            int offset = Vehicle + 0x400 * i;
            Float(offset + 0x5690, .005f * (1 + i));
            Float(offset + 0x5668, .001f * i);
            Float(offset + 0x5764, 10f * i);
            Float(offset + 0x5730, .5f);
            Float(offset + 0x57a4, 273.15f + 12 * i);
        }
        var raw = new DirtRawData { Time = 2 };
        Assert.True(reader.TryRead(Read, Vehicle, ref raw));
        Assert.Equal((18f, 45f, -1f, 1f), (raw.Speed, raw.PosY, raw.RollX, raw.PitchZ));
        Assert.Equal((.25f, -.75f, .5f, 1f), (raw.Throttle, raw.Steering, raw.Brake, raw.Clutch));
        Assert.Equal(.625f, reader.HandBrake);
        Assert.Equal((2f, 6f, 1500f, 8000f, 8800f), (raw.Gear, raw.MaxGears, raw.IdleRPM, raw.MaxRPM, raw.RPM));
        Assert.Equal(5f, raw.SuspensionRearLeft, 2);
        Assert.Equal(1f, raw.SuspensionSpeedRearRight, 2);
        Assert.Equal(36f, raw.SpeedFrontLeft, 2);
        Assert.Equal(36f, raw.BrakeTempFrontRight, 2);
    }

    [Fact]
    public void AccelerationUsesGameTimeAndDiscardsRepositionsAndOwnershipChanges()
    {
        var raw = new DirtRawData { Time = 2 };
        Assert.True(reader.TryRead(Read, Vehicle, ref raw));
        Float(Body + 0x1d8, 4.905f);
        raw.Time = 2.5f;
        Assert.True(reader.TryRead(Read, Vehicle, ref raw));
        Assert.Equal(1f, raw.G_long, 3);
        Assert.True(reader.TryRead(Read, Vehicle, ref raw));
        Assert.Equal(1f, raw.G_long, 3);
        Float(Body + 0x1b0, 200);
        Float(Body + 0x1d8, 0);
        raw.Time = 3;
        Assert.True(reader.TryRead(Read, Vehicle, ref raw));
        Assert.Equal(0f, raw.G_long);

        byte[] Replaced(ulong address, int count)
        {
            if (address == Body + 0x180) Int(Owner + 12, 0);
            return Read(address, count);
        }
        Assert.False(reader.TryRead(Replaced, Vehicle, ref raw));
    }

    private void Int(int address, int value) => BitConverter.GetBytes(value).CopyTo(memory, address);
    private void Float(int address, float value) => BitConverter.GetBytes(value).CopyTo(memory, address);
    private byte[] Read(ulong address, int count) => memory.AsSpan((int)address, count).ToArray();
}
