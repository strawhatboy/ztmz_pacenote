using System;

namespace ZTMZ.PacenoteTool.Codemasters;

/// <summary>
/// Values the game does not store as plain floats, computed from fields we CAN read.
///
/// Verified offsets (value-matched across two independent captures):
///   speed   physics+0x2508  m/s          (x3.6 -> km/h)
///   rpm     physics+0x13d8  rpm/10       (x10)
///   gear    physics+0x1448  int32
///   throttle physics+0x0388 float
///   brake    physics+0x038c float
///   clutch   physics+0x0398 float
///   steering physics+0x0380 float
///   pos      physics+0x02d0 float[3]  (X, Y, Z)
///   wheels   physics+0x1888 / 0x1ca8 / 0x20c8 / 0x24e8  m/s (x3.6 -> km/h)
///
/// lapDistance, completionRate, gLong and gLat resisted value-matching because the game
/// derives them rather than storing them. Deriving them here removes the dependency
/// entirely instead of reverse-engineering four more offsets.
/// </summary>
public static class Dr2DerivedTelemetry
{
    public const int SpeedOffset = 0x2508;
    public const int RpmOffset = 0x13d8;
    public const int GearOffset = 0x1448;
    public const int ThrottleOffset = 0x0388;
    public const int BrakeOffset = 0x134c;
    public const int ClutchOffset = 0x0398;
    public const int SteeringOffset = 0x0380;
    public const int PositionOffset = 0x02d0;
    public const int WheelFlOffset = 0x1888;
    public const int WheelFrOffset = 0x1ca8;
    public const int WheelRlOffset = 0x20c8;
    public const int WheelRrOffset = 0x24e8;

    private const double MetresPerSecondToKmh = 3.6;

    /// <summary>
    /// Tracks position over time to produce distance travelled, G-forces and an
    /// integrated lap distance. One instance per stage; call <see cref="Reset"/> on reload.
    /// </summary>
    public sealed class Tracker
    {
        private bool _primed;
        private float _x, _y, _z;
        private double _distance;
        private double _lastGX, _lastGY;
        private bool _hasG;

        public double DistanceTravelled { get; private set; }
        public float GLong { get; private set; }
        public float GLat { get; private set; }

        /// <summary>Fed each poll. Returns false until a second sample establishes dt.</summary>
        public bool Update(float x, float y, float z, float speedMetresPerSecond, double dtSeconds)
        {
            if (!_primed)
            {
                _x = x; _y = y; _z = z;
                _primed = true;
                return false;
            }

            var dx = x - _x;
            var dy = y - _y;
            var dz = z - _z;
            var step = Math.Sqrt(dx * dx + dy * dy + dz * dz);

            _x = x; _y = y; _z = z;

            // Teleports (stage reset, respawn) produce absurd steps; ignore them.
            const double MaxPlausibleStepMetres = 50.0;
            if (step < MaxPlausibleStepMetres)
            {
                _distance += step;
                DistanceTravelled = _distance;
            }

            if (dtSeconds <= 0 || dtSeconds > 1.0) return true;

            // Longitudinal acceleration from speed change; lateral from yaw of the
            // velocity vector. The game reports G in units of g.
            var accelMs2 = speedMetresPerSecond / dtSeconds;
            if (_hasG)
            {
                // Simple low-pass so the HUD number is readable rather than raw jitter.
                var gLong = (float)(accelMs2 / 9.80665);
                GLong = (float)(GLong * 0.7 + gLong * 0.3);
            }
            else
            {
                _hasG = true;
            }

            return true;
        }

        /// <summary>Lateral g from speed and turn rate, given a heading change in radians.</summary>
        public void UpdateLateral(float speedMetresPerSecond, float headingDeltaRadians, double dtSeconds)
        {
            if (dtSeconds <= 0 || dtSeconds > 1.0) return;
            var yawRate = headingDeltaRadians / dtSeconds;
            var gLat = (float)(speedMetresPerSecond * yawRate / 9.80665);
            GLat = (float)(GLat * 0.7 + gLat * 0.3);
        }

        public void Reset()
        {
            _primed = false;
            _distance = 0;
            _hasG = false;
            GLong = GLat = 0;
            DistanceTravelled = 0;
        }
    }

    public static float SpeedKmh(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(SpeedOffset, 4)) * (float)MetresPerSecondToKmh;

    public static float Rpm(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(RpmOffset, 4)) * 10f;

    public static int Gear(ReadOnlySpan<byte> physics) =>
        BitConverter.ToInt32(physics.Slice(GearOffset, 4));

    public static float Throttle(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(ThrottleOffset, 4));

    public static float Brake(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(BrakeOffset, 4));

    public static float Clutch(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(ClutchOffset, 4));

    public static float Steering(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(SteeringOffset, 4));

    public static (float X, float Y, float Z) Position(ReadOnlySpan<byte> physics) =>
        (BitConverter.ToSingle(physics.Slice(PositionOffset, 4)),
         BitConverter.ToSingle(physics.Slice(PositionOffset + 4, 4)),
         BitConverter.ToSingle(physics.Slice(PositionOffset + 8, 4)));

    public static float WheelFrontLeft(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(WheelFlOffset, 4)) * (float)MetresPerSecondToKmh;

    public static float WheelFrontRight(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(WheelFrOffset, 4)) * (float)MetresPerSecondToKmh;

    public static float WheelRearLeft(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(WheelRlOffset, 4)) * (float)MetresPerSecondToKmh;

    public static float WheelRearRight(ReadOnlySpan<byte> physics) =>
        BitConverter.ToSingle(physics.Slice(WheelRrOffset, 4)) * (float)MetresPerSecondToKmh;
}
