using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

// Scans for values stored as int32 rather than float.
// Gear is almost certainly an integer, which is why float-only matching missed it.
//
// Usage: Dr2OffsetScan --matchint <capture.ndjson> [topN]
internal static class IntMatcher
{
    private static readonly (string Name, double Scale)[] Scales =
    {
        ("1", 1.0),
        ("/10", 0.1),
        ("/100", 0.01),
        ("x10", 10.0),
    };

    public static int Run(string path, int topN) => Match(path, topN);

    private static int Match(string path, int topN)
    {
        var signals = new[]
        {
            "gear", "rpm", "speed", "throttle", "brake", "clutch", "steering",
            "posX", "posY", "posZ", "lapDistance", "completionRate", "gLong", "gLat",
            "speedFrontLeft", "speedFrontRight", "speedRearLeft", "speedRearRight"
        };

        var rows = new List<(float[] udp, byte[] mem)>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var mem = Convert.FromBase64String(root.GetProperty("mem").GetString()!);
            var udpEl = root.GetProperty("udp");
            var values = new float[signals.Length];
            for (var i = 0; i < signals.Length; i++)
                values[i] = udpEl.GetProperty(signals[i]).GetSingle();
            rows.Add((values, mem));
        }

        if (rows.Count < 50)
        {
            Console.Error.WriteLine($"Need >=50 samples, got {rows.Count}.");
            return 1;
        }

        var window = rows[0].mem.Length;
        var count = window / 4;

        Console.WriteLine($"samples : {rows.Count}");
        Console.WriteLine($"window  : {window} bytes");
        Console.WriteLine("criterion: (int32 at offset) * scale == UDP value for >=90% of samples.");
        Console.WriteLine();

        for (var s = 0; s < signals.Length; s++)
        {
            var target = rows.Select(r => (double)r.udp[s]).ToArray();
            if (target.Distinct().Count() < 3)
            {
                Console.WriteLine($"{signals[s],-17} (constant, skipped)");
                continue;
            }

            // Only integral-valued targets are plausible int candidates.
            var mostlyIntegral = target.Count(t => Math.Abs(t - Math.Round(t)) < 1e-3) >= target.Length * 0.9;
            if (!mostlyIntegral)
            {
                Console.WriteLine($"{signals[s],-17} (not integral in UDP, skipped)");
                continue;
            }

            var hits = new List<(double err, int offset, string scale)>();

            for (var o = 0; o < count; o++)
            {
                var at = o * 4;
                foreach (var (scaleName, scale) in Scales)
                {
                    var vals = new List<double>(rows.Count);
                    var ok = true;
                    foreach (var row in rows)
                    {
                        if (at + 4 > row.mem.Length) { ok = false; break; }
                        var raw = BitConverter.ToInt32(row.mem, at);
                        // Guard against reading floats as huge ints.
                        if (raw < -100000 || raw > 100000) { ok = false; break; }
                        vals.Add(raw * scale);
                    }
                    if (!ok) continue;
                    if (vals.Distinct().Count() < 3) continue;

                    var usable = 0;
                    var rel = new double[rows.Count];
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var t = target[i];
                        var denom = Math.Max(Math.Abs(t), 1e-3);
                        var e = Math.Abs(vals[i] - t) / denom;
                        if (e > 1.0) e = 1.0;
                        rel[i] = e;
                        if (e < 0.02) usable++;
                    }
                    if (usable < rows.Count * 0.90) continue;

                    Array.Sort(rel);
                    hits.Add((rel[rel.Length / 2], at, scaleName));
                }
            }

            var best = hits.OrderBy(h => h.err).Take(topN).ToList();
            if (best.Count == 0)
            {
                Console.WriteLine($"{signals[s],-17} (no int32 offset matches)");
                continue;
            }

            Console.WriteLine($"{signals[s],-17} best int32:");
            foreach (var (err, offset, scaleName) in best)
                Console.WriteLine($"    +0x{offset:x4}  scale {scaleName,-6}  median rel err {err:P2}");
        }

        return 0;
    }
}
