using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using ZTMZ.PacenoteTool.AC;
using ZTMZ.PacenoteTool.Base.Game;

if (!OperatingSystem.IsWindows() || args.Length is < 2 or > 3 ||
    !int.TryParse(args[0], out var port) || port is < 1 or > 65535) return 64;
var probe = args.Length == 3 && args[2] == "--probe-only";
var approvedBuild = args.Length == 3 && !probe ? args[2] : null;
var logging = new NLog.Config.LoggingConfiguration();
logging.AddRule(NLog.LogLevel.Info, NLog.LogLevel.Fatal, new NLog.Targets.ConsoleTarget { Layout = "${level}|${logger}|${message}" });
NLog.LogManager.Configuration = logging;
using var lifetime = new CancellationTokenSource();
using var client = new TcpClient { NoDelay = true };
using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await client.ConnectAsync(IPAddress.Loopback, port, startup.Token);
var stream = client.GetStream();
await ACRRelayProtocol.WriteAsync(stream, new("hello") { Token = args[1] }, startup.Token);
var configuration = await ACRRelayProtocol.ReadAsync(stream, startup.Token);
if (configuration.Kind != "configure") throw new InvalidDataException("Expected ACR relay configuration.");
if (probe)
{
    await ACRRelayProtocol.WriteAsync(stream, new("status") { Status = "probe-ready" }, startup.Token);
    return 0;
}

// Bound pending data, including pacenote events. A stalled receiver ends the
// session instead of building an ever older queue or silently dropping calls.
var outgoing = Channel.CreateBounded<ACRRelayMessage>(new BoundedChannelOptions(128)
    { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
void Send(ACRRelayMessage message)
{
    if (!outgoing.Writer.TryWrite(message)) lifetime.Cancel();
}
var writer = Task.Run(async () =>
{
    try
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(lifetime.Token))
            await ACRRelayProtocol.WriteAsync(stream, message, lifetime.Token);
    }
    finally { lifetime.Cancel(); }
});
// Detect host exit even in menus where no telemetry or FMOD calls arrive.
var disconnected = Task.Run(async () =>
{
    try
    {
        if (await stream.ReadAsync(new byte[1], lifetime.Token) != 0)
            throw new InvalidDataException("Unexpected command after ACR relay configuration.");
    }
    finally { lifetime.Cancel(); }
});
var resultCode = 0;
try
{
    var candidates = Process.GetProcessesByName("acr");
    if (candidates.Length != 1)
    {
        foreach (var candidate in candidates) candidate.Dispose();
        throw new IOException("Expected exactly one ACR process in this Proton prefix.");
    }
    using var process = candidates[0];
    var game = new ACRally();
    using var reader = (ACRGameDataReader)game.GameDataReader;
    using var forwarding = new ACRRelayReaderSession(reader, Send);
    var refreshRate = configuration.RefreshRate;
    game.GameConfigurations[MemoryGameConfig.Name] = new MemoryGameConfig
        { RefreshRate = double.IsFinite(refreshRate) && refreshRate is > 0 and <= 240 ? (float)refreshRate : ACRGameDataReader.TARGET_FPS };
    try
    {
        if (!reader.Initialize(game)) throw new IOException("The shared ACR reader could not initialize.");
        var injection = await ACRExperimentalBridgeController.InjectAsync(approvedBuild, lifetime.Token);
        if (!injection.Succeeded) throw new IOException(injection.Message);
        Send(new("status") { Status = "injected", Detail = "Shared Windows ACR reader active." });
        while (!process.HasExited && !lifetime.IsCancellationRequested)
        {
            Send(new("status") { Status = "heartbeat" });
            await Task.Delay(1000, lifetime.Token);
            process.Refresh();
        }
    }
    finally { reader.Uninitialize(game); }
}
catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
catch (Exception error)
{
    resultCode = 1;
    Console.Error.WriteLine(error);
    Send(new("status") { Status = "failed", Detail = error.Message });
}
finally
{
    outgoing.Writer.TryComplete();
    try { await writer.WaitAsync(TimeSpan.FromSeconds(3)); } catch (Exception) { }
    lifetime.Cancel();
    client.Close();
    try { await disconnected; } catch (Exception) { }
    NLog.LogManager.Shutdown();
}
return resultCode;
