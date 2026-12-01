using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Codemasters;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Run the DR2 relay inside the game's Proton session.");
if (args.Length != 3 || args[0] is not ("dr1" or "dr2") || !int.TryParse(args[1], out var port) || port is < 1 or > 65535) return 64;
var gameId = args[0];
var processes = Process.GetProcessesByName(gameId == "dr1" ? "drt" : "dirtrally2");
if (processes.Length != 1)
{
    foreach (var candidate in processes) candidate.Dispose();
    Console.Error.WriteLine("Expected one matching DiRT process in this prefix.");
    return 1;
}
using var process = processes[0];
using var client = new TcpClient { NoDelay = true };
using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await client.ConnectAsync(IPAddress.Loopback, port, startup.Token);
var stream = client.GetStream();
await Dr2ProtonProtocol.WriteAsync(stream, new("hello") { GameId = gameId, Token = args[2] }, startup.Token);
using var dr1 = gameId == "dr1" ? new Dr1MemoryReader() : null;
using var reader = gameId == "dr2" ? new Dr2VehicleMemoryReader() : null;
try
{
    while (!process.HasExited)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var request = await Dr2ProtonProtocol.ReadAsync(stream, timeout.Token, gameId);
        if (request.Kind != "read") throw new InvalidDataException("Unexpected DR2 command.");
        if (dr1 is not null)
        {
            var frame = dr1.Read();
            await Dr2ProtonProtocol.WriteAsync(stream, new("snapshot")
                { GameId = gameId, Dr1 = frame, Verified = dr1.Verified, Error = dr1.Error }, timeout.Token);
            continue;
        }
        var lights = reader!.ReadStartLights();
        var race = reader.ReadRaceState();
        var identity = request.IdentityRecord != 0 && race?.RecordAddress == request.IdentityRecord
            ? reader.ReadStageIdentity(request.IdentityRecord) : null;
        await Dr2ProtonProtocol.WriteAsync(stream, new("snapshot")
        {
            Lights = lights, Race = race,
            Identity = identity, Verified = reader.Verified, Error = reader.Error
        }, timeout.Token);
    }
}
catch (IOException) { /* Native host disconnected. */ }
catch (OperationCanceledException) { /* Stalled native host: exit instead of lingering. */ }
return 0;
