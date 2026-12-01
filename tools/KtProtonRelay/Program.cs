using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using ZTMZ.PacenoteTool.KT;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Run this Windows relay inside the selected game's Proton prefix.");
if (args.Length is < 3 or > 4 || !int.TryParse(args[1], out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: ZTMZ.Kt.ProtonRelay <wrc7|wrc9|wrcg> <port> <token> [--probe-only]");
    return 64;
}
var game = KtProtonGame.FromId(args[0]);
var probe = args.Length == 4 && args[3] == "--probe-only";
if (args.Length == 4 && !probe) return 64;
using var lifetime = new CancellationTokenSource();
using var client = new TcpClient { NoDelay = true };
await client.ConnectAsync(IPAddress.Loopback, port, lifetime.Token);
var stream = client.GetStream();
await KtProtonProtocol.WriteAsync(stream, new("hello") { Token = args[2], GameId = game.Id }, lifetime.Token);
using var setupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var setup = await KtProtonProtocol.ReadAsync(stream, setupTimeout.Token);
if (setup.Kind != "configure" || setup.GameId != game.Id || setup.Vocabulary is null) throw new InvalidDataException("Expected KT relay configuration.");
if (probe)
{
    await KtProtonProtocol.WriteAsync(stream, new("status") { GameId = game.Id, Detail = "probe-ready" }, lifetime.Token);
    return 0;
}

// Bound the queue so a stalled host cannot accumulate old pacenotes indefinitely.
var outgoing = Channel.CreateBounded<KtProtonMessage>(new BoundedChannelOptions(64) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
void Send(KtProtonMessage message)
{
    if (!outgoing.Writer.TryWrite(message with { GameId = game.Id })) lifetime.Cancel();
}
var writer = Task.Run(async () =>
{
    try
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(lifetime.Token))
            await KtProtonProtocol.WriteAsync(stream, message, lifetime.Token);
    }
    finally { lifetime.Cancel(); }
});
var commands = Channel.CreateBounded<KtProtonMessage>(1);
var reader = Task.Run(async () =>
{
    try
    {
        while (true)
        {
            var command = await KtProtonProtocol.ReadAsync(stream, lifetime.Token);
            if (command.Kind != "inject" || string.IsNullOrEmpty(command.RequestId)) throw new InvalidDataException("Unexpected KT relay command.");
            await commands.Writer.WriteAsync(command, lifetime.Token);
        }
    }
    finally { lifetime.Cancel(); }
});
try
{
    var processes = Process.GetProcessesByName(game.Executable);
    if (processes.Length != 1)
    {
        foreach (var candidate in processes) candidate.Dispose();
        throw new IOException($"Expected one {game.Executable} process in this Proton prefix.");
    }
    using var process = processes[0];
    using var session = await RelayGameSession.OpenAsync(game, process,
        setup.Vocabulary.ToHashSet(StringComparer.Ordinal), Send, lifetime.Token);
    var pollInterval = Math.Clamp(setup.PollIntervalMilliseconds ?? 50, 1, 1000);
    Task? injection = null;
    var connected = false;
    Send(new("status") { Detail = "ready" });
    try
    {
        while (!process.HasExited && !lifetime.IsCancellationRequested)
        {
            if (commands.Reader.TryRead(out var command))
            {
                if (injection is { IsCompleted: false }) Send(new("inject-result") { RequestId = command.RequestId, Detail = "KT injection is already in progress." });
                else injection = InjectAsync(process, session, command.RequestId!, lifetime.Token);
            }
            if (connected != session.Connected)
            {
                connected = session.Connected;
                Send(new("status") { Connected = connected });
            }
            Send(session.Read());
            await Task.Delay(pollInterval, lifetime.Token);
        }
    }
    finally
    {
        lifetime.Cancel();
        if (injection is not null) await injection;
    }
}
catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    Send(new("error") { Detail = error.Message });
}
finally
{
    outgoing.Writer.TryComplete();
    try { await writer.WaitAsync(TimeSpan.FromSeconds(3)); } catch (Exception) { }
    lifetime.Cancel();
    client.Close();
    try { await reader; } catch (Exception) { }
}
return 0;

async Task InjectAsync(Process process, RelayGameSession session, string requestId, CancellationToken token)
{
    try
    {
        if (!session.Connected)
        {
            session.VerifyInjection();
            var injectorPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", game.BridgeFolder, game.Injector));
            var start = new ProcessStartInfo(injectorPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(process.Id.ToString());
            using var injector = Process.Start(start) ?? throw new IOException("KT injector failed to start.");
            var output = injector.StandardOutput.ReadToEndAsync(token);
            var errors = injector.StandardError.ReadToEndAsync(token);
            try { await injector.WaitForExitAsync(token); }
            finally
            {
                // Stop only our injector when the host disconnects mid-request.
                if (!injector.HasExited)
                {
                    try { injector.Kill(); } catch (InvalidOperationException) { }
                }
            }
            var detail = await output + await errors;
            if (injector.ExitCode != 0) throw new IOException(detail);
            await session.Ready.WaitAsync(TimeSpan.FromSeconds(15), token);
        }
        Send(new("inject-result") { RequestId = requestId, Succeeded = true, Detail = "KT Proton bridge connected." });
    }
    catch (Exception error) { Send(new("inject-result") { RequestId = requestId, Detail = error.Message }); }
}
