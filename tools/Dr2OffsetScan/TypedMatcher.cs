using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

// Scans the physics window as int16 / int32 / float against suspension and
// brake-temperature UDP fields.
//
// Rationale: brake temps (33-256 C) and suspension travel are naturally integer
// quantities. The earlier float-only matcher would never see an int16 field, and
// the wheel-substruct hypothesis was disproved by decompilation (the getters read
// a global singleton, not the wheel array).
//
// Usage: Dr2OffsetScan --matchtyped <capture.ndjson> [topN]
internal static class TypedMatcher
{
    private static readonly (string Name, double Scale)[] Scales =
    {
        ("1", 1.0),
        ("/10", 0.1),
        ("/100", 0.01),
        ("x10", 10.0),
        ("x100", 100.0),
    };

    public static int Run(string path, int topN) => Match(path, topN);

    private static int Match(string path, int topN)
    {
        var signals = new[]
        {
            "suspFrontLeft", "suspFrontRight", "suspRearLeft", "suspRearRight",
            "suspSpeedFrontLeft", "suspSpeedFrontRight", "suspSpeedRearLeft", "suspSpeedRearRight",
            "brakeTempFrontLeft", "brakeTempFrontRight", "brakeTempRearLeft", "brakeTempRearRight"
        };

        var rows = new List<(float[] udp, byte[] mem)>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("mem", out var memEl)) continue;
            var mem = Convert.FromBase64String(memEl.GetString()!);
            var udpEl = root.GetProperty("udp");

            var values = new float[signals.Length];
            var ok = true;
            for (var i = 0; i < signals.Length; i++)
            {
                if (!udpEl.TryGetProperty(signals[i], out var p)) { ok = false; break; }
                values[i] = p.GetSingle();
            }
            if (!ok) continue;
            rows.Add((values, mem));
        }

        if (rows.Count < 50)
        {
            Console.Error.WriteLine($"Need >=50 samples with the wheel fields, got {rows.Count}.");
            Console.Error.WriteLine("Capture with capture.ps1 (which records suspension/temps).");
            return 1;
        }

        var window = rows[0].mem.Length;
        Console.WriteLine($"samples : {rows.Count}");
        Console.WriteLine($"window  : {window} bytes");
        Console.WriteLine("scanning as int16, int32 and float with scale detection");
        Console.WriteLine();

        for (var s = 0; s < signals.Length; s++)
        {
            var target = rows.Select(r => (double)r.udp[s]).ToArray();
            var range = target.Max() - target.Min();
            if (target.Distinct().Count() < 3 || range < 0.5)
            {
                Console.WriteLine($"{signals[s],-20} (constant {target[0]:N2}, skipped)");
                continue;
            }

            var median = Median(target);
            var active = new List<int>();
            for (var i = 0; i < rows.Count; i++)
                if (Math.Abs(target[i] - median) > range * 0.10) active.Add(i);
            if (active.Count < 50)
            {
                Console.WriteLine($"{signals[s],-20} (only {active.Count} active samples, skipped)");
                continue;
            }

            var hits = new List<(double err, string where, string scale)>();

            foreach (var (kind, size, read) in new (string, int, Func<byte[], int, double>)[]
            {
                ("i16", 2, (b, o) => BitConverter.ToInt16(b, o)),
                ("i32", 4, (b, o) => BitConverter.ToInt32(b, o)),
                ("f32", 4, (b, o) => BitConverter.ToSingle(b, o)),
            })
            {
                for (var o = 0; o + size <= window; o += size)
                {
                    foreach (var (scaleName, scale) in Scales)
                    {
                        var vals = new double[rows.Count];
                        var ok = true;
                        for (var i = 0; i < rows.Count; i++)
                        {
                            var v = read(rows[i].mem, o) * scale;
                            if (!double.IsFinite(v) || Math.Abs(v) > 1e6) { ok = false; break; }
                            vals[i] = v;
                        }
                        if (!ok) continue;

                        var usable = 0;
                        for (var k = 0; k < active.Count; k++)
                        {
                            var i = active[k];
                            if (Math.Abs(vals[i] - target[i]) / Math.Max(range, 1e-6) < 0.02) usable++;
                        }
                        if (usable < active.Count * 0.90) continue;

                        var errs = new double[active.Count];
                        for (var k = 0; k < active.Count; k++)
                        {
                            var i = active[k];
                            errs[k] = Math.Min(1.0, Math.Abs(vals[i] - target[i]) / Math.Max(range, 1e-6));
                        }
                        Array.Sort(errs);
                        hits.Add((errs[errs.Length / 2], $"{kind}+0x{o:x4}", scaleName));
                    }
                }
            }

            var best = hits.OrderBy(h => h.err).Take(topN).ToList();
            if (best.Count == 0)
            {
                Console.WriteLine($"{signals[s],-20} (no typed match)");
                continue;
            }

            Console.WriteLine($"{signals[s],-20} best:");
            foreach (var (err, where, scaleName) in best)
                Console.WriteLine($"    {where,-14} scale {scaleName,-6} err {err:P2}");
        }

        return 0;
    }

    private static double Median(double[] v)
    {
        var c = (double[])v.Clone();
        Array.Sort(c);
        return c[c.Length / 2];
    }
}
