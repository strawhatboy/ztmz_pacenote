using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;

// Discovers the DR2 physics-struct offsets that correspond to the UDP fields.
//
// Method: we already know the verified player wrapper and `physics` pointer from the
// production reader. While the game streams UDP we dump a window of the physics struct
// on every packet and record the UDP values alongside. Offline, every 4-byte-aligned
// float in the window is correlated against each UDP signal; the highest absolute
// correlation wins. No game memory is written.
//
// Usage:
//   Dr2OffsetScan --record <seconds> [out.ndjson]
//   Dr2OffsetScan --analyze <in.ndjson> [topN]
internal static class Program
{
    private const uint ProcessAccess = 0x0410; // VM_READ | QUERY_INFORMATION

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, nint address,
        byte[] buffer, nuint size, out nuint read);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
        [Out] char[] name, ref uint size);

    private static async Task<int> Main(string[] args)
    {
        var mode = args.FirstOrDefault();
        if (mode == "--analyze")
        {
            var topN = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3;
            return Analyze(args[1], topN);
        }

        // Value-matching: far more reliable than correlation alone.
        if (mode == "--match")
        {
            var topN = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3;
            return Matcher.Run(args[1], topN);
        }

        // Same, but interpreting the struct as int32 (gear and friends).
        if (mode == "--matchint")
        {
            var topN = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3;
            return IntMatcher.Run(args[1], topN);
        }

        // Typed scan (i16/i32/f32 + scales) for suspension and brake temperatures.
        if (mode == "--matchtyped")
        {
            var topN = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 3;
            return TypedMatcher.Run(args[1], topN);
        }

        // --pid skips enumeration: some environments hide processes from child processes
        // even though the parent can see them.
        var explicitPid = 0;
        var pidIndex = Array.IndexOf(args, "--pid");
        if (pidIndex >= 0 && args.Length > pidIndex + 1)
            int.TryParse(args[pidIndex + 1], out explicitPid);

        var seconds = mode == "--record" && args.Length > 1
            ? int.Parse(args[1], CultureInfo.InvariantCulture)
            : 60;
        var outPath = args.Length > 2 && !args[2].StartsWith("--")
            ? args[2]
            : Path.Combine(Environment.CurrentDirectory,
                $"dr2-scan-{DateTime.Now:yyyyMMdd-HHmmss}.ndjson");

        return await Record(seconds, outPath, explicitPid);
    }

    private static async Task<int> Record(int seconds, string outPath, int explicitPid)
    {
        Process? process;
        if (explicitPid > 0)
        {
            try
            {
                process = Process.GetProcessById(explicitPid);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Cannot open pid {explicitPid}: {error.Message}");
                return 1;
            }
        }
        else
        {
            process = FindGame();
        }

        if (process is null)
        {
            Console.Error.WriteLine("DR2 is not running (dirtrally2.exe).");
            Console.Error.WriteLine("If the game is running, pass --pid <id>: some sandboxes hide");
            Console.Error.WriteLine("processes from child processes.");
            return 1;
        }

        // Process.MainModule needs PROCESS_QUERY_INFORMATION, which restricted contexts
        // deny. Query the base address through a toolhelp snapshot instead.
        var imageBase = ModuleBase(process.Id);
        if (imageBase == 0)
        {
            Console.Error.WriteLine($"Cannot resolve module base for pid {process.Id}.");
            return 1;
        }

        using var handle = OpenProcess(ProcessAccess, false, process.Id);
        if (handle.IsInvalid)
        {
            Console.Error.WriteLine("Cannot open DR2 process for reading (access denied).");
            return 1;
        }

        byte[] Read(ulong address, int count)
        {
            if (address < 0x10000 || address > 0x7fffffffffff || count is < 1 or > 65536)
                throw new IOException("Invalid read.");
            var bytes = new byte[count];
            if (!ReadProcessMemory(handle, (nint)address, bytes, (nuint)count, out var read) ||
                read != (nuint)count)
                throw new IOException("Read failed.");
            return bytes;
        }

        Console.WriteLine($"process  : {process.ProcessName} (pid {process.Id})");
        Console.WriteLine($"imageBase: 0x{imageBase:x}");
        Console.WriteLine($"output   : {outPath}");
        Console.WriteLine();

        // Resolve the physics pointer through the production reader so we reuse the
        // verified wrapper/vtable/mode checks instead of duplicating them.
        var readerType = typeof(DirtRally2).Assembly.GetType(
            "ZTMZ.PacenoteTool.Codemasters.Dr2VehicleMemoryReader", throwOnError: true)!;
        using var memoryReader = (IDisposable)Activator.CreateInstance(readerType)!;
        var readVehicle = readerType.GetMethod("Read")!;

        var game = new DirtRally2();
        game.GameConfigurations[UdpGameConfig.Name] = new UdpGameConfig { IPAddress = "127.0.0.1", Port = 59996 };
        var reader = game.GameDataReader;

        var windowSize = 0x3000;   // 12 KB around the physics struct
        var samples = 0;
        ulong physics = 0;
        var sw = Stopwatch.StartNew();

        using var output = new StreamWriter(new FileStream(outPath, FileMode.Create)) { AutoFlush = true };
        var gate = new object();

        reader.onNewGameData += (current, _) =>
        {
            lock (gate)
            {
                try
                {
                    // Keep the physics pointer fresh; it changes on stage reload.
                    if (samples % 200 == 0 || physics == 0)
                    {
                        var idle = current.IdleRPM;
                        var max = current.MaxRPM;
                        // The reader wants angular velocity in rad/s, which is what UDP carries.
                        var vehicle = (Dr2VehicleTelemetry?)readVehicle.Invoke(memoryReader,
                            [idle / (60f / (2f * MathF.PI)), max / (60f / (2f * MathF.PI))]);
                        if (vehicle?.PhysicsAddress is { } address) physics = address;
                    }

                    if (physics == 0) return;

                    var dump = Read(physics, windowSize);
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        t = sw.Elapsed.TotalMilliseconds,
                        physics,
                        udp = new
                        {
                            speed = current.Speed,
                            rpm = current.RPM,
                            gear = current.Gear,
                            throttle = current.Throttle,
                            brake = current.Brake,
                            clutch = current.Clutch,
                            steering = current.Steering,
                            lapDistance = current.LapDistance,
                            completionRate = current.CompletionRate,
                            posX = current.PosX,
                            posY = current.PosY,
                            posZ = current.PosZ,
                            gLong = current.G_long,
                            gLat = current.G_lat,
                            speedFrontLeft = current.SpeedFrontLeft,
                            speedFrontRight = current.SpeedFrontRight,
                            speedRearLeft = current.SpeedRearLeft,
                            speedRearRight = current.SpeedRearRight
                        },
                        mem = Convert.ToBase64String(dump)
                    }));
                    samples++;

                    if (samples % 100 == 0)
                        Console.WriteLine($"  {samples} samples, physics=0x{physics:x}, {sw.Elapsed.TotalSeconds:N0}s");
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"sample failed: {error.Message}");
                }
            }
        };

        reader.Initialize(game);
        try
        {
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                await Task.Delay(500);
            }
        }
        finally
        {
            reader.Uninitialize(game);
        }

        Console.WriteLine();
        Console.WriteLine(samples == 0
            ? "No samples captured. Is UDP reaching 127.0.0.1:59996 and are you driving?"
            : $"Captured {samples} samples in {sw.Elapsed.TotalSeconds:N0}s -> {outPath}");
        return samples == 0 ? 1 : 0;
    }

    private static Process? FindGame() =>
        Process.GetProcessesByName("dirtrally2").FirstOrDefault();

    /// <summary>First module base for a pid, via a toolhelp snapshot (no QUERY_INFORMATION).</summary>
    private static ulong ModuleBase(int pid)
    {
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapModule | Th32csSnapModule32, (uint)pid);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return 0;

        try
        {
            var entry = new ModuleEntry32 { dwSize = (uint)Marshal.SizeOf<ModuleEntry32>() };
            if (!Module32First(snapshot, ref entry)) return 0;

            // The first entry is the executable image itself.
            return (ulong)entry.modBaseAddr.ToInt64();
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    private const uint Th32csSnapModule = 0x00000008;
    private const uint Th32csSnapModule32 = 0x00000010;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ModuleEntry32
    {
        public uint dwSize;
        public uint th32ModuleID;
        public uint th32ProcessID;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExePath;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32First(IntPtr snapshot, ref ModuleEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static int Analyze(string path, int topN)
    {
        var signals = new[]
        {
            "speed", "rpm", "gear", "throttle", "brake", "clutch", "steering",
            "lapDistance", "completionRate", "posX", "posY", "posZ", "gLong", "gLat",
            "speedFrontLeft", "speedFrontRight", "speedRearLeft", "speedRearRight"
        };

        var rows = new List<(float[] udp, byte[] mem)>();
        var window = 0;

        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var mem = Convert.FromBase64String(root.GetProperty("mem").GetString()!);
            window = mem.Length;

            var udp = root.GetProperty("udp");
            var values = new float[signals.Length];
            for (var i = 0; i < signals.Length; i++)
                values[i] = udp.GetProperty(signals[i]).GetSingle();
            rows.Add((values, mem));
        }

        Console.WriteLine($"samples : {rows.Count}");
        Console.WriteLine($"window  : {window} bytes ({window / 4} floats)");
        Console.WriteLine();

        if (rows.Count < 50)
        {
            Console.Error.WriteLine("Need at least 50 samples for meaningful correlation.");
            return 1;
        }

        var offsets = window / 4;
        for (var s = 0; s < signals.Length; s++)
        {
            var target = rows.Select(r => (double)r.udp[s]).ToArray();
            if (target.Distinct().Count() < 3)
            {
                Console.WriteLine($"{signals[s],-16} (constant in capture, skipped)");
                continue;
            }

            var best = new List<(double corr, int offset)>();
            for (var o = 0; o < offsets; o++)
            {
                var series = new double[rows.Count];
                var ok = true;
                for (var i = 0; i < rows.Count; i++)
                {
                    var at = o * 4;
                    if (at + 4 > rows[i].mem.Length) { ok = false; break; }
                    var v = BitConverter.ToSingle(rows[i].mem, at);
                    if (!float.IsFinite(v) || MathF.Abs(v) > 1e7f) { ok = false; break; }
                    series[i] = v;
                }
                if (!ok) continue;

                var corr = Pearson(target, series);
                if (double.IsNaN(corr)) continue;
                best.Add((corr, o * 4));
            }

            var top = best.OrderByDescending(b => Math.Abs(b.corr)).Take(topN).ToList();
            if (top.Count == 0)
            {
                Console.WriteLine($"{signals[s],-16} (no candidates)");
                continue;
            }

            Console.WriteLine($"{signals[s],-16} best:");
            foreach (var (corr, offset) in top)
                Console.WriteLine($"    +0x{offset:x4}   r={corr,7:F4}   |r|={Math.Abs(corr):F4}");
        }

        return 0;
    }

    private static double Pearson(double[] a, double[] b)
    {
        var n = a.Length;
        var meanA = a.Average();
        var meanB = b.Average();
        double num = 0, da = 0, db = 0;
        for (var i = 0; i < n; i++)
        {
            var x = a[i] - meanA;
            var y = b[i] - meanB;
            num += x * y;
            da += x * x;
            db += y * y;
        }
        return da <= 0 || db <= 0 ? double.NaN : num / Math.Sqrt(da * db);
    }
}
