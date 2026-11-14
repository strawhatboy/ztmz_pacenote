using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Codemasters;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Run the DR2 relay inside the game's Proton session.");
if (args.Length != 3 || args[0] != "dr2" || !int.TryParse(args[1], out var port) || port is < 1 or > 65535) return 64;
var processes = Process.GetProcessesByName("dirtrally2");
if (processes.Length != 1)
{
    foreach (var candidate in processes) candidate.Dispose();
    Console.Error.WriteLine("Expected exactly one DR2 process in this prefix.");
    return 1;
}
using var process = processes[0];
using var client = new TcpClient { NoDelay = true };
using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await client.ConnectAsync(IPAddress.Loopback, port, startup.Token);
var stream = client.GetStream();
await Dr2ProtonProtocol.WriteAsync(stream, new("hello") { Token = args[2] }, startup.Token);
using var reader = new Dr2VehicleMemoryReader();
try
{
    while (!process.HasExited)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var request = await Dr2ProtonProtocol.ReadAsync(stream, timeout.Token);
        if (request.Kind != "read") throw new InvalidDataException("Unexpected DR2 command.");
        var lights = reader.ReadStartLights();
        var race = reader.ReadRaceState();
        var vehicle = reader.Read(request.Idle, request.Maximum);
        await Dr2ProtonProtocol.WriteAsync(stream, new("snapshot")
        {
            Idle = request.Idle, Maximum = request.Maximum, Lights = lights, Race = race,
            Vehicle = vehicle, Verified = reader.Verified, Error = reader.Error
        }, timeout.Token);
    }
}
catch (IOException) { /* Native host disconnected. */ }
catch (OperationCanceledException) { /* Stalled native host: exit instead of lingering. */ }
return 0;
