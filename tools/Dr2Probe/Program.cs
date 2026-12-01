using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;

if (args.FirstOrDefault() == "--dr1")
{
    var dr1 = new DirtRally();
    var native = dr1.GameDataReader;
    var frames = 0;
    native.onGameStateChanged += change => Console.WriteLine($"{change.LastGameState} -> {change.NewGameState}");
    native.onNewGameData += (_, sample) =>
    {
        if (Interlocked.Increment(ref frames) % 60 == 1)
            Console.WriteLine($"{native.TrackName} | {native.CarName} | {native.CarClass} | " +
                $"{sample.LapDistance:F2}/{sample.TrackLength:F2} m, {sample.LapTime:F2} s, " +
                $"{sample.Speed:F1} km/h, RPM {sample.RPM:F0}, gear {sample.Gear}/{sample.MaxGears}");
    };
    native.Initialize(dr1);
    try { await Task.Delay(TimeSpan.FromSeconds(args.Length > 1 ? int.Parse(args[1]) : 10)); }
    finally { native.Uninitialize(dr1); }
    Console.WriteLine($"DR1 memory frames: {frames}");
    Environment.ExitCode = frames > 0 ? 0 : 1;
    return;
}

if (args.FirstOrDefault() == "--identity")
{
    var identityGame = new DirtRally2();
    var identityReader = (Dr2GameDataReader)identityGame.GameDataReader;
    var frames = 0;
    float firstDistance = 0;
    identityReader.onNewGameData += (_, frame) =>
    {
        if (Interlocked.Increment(ref frames) == 1) firstDistance = frame.LapDistance;
    };
    identityReader.Initialize(identityGame);
    try
    {
        var until = Environment.TickCount64 + 10000;
        while (Environment.TickCount64 < until && (identityReader.IsTrackPending || identityReader.CarName == "UnknownCar" || Volatile.Read(ref frames) < 100))
            await Task.Delay(50);
        var sample = identityReader.CurrentGameData;
        Console.WriteLine($"{identityReader.GameState} | {identityReader.TrackName} | {identityReader.CarName} | {identityReader.CarClass} | memory frames: {frames}, distance: {firstDistance:F3} -> {identityReader.CurrentGameData.LapDistance:F3} m | RPM {sample.RPM:F0}/{sample.MaxRPM:F0}, gear {sample.Gear}/{sample.MaxGears}, handbrake valid {sample.HandBrakeValid}, damage {sample.CarDamage?.Components?.Count()}, wheel FL {sample.SpeedFrontLeft:F1} km/h, brake FL {sample.BrakeTempFrontLeft:F1} C");
        if (identityReader.TrackName == "UnknownTrack" || identityReader.CarName == "UnknownCar" || frames == 0 || sample.MaxRPM <= 0 || !sample.HandBrakeValid) Environment.ExitCode = 1;
    }
    finally { identityReader.Uninitialize(identityGame); }
    return;
}

// Observe the production memory reader.
if (args.FirstOrDefault() == "--countdown-session")
{
    var observedGame = new DirtRally2();
    var observedReader = observedGame.GameDataReader;
    using var output = args.Length > 2 ? new StreamWriter(new FileStream(args[2], FileMode.CreateNew)) { AutoFlush = true } : null;
    observedReader.onGameStateChanged += change =>
    {
        var line = System.Text.Json.JsonSerializer.Serialize(new
        {
            at = DateTimeOffset.Now,
            previous = change.LastGameState.ToString(), state = change.NewGameState.ToString(),
            parameters = change.Parameters
        });
        Console.WriteLine(line);
        output?.WriteLine(line);
    };
    try
    {
        observedReader.Initialize(observedGame);
        await Task.Delay((args.Length > 1 ? int.Parse(args[1]) : 300) * 1000);
    }
    finally { observedReader.Uninitialize(observedGame); }
    return;
}

// Observe the production start-light reader without changing game or UDP settings.
if (args.FirstOrDefault() == "--countdown")
{
    var type = typeof(DirtRally2).Assembly.GetType("ZTMZ.PacenoteTool.Codemasters.Dr2VehicleMemoryReader", true)!;
    using var memoryReader = (IDisposable)Activator.CreateInstance(type)!;
    var read = type.GetMethod("ReadStartLights")!;
    var countdown = new Dr2Countdown();
    var seconds = args.Length > 1 ? int.Parse(args[1]) : 300;
    using var output = args.Length > 2 ? new StreamWriter(new FileStream(args[2], FileMode.CreateNew)) { AutoFlush = true } : null;
    var end = Environment.TickCount64 + seconds * 1000L;
    Dr2StartLightsSnapshot? previous = null;
    while (Environment.TickCount64 < end)
    {
        var snapshot = (Dr2StartLightsSnapshot?)read.Invoke(memoryReader, null);
        var number = countdown.Update(snapshot);
        if (snapshot != previous)
        {
            var line = System.Text.Json.JsonSerializer.Serialize(new { at = DateTimeOffset.Now, snapshot, announced = number });
            Console.WriteLine(line);
            output?.WriteLine(line);
            previous = snapshot;
        }
        await Task.Delay(50);
    }
    return;
}

// Observe the same hash-gated reader used by the app without changing UDP settings.
// Arguments: --turbo [seconds] [new log path]
if (args.FirstOrDefault() == "--turbo")
{
    var type = typeof(DirtRally2).Assembly.GetType("ZTMZ.PacenoteTool.Codemasters.Dr2VehicleMemoryReader", true)!;
    using var memoryReader = (IDisposable)Activator.CreateInstance(type)!;
    var read = type.GetMethod("Read")!;
    var culture = System.Globalization.CultureInfo.InvariantCulture;
    var seconds = args.Length > 1 ? int.Parse(args[1], culture) : 10;
    using var output = args.Length > 2 ? new StreamWriter(new FileStream(args[2], FileMode.CreateNew)) { AutoFlush = true } : null;
    var end = Environment.TickCount64 + seconds * 1000L;
    long nextConsole = 0;
    while (Environment.TickCount64 < end)
    {
        var vehicle = (Dr2VehicleTelemetry?)read.Invoke(memoryReader, null);
        var line = System.Text.Json.JsonSerializer.Serialize(new
        {
            at = DateTimeOffset.UtcNow,
            car = vehicle?.CarCode,
            physics = vehicle?.PhysicsAddress,
            turbo = vehicle?.Turbo
        });
        output?.WriteLine(line);
        if (Environment.TickCount64 >= nextConsole)
        {
            Console.WriteLine(line);
            nextConsole = Environment.TickCount64 + 1000;
        }
        await Task.Delay(50);
    }
    return;
}

// Same hash-gated production memory reader, independent of UDP (which can stop
// on result screens). Keep the capture local; never writes to the game.
if (args.FirstOrDefault() == "--race")
{
    var type = typeof(DirtRally2).Assembly.GetType("ZTMZ.PacenoteTool.Codemasters.Dr2VehicleMemoryReader", true)!;
    using var memoryReader = (IDisposable)Activator.CreateInstance(type)!;
    var read = type.GetMethod("ReadRaceState")!;
    var seconds = args.Length > 1 ? int.Parse(args[1]) : 300;
    using var output = args.Length > 2 ? new StreamWriter(new FileStream(args[2], FileMode.CreateNew)) { AutoFlush = true } : null;
    var end = Environment.TickCount64 + seconds * 1000L;
    string? previous = null;
    while (Environment.TickCount64 < end)
    {
        var snapshot = (Dr2RaceStateSnapshot?)read.Invoke(memoryReader, null);
        var value = snapshot is { } state
            ? $"record=0x{state.RecordAddress:x} state={state.State} paused={state.Paused} clockActive={state.StageSeconds > 0} finishSeconds={state.FinishSeconds}"
            : "unavailable";
        if (value != previous)
        {
            var line = $"{DateTimeOffset.Now:O} {value}";
            Console.WriteLine(line);
            output?.WriteLine(line);
            previous = value;
        }
        await Task.Delay(50);
    }
    return;
}

// Inspect the production reader while paused, without requiring UDP or driving.
if (args.FirstOrDefault() == "--damage")
{
    var type = typeof(DirtRally2).Assembly.GetType("ZTMZ.PacenoteTool.Codemasters.Dr2VehicleMemoryReader", true)!;
    using var memoryReader = (IDisposable)Activator.CreateInstance(type)!;
    var read = type.GetMethod("Read")!;
    for (var attempt = 0; attempt < 50; attempt++)
    {
        var vehicle = (Dr2VehicleTelemetry?)read.Invoke(memoryReader, null);
        if (vehicle?.Damage is { } damage)
        {
            foreach (var component in damage.Components)
                Console.WriteLine($"{component.Id}: severity={component.Severity}, magnitude={component.Magnitude}");
            foreach (var raw in damage.RawComponents.Where(r => r.SourceName == "tyre-state"))
                Console.WriteLine($"{raw.Id}: {raw.RawValue}");
            return;
        }
        await Task.Delay(100);
    }
    throw new InvalidOperationException("No verified player damage snapshot available.");
}

var game = new DirtRally2();
var reader = game.GameDataReader;
long next = 0;
reader.onGameStateChanged += change => Console.WriteLine($"STATE {change.LastGameState} -> {change.NewGameState}");
reader.onNewGameData += (_, data) =>
{
    if (Environment.TickCount64 < next) return;
    next = Environment.TickCount64 + 1000;
    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {reader.CarName} / {reader.CarClass} / {reader.TrackName} " +
        $"rpm={data.RPM:F1} max={data.MaxRPM:F1} shift={data.ShiftLightsRPMEnd:F1} " +
        $"handbrake={data.HandBrake:F2} valid={data.HandBrakeValid} time={data.LapTime:F3} " +
        $"damage={string.Join("; ", data.CarDamage?.RawComponents.Select(p => p.Id + ":" + p.RawValue) ?? [])}");
};
try
{
    reader.Initialize(game);
    await Task.Delay(args.Length > 0 ? int.Parse(args[0]) * 1000 : 10000);
}
finally { reader.Uninitialize(game); }
