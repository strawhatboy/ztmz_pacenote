using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

// Finds physics-struct offsets by VALUE matching, not correlation.
//
// Correlation alone produces false positives: any monotonically increasing float
// correlates ~1.0 with lap distance, and slow-changing fields match each other.
// This instead requires that mem[offset] * scale ≈ udp[field] for every sample,
// searching a small set of plausible scale factors, and reports the residual error.
//
// Usage: Dr2OffsetScan --match <capture.ndjson> [topN]
internal static class Matcher
{
    private static readonly (string Name, double Scale)[] Scales =
    {
        ("1", 1.0),
        ("x10", 10.0),
        ("/10", 0.1),
        ("m/s->km/h", 3.6),
        ("km/h->m/s", 1.0 / 3.6),
        ("rad->rpm", 60.0 / (2 * Math.PI)),
        ("rpm->rad", (2 * Math.PI) / 60.0),
        ("/100", 0.01),
        ("x100", 100.0),
    };

    public static int Run(string path, int topN) => Match(path, topN);

    private static int Match(string path, int topN)
    {
        var signals = new[]
        {
            "speed", "rpm", "gear", "throttle", "brake", "clutch", "steering",
            "posX", "posY", "posZ", "lapDistance", "completionRate",
            "gLong", "gLat",
            "speedFrontLeft", "speedFrontRight", "speedRearLeft", "speedRearRight",
            "suspRearLeft", "suspRearRight", "suspFrontLeft", "suspFrontRight",
            "suspSpeedRearLeft", "suspSpeedRearRight", "suspSpeedFrontLeft", "suspSpeedFrontRight",
            "brakeTempRearLeft", "brakeTempRearRight", "brakeTempFrontLeft", "brakeTempFrontRight"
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
        var floatCount = window / 4;

        Console.WriteLine($"samples : {rows.Count}");
        Console.WriteLine($"window  : {window} bytes ({floatCount} floats)");
        Console.WriteLine("criterion: mem[offset]*scale must equal the UDP value for >=90% of samples,");
        Console.WriteLine("           scored by median relative error. Scale is reported.");
        Console.WriteLine();

        for (var s = 0; s < signals.Length; s++)
        {
            var target = rows.Select(r => (double)r.udp[s]).ToArray();
            if (target.Distinct().Count() < 3)
            {
                Console.WriteLine($"{signals[s],-17} (constant in capture, skipped)");
                continue;
            }

            var hits = new List<(double err, int offset, string scale)>();

            // Range of the target signal, used as the absolute tolerance basis.
            var range = target.Max() - target.Min();

            for (var o = 0; o < floatCount; o++)
            {
                var at = o * 4;

                foreach (var (scaleName, scale) in Scales)
                {
                    var errors = new List<double>(rows.Count);
                    var ok = true;

                    foreach (var row in rows)
                    {
                        if (at + 4 > row.mem.Length) { ok = false; break; }
                        var v = BitConverter.ToSingle(row.mem, at) * scale;
                        if (!double.IsFinite(v)) { ok = false; break; }
                        errors.Add(v);
                    }

                    if (!ok) continue;

                    // Reject offsets that are constant in memory but vary in UDP.
                    if (errors.Distinct().Count() < 3) continue;

                    // Score only on samples where the target is actually away from its
                    // resting value. Otherwise a signal that is zero most of the time
                    // (brake, clutch) "matches" any other near-zero offset, because both
                    // are zero on most samples and the difference is never exercised.
                    var median = Median(target);
                    var active = new List<int>();
                    for (var i = 0; i < rows.Count; i++)
                    {
                        if (Math.Abs(target[i] - median) > range * 0.10) active.Add(i);
                    }

                    // Not enough movement to judge; skip rather than produce a false hit.
                    // Threshold is deliberately low: brake/clutch are at rest for most of a
                    // capture, and a couple of hundred active samples is ample evidence.
                    if (active.Count < 50) continue;

                    var rel = new double[active.Count];
                    var usable = 0;
                    var scaleRange = Math.Max(range, 1e-6);

                    for (var k = 0; k < active.Count; k++)
                    {
                        var i = active[k];
                        var e = Math.Abs(errors[i] - target[i]) / scaleRange;
                        if (e > 1.0) e = 1.0;
                        rel[k] = e;
                        if (e < 0.02) usable++;
                    }

                    // Require the match to hold on nearly all active samples.
                    if (usable < active.Count * 0.90) continue;

                    Array.Sort(rel);
                    hits.Add((rel[rel.Length / 2], at, scaleName));
                }
            }

            var best = hits.OrderBy(h => h.err).Take(topN).ToList();
            if (best.Count == 0)
            {
                Console.WriteLine($"{signals[s],-17} (no offset matches by value)");
                continue;
            }

            Console.WriteLine($"{signals[s],-17} best by value:");
            foreach (var (err, offset, scaleName) in best)
                Console.WriteLine($"    +0x{offset:x4}  scale {scaleName,-10}  median rel err {err:P2}");
        }

        return 0;
    }

    private static double Median(double[] values)
    {
        var copy = (double[])values.Clone();
        Array.Sort(copy);
        return copy[copy.Length / 2];
    }
}



