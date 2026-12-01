using System;
using System.Numerics;

namespace ZTMZ.PacenoteTool.Codemasters;

internal static class Dr2MotionMemory
{
    internal static DirtRawData Read(byte[] physics, byte[] acceleration)
    {
        float F(int offset) => BitConverter.ToSingle(physics, offset);
        Vector3 V(int offset) => new(F(offset), F(offset + 4), F(offset + 8));
        var right = V(0x2f0);
        var forward = V(0x310);
        var velocity = V(0x200);
        var accel = new Vector3(BitConverter.ToSingle(acceleration), BitConverter.ToSingle(acceleration, 4), BitConverter.ToSingle(acceleration, 8));
        var gear = BitConverter.ToInt32(physics, 0x1448);
        var ratios = BitConverter.ToUInt64(physics, 0x4d8);
        (float Travel, float Velocity, float Speed, float BrakeTemp) Wheel(int index)
        {
            int start = 0x1480 + index * 0x420;
            return (F(start + 0x84) * 1000, F(start + 0x80) * 1000,
                F(start + 0x104) * F(start + 0x68) * 3.6f, F(start + 0x13c) - 273.15f);
        }
        var data = new DirtRawData
        {
            Speed = F(0x2508) * 3.6f, PosX = F(0x2d0), PosY = F(0x2d4), PosZ = F(0x2d8),
            SpeedX = velocity.X, SpeedY = velocity.Y, SpeedZ = velocity.Z,
            RollX = right.X, RollY = right.Y, RollZ = right.Z, PitchX = forward.X, PitchY = forward.Y, PitchZ = forward.Z,
            G_lat = Vector3.Dot(right, accel) * 0.10193679f, G_long = Vector3.Dot(forward, accel) * 0.10193679f,
            Gear = gear == 10 ? -1 : gear, MaxGears = ratios is >= 2 and <= 16 ? ratios - 1 : 0,
            Steering = F(0x380), Throttle = F(0x388), Brake = F(0x134c), Clutch = F(0x39c),
            RPM = F(0x13d8) * 10, IdleRPM = Dr2VehicleMemory.Decode(physics, 0x6d0, 0xb05c6c43) * 10,
            MaxRPM = Dr2VehicleMemory.Decode(physics, 0x6d4, 0x6fa85a41) * 10
        };
        (data.SuspensionRearLeft, data.SuspensionSpeedRearLeft, data.SpeedRearLeft, data.BrakeTempRearLeft) = Wheel(0);
        (data.SuspensionRearRight, data.SuspensionSpeedRearRight, data.SpeedRearRight, data.BrakeTempRearRight) = Wheel(1);
        (data.SuspensionFrontLeft, data.SuspensionSpeedFrontLeft, data.SpeedFrontLeft, data.BrakeTempFrontLeft) = Wheel(2);
        (data.SuspensionFrontRight, data.SuspensionSpeedFrontRight, data.SpeedFrontRight, data.BrakeTempFrontRight) = Wheel(3);
        return data;
    }
}
