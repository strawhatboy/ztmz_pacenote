using System;
using System.Globalization;

namespace ZTMZ.PacenoteTool.Base;

/// <summary>
/// Package coverage at each cumulative pacenote level. Weight the basic
/// vocabulary most heavily. This score is not a forecast of fallback frequency.
/// </summary>
public readonly record struct VoiceCoverage
{
    private readonly float simple, normal, complex;

    public VoiceCoverage(float simple, float normal, float complex)
    {
        this.simple = Normalize(simple);
        this.normal = Normalize(normal);
        this.complex = Normalize(complex);
    }

    private static float Normalize(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;

    public bool IsComplete => simple == 1f && normal == 1f && complex == 1f;
    public float Ratio => (float)(.5 * simple + .3 * normal + .2 * complex);
    public string Percent => Format(Ratio, IsComplete, 1);
    public string SimplePercent => Format(simple, simple == 1f, 2);
    public string NormalPercent => Format(normal, normal == 1f, 2);
    public string ComplexPercent => Format(complex, complex == 1f, 2);

    private static string Format(float value, bool complete, int digits)
    {
        // Never round a missing recording up to a displayed 100%.
        if (complete) return "100%";
        var percent = Math.Round(100m * (decimal)value, digits, MidpointRounding.AwayFromZero);
        if (value > 0 && percent == 0)
            return "<" + (digits == 1 ? 0.1m : 0.01m).ToString(CultureInfo.CurrentCulture) + "%";
        return Math.Min(percent, digits == 1 ? 99.9m : 99.99m)
            .ToString(digits == 1 ? "0.#" : "0.##", CultureInfo.CurrentCulture) + "%";
    }
}
