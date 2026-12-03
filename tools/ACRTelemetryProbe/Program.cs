using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using ZTMZ.PacenoteTool.AC;

const int sampleCount = 12;
const int sampleIntervalMilliseconds = 500;

try
{
    if (args.Length == 2 && args[0] == "--watch-stage-entry")
    {
        using var supplement = new ACRVehicleMemoryReader();
        using var trackReader = new ACRGameDataReader(); // Maps only; no voice bridge initialization.
        using var process = System.Diagnostics.Process.GetProcessesByName("acr").Single();
        using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        { AutoFlush = true };
        var entry = new ACRStageEntry();
        ACRStageState? previous = null;
        (string?, string?) previousTrack = default;
        long nextHeartbeat = 0;
        Console.WriteLine($"Read-only production stage reader ready for PID {process.Id}; no voice pipe or audio device opened.");
        while (!process.HasExited)
        {
            supplement.Read();
            var stage = supplement.StageState;
            if (!trackReader.IsAllConnected) trackReader.TryOpenAllDebounced();
            var info = trackReader.ReadAll().StaticInfo;
            var currentTrack = (info.TrackName, info.TrackLayoutConfiguration);
            var cue = entry.Observe(stage, info.TrackName, info.TrackLayoutConfiguration);
            var tickMs = Environment.TickCount64;
            if (stage != previous || currentTrack != previousTrack || tickMs >= nextHeartbeat || cue is not null)
            {
                var line = System.Text.Json.JsonSerializer.Serialize(new
                {
                    tickMs, utc = DateTime.UtcNow, available = stage is not null, stage,
                    info.TrackName, info.TrackLayoutConfiguration,
                    welcomeToken = cue?.SystemSoundToken, welcomeId = cue?.Id
                });
                output.WriteLine(line);
                if (stage != previous || currentTrack != previousTrack || cue is not null) Console.WriteLine(line);
                previous = stage;
                previousTrack = currentTrack;
                nextHeartbeat = tickMs + 1000;
            }
            await Task.Delay(50);
        }
        return;
    }

    using var graphicsMap = MemoryMappedFile.OpenExisting("Local\\acpmf_graphics", MemoryMappedFileRights.Read);
    using var physicsMap = MemoryMappedFile.OpenExisting("Local\\acpmf_physics", MemoryMappedFileRights.Read);
    using var staticMap = MemoryMappedFile.OpenExisting("Local\\acpmf_static", MemoryMappedFileRights.Read);
    using var graphicsView = graphicsMap.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
    using var physicsView = physicsMap.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
    using var staticView = staticMap.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

    if (args.Length == 3 && args[0] == "--watch-session")
    {
        using var process = System.Diagnostics.Process.GetProcessById(int.Parse(args[1]));
        if (!process.ProcessName.Equals("acr", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected the running acr.exe PID");
        using var output = new StreamWriter(new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        { AutoFlush = true };
        var options = new System.Text.Json.JsonSerializerOptions
        {
            IncludeFields = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        void Write(object value) => output.WriteLine(System.Text.Json.JsonSerializer.Serialize(value, options));
        Write(new { kind = "ready", pid = process.Id, utc = DateTime.UtcNow, tickMs = Environment.TickCount64,
            graphicsSize = Marshal.SizeOf<ACRGraphicsData>(), physicsSize = Marshal.SizeOf<ACRPhysicsData>(),
            staticSize = Marshal.SizeOf<ACRStaticInfo>() });
        string? previous = null;
        long lastWrite = 0;
        while (!process.HasExited)
        {
            var graphics = Read<ACRGraphicsData>(graphicsView);
            var physics = Read<ACRPhysicsData>(physicsView);
            var info = Read<ACRStaticInfo>(staticView);
            var key = System.Text.Json.JsonSerializer.Serialize(new
            {
                graphics.CurrentStatus, graphics.SessionType, graphics.CurrentFlag, graphics.PenaltyType,
                graphics.LapsCompleted, graphics.LapIsValid, graphics.SetupMenuVisible,
                graphics.ChequeredFlagGlobal, graphics.RedFlagGlobal, graphics.TrackStatusString,
                graphics.AccumulatedPenaltyTime, info.TrackName, info.TrackLayoutConfiguration
            }, options);
            var now = Environment.TickCount64;
            if (key != previous || now - lastWrite >= 250)
            {
                Write(new { kind = "sample", utc = DateTime.UtcNow, tickMs = now, graphics,
                    speed = physics.SpeedKilometersPerHour, throttle = physics.ThrottleInput,
                    brake = physics.BrakeInput, info.TrackName, info.TrackLayoutConfiguration });
                previous = key;
                lastWrite = now;
            }
            await Task.Delay(50);
        }
        Write(new { kind = "game-exited", utc = DateTime.UtcNow, tickMs = Environment.TickCount64 });
        return;
    }

    if (args.Length == 2 && args[0] == "--watch-ffb")
    {
        using var reader = new ACRGameDataReader();
        reader.TryOpenAll(); // Read-only production maps; do not initialize the voice bridge.
        using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        { AutoFlush = true };
        var options = new System.Text.Json.JsonSerializerOptions
        { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { kind = "ready", utc = DateTime.UtcNow,
            offset = Marshal.OffsetOf<ACRPhysicsData>(nameof(ACRPhysicsData.ForceFeedbackValue)).ToInt32() }));
        for (var sample = 0; sample < 6000; sample++)
        {
            var raw = reader.ReadAll();
            var physics = raw.PhysicsData;
            var converted = ACRGameDataConverter.Convert(raw);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { kind = "sample", utc = DateTime.UtcNow,
                physics.ForceFeedbackValue, physics.SteeringAngle, physics.SpeedKilometersPerHour,
                physics.ThrottleInput, physics.BrakeInput, raw.PhysicsDataValid,
                output = converted.ForceFeedback?.OutputFraction }, options));
            await Task.Delay(20);
        }
        return;
    }

    if (args.Contains("--watch-controls"))
    {
        using var supplement = new ACRVehicleMemoryReader();
        string? previous = null;
        for (var sample = 0; sample < 6000; sample++)
        {
            var vehicle = supplement.Read();
            var physics = Read<ACRPhysicsData>(physicsView);
            var line = $"available={vehicle is not null} handbrake={vehicle?.HandBrake:F2} steering={physics.SteeringAngle:F1} clutchRaw={physics.ClutchPosition:F1} throttle={physics.ThrottleInput:F1} brake={physics.BrakeInput:F1}";
            if (line != previous) Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
            previous = line;
            await Task.Delay(100);
        }
        return;
    }
    if (args.Contains("--converted") || args.Contains("--damage"))
    {
        using var supplement = new ACRVehicleMemoryReader();
        ACRVehicleTelemetry? vehicle = null;
        for (var attempt = 0; attempt < 100 && vehicle is null; attempt++)
        {
            vehicle = supplement.Read();
            if (vehicle is null) await Task.Delay(100);
        }
        using var reader = new ACRGameDataReader();
        reader.TryOpenAll();
        var raw = reader.ReadAll();
        if (!raw.HasLiveTelemetry)
            throw new IOException("ACR graphics and physics samples are required for converted telemetry.");
        if (args.Contains("--damage"))
        {
            var data = ACRGameDataConverter.Convert(raw, vehicle);
            Console.WriteLine($"Damage available={data.CarDamage.Dashboard.IsAvailable}, components={data.CarDamage.Components.Count}, raw={data.CarDamage.RawComponents.Count}");
            foreach (var part in data.CarDamage.RawComponents) Console.WriteLine($"{part.SourceName}: {part.RawValue}");
            double max = 0, total = 0;
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(220);
                var timer = System.Diagnostics.Stopwatch.StartNew();
                _ = supplement.Read();
                timer.Stop();
                total += timer.Elapsed.TotalMilliseconds;
                max = Math.Max(max, timer.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"Supplement including damage reads: mean={total/20:F2} ms, max={max:F2} ms (20 samples)");
            return;
        }
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(vehicle));
        Console.WriteLine(ACRGameDataConverter.Convert(raw, vehicle));
        return;
    }

    if (args.Contains("--snapshot"))
    {
        Dump("graphics", Read<ACRGraphicsData>(graphicsView));
        Dump("physics", Read<ACRPhysicsData>(physicsView));
        Dump("static", Read<ACRStaticInfo>(staticView));
        Console.WriteLine($"Map capacities: {graphicsView.Capacity}/{physicsView.Capacity}/{staticView.Capacity}");
        foreach (var (name, view, size) in new[] { ("physics", physicsView, Marshal.SizeOf<ACRPhysicsData>()), ("static", staticView, Marshal.SizeOf<ACRStaticInfo>()) })
            for (var offset = size; offset + 4 <= view.Capacity; offset += 4)
                if (view.ReadInt32(offset) != 0)
                    Console.WriteLine($"Tail {name}+{offset}: int={view.ReadInt32(offset)} float={view.ReadSingle(offset)}");
        return;
    }

    Console.WriteLine("sample,time_ms,session_clock,distance_m,progress,track_length_m,speed_kph,status,track,track_layout");

    for (var sample = 0; sample < sampleCount; sample++)
    {
        var graphics = Read<ACRGraphicsData>(graphicsView);
        var physics = Read<ACRPhysicsData>(physicsView);
        var staticInfo = Read<ACRStaticInfo>(staticView);

        Console.WriteLine(string.Join(',',
            sample,
            graphics.CurrentTimeMillis,
            graphics.SessionClock.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            graphics.TotalDistanceTraveled.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            graphics.NormalizedCarPos.ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
            staticInfo.TrackLengthMeters.ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
            physics.SpeedKilometersPerHour.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            graphics.CurrentStatus,
            Escape(staticInfo.TrackName),
            Escape(staticInfo.TrackLayoutConfiguration)));

        await Task.Delay(sampleIntervalMilliseconds);
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    Environment.ExitCode = 1;
}

static T Read<T>(MemoryMappedViewAccessor accessor) where T : struct
{
    var bytes = new byte[Marshal.SizeOf<T>()];
    accessor.ReadArray(0, bytes, 0, bytes.Length);
    var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
    try
    {
        return Marshal.PtrToStructure<T>(handle.AddrOfPinnedObject());
    }
    finally
    {
        handle.Free();
    }
}

static string Escape(string? value) => (value ?? string.Empty).Replace(',', '_');

static void Dump<T>(string name, T value) where T : struct
{
    Console.WriteLine($"{name}: size={Marshal.SizeOf<T>()}");
    foreach (var field in typeof(T).GetFields())
    {
        var item = field.GetValue(value);
        Console.WriteLine($"  {Marshal.OffsetOf<T>(field.Name)} {field.Name}: {System.Text.Json.JsonSerializer.Serialize(item, new System.Text.Json.JsonSerializerOptions { IncludeFields = true })}");
    }
}
