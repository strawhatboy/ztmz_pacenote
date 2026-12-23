using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZTMZ.PacenoteTool.Base.Script;

public static class PacenoteDistance
{
    // The standalone ACR converter and relay can run without a loaded database.
    // Checked against the packaged numeric vocabulary in the portable tests.
    public static IReadOnlyList<string> StandardTokens { get; } = Array.AsReadOnly(
        Enumerable.Range(2, 29).Select(i => i * 10).Concat([350, 400, 450, 500, 600, 700, 800, 900, 1000])
            .Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray());

    public static int Metres(string token)
    {
        var digits = token.AsSpan();
        if (digits.StartsWith("number_", StringComparison.OrdinalIgnoreCase)) digits = digits[7..];
        // Single digits are corner grades.
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var metres) && metres >= 10
            ? metres : 0;
    }

    public static string? Nearest(double requested, IEnumerable<string> vocabulary) =>
        Nearest(requested, vocabulary, token => token, Metres);

    public static T? Nearest<T>(double requested, IEnumerable<T> candidates,
        Func<T, string> name, Func<T, int> metres) where T : class
    {
        if (!double.IsFinite(requested) || requested < 10) return null;
        return candidates.Select(item => (Item: item, Value: metres(item)))
            .Where(item => item.Value > 0)
            .OrderBy(item => Math.Abs(item.Value - requested))
            .ThenBy(item => item.Value)
            .ThenBy(item => name(item.Item), StringComparer.Ordinal)
            .Select(item => item.Item)
            .FirstOrDefault();
    }
}
