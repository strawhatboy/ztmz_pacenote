using System;
using System.Globalization;

namespace ZTMZ.PacenoteTool.Base;

/// <summary>Playback gain relative to the source audio, not an absolute sound-pressure level.</summary>
public static class PlaybackGain
{
    public const double MinimumDb = -60;
    public const double MaximumDb = 24;

    public static double NormalizeDb(double decibels) =>
        double.IsFinite(decibels) ? Math.Clamp(decibels, MinimumDb, MaximumDb) : 0;

    // The leftmost slider position means silence, including the output mixer's keep-alive signal.
    public static bool IsMuted(double decibels) => NormalizeDb(decibels) == MinimumDb;

    public static float ToLinear(double decibels) =>
        IsMuted(decibels) ? 0f : (float)Math.Pow(10, NormalizeDb(decibels) / 20);

    // The old 0..100 UI stored -1000..1000 and passed an integer to the audio engine.
    public static float LegacyToLinear(double amplification)
    {
        if (!double.IsFinite(amplification)) return 1;
        var value = (float)Math.Truncate(amplification);
        return Math.Max(0, value > 0 ? (1000 + value * 10) / 1000 : (1000 + value) / 1000);
    }

    public static double FromLegacy(double amplification)
    {
        var gain = LegacyToLinear(amplification);
        return gain == 0 ? MinimumDb : NormalizeDb(20 * Math.Log10(gain));
    }

    public static string Format(double decibels) =>
        NormalizeDb(decibels).ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture) + " dB";
}
