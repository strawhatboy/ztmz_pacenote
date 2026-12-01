using System;
using System.IO;
using System.Numerics;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class Dr1MotionMemory
{
    private ulong lastBody;
    private float lastTime;
    private Vector3 lastPosition, lastVelocity, acceleration;
    internal float? HandBrake { get; private set; }

    internal void Reset()
    {
        lastBody = 0;
        acceleration = default;
        HandBrake = null;
    }

    // DR1's native motion getters are at 0x84a5e0, 0x82dfb0 and 0x82e0c0
    // in the supported executable (IDA image base 0x400000).
    internal bool TryRead(Func<ulong, int, byte[]> read, ulong vehicleAddress, ref DirtRawData raw)
    {
        try
        {
            uint Pointer(ulong address) => BitConverter.ToUInt32(read(address, 4));
            var owner = vehicleAddress == 0 ? 0 : Pointer(vehicleAddress + 0x1448);
            var body = owner == 0 ? 0 : Pointer((ulong)owner + 12);
            if (body == 0) { Reset(); return false; }
            const int start = 0x4bd0;
            var dynamics = read(vehicleAddress + start, 0x63a8 - start);
            var transform = read((ulong)body + 0x180, 0x60);
            if (Pointer(vehicleAddress + 0x1448) != owner || Pointer((ulong)owner + 12) != body)
            {
                Reset();
                return false;
            }

            float F(int offset) => BitConverter.ToSingle(dynamics, offset - start);
            int I(int offset) => BitConverter.ToInt32(dynamics, offset - start);
            Vector3 V(int offset) => new(BitConverter.ToSingle(transform, offset),
                BitConverter.ToSingle(transform, offset + 4), BitConverter.ToSingle(transform, offset + 8));
            var right = V(0);
            var forward = V(0x20);
            var position = V(0x30);
            var velocity = V(0x50);
            var speed = velocity.Length();
            if (!float.IsFinite(speed) || !float.IsFinite(position.LengthSquared()))
            {
                Reset();
                return false;
            }

            // The game differences world velocity and suppresses acceleration across
            // a reposition in its motion update (0x6770f0). Use the native session clock.
            var dt = raw.Time - lastTime;
            if (lastBody != body || dt < 0 || dt > 1) acceleration = default;
            else if (dt > 0)
            {
                float maxTravel = 2 * dt * Math.Max(speed, lastVelocity.Length());
                acceleration = Vector3.Distance(position, lastPosition) > maxTravel
                    ? Vector3.Zero : (velocity - lastVelocity) / dt;
            }
            if (lastBody != body || dt != 0)
            {
                lastBody = body;
                lastTime = raw.Time;
                lastVelocity = velocity;
                lastPosition = position;
            }

            (raw.PosX, raw.PosY, raw.PosZ) = (position.X, position.Y, position.Z);
            (raw.SpeedX, raw.SpeedY, raw.SpeedZ) = (velocity.X, velocity.Y, velocity.Z);
            (raw.RollX, raw.RollY, raw.RollZ) = (-right.X, -right.Y, -right.Z);
            (raw.PitchX, raw.PitchY, raw.PitchZ) = (forward.X, forward.Y, forward.Z);
            raw.Speed = speed * 3.6f;
            raw.G_lat = Vector3.Dot(right, acceleration) * 0.10193679f;
            raw.G_long = Vector3.Dot(forward, acceleration) * 0.10193679f;
            raw.Throttle = F(0x54d0);
            raw.Steering = -F(0x4bd0);
            raw.Brake = F(0x5338);
            raw.Clutch = F(0x4bec);
            // Game audio selects handbrake_on/off from this control (0xaa9c10).
            var handBrake = F(0x4be0);
            HandBrake = handBrake is >= 0 and <= 1 ? handBrake : null;
            raw.Gear = I(0x55e4);
            raw.MaxGears = I(0x55fc);
            var selector = I(0x5464);
            var limit = F(0x5364 + 4 * ((-27 * selector) & 63));
            raw.MaxRPM = limit * 10;
            raw.IdleRPM = F(0x5364 + 4 * (selector & 63)) * 10;
            raw.RPM = Math.Min(F(0x5544), 1.1f * limit) * 10;

            (float Travel, float Velocity, float Speed, float BrakeTemp) Wheel(int index)
            {
                int offset = index * 0x400;
                return (F(0x5690 + offset) * 1000, F(0x5668 + offset) * 1000,
                    F(0x5764 + offset) * F(0x5730 + offset) * 3.6f, F(0x57a4 + offset) - 273.15f);
            }
            (raw.SuspensionRearLeft, raw.SuspensionSpeedRearLeft, raw.SpeedRearLeft, raw.BrakeTempRearLeft) = Wheel(0);
            (raw.SuspensionRearRight, raw.SuspensionSpeedRearRight, raw.SpeedRearRight, raw.BrakeTempRearRight) = Wheel(1);
            (raw.SuspensionFrontLeft, raw.SuspensionSpeedFrontLeft, raw.SpeedFrontLeft, raw.BrakeTempFrontLeft) = Wheel(2);
            (raw.SuspensionFrontRight, raw.SuspensionSpeedFrontRight, raw.SpeedFrontRight, raw.BrakeTempFrontRight) = Wheel(3);
            return true;
        }
        catch (IOException)
        {
            Reset();
            return false;
        }
    }
}
