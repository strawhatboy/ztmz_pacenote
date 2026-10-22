using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using ZTMZ.PacenoteTool.KT;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Run this Windows relay inside WRC7's Proton prefix.");
if (args.Length is < 2 or > 3 || !int.TryParse(args[0], out var port) || port is < 1 or > 65535)
{
    Console.Error.WriteLine("Usage: ZTMZ.Wrc7.ProtonRelay <port> <token> [--probe-only]");
    return 64;
}
var probe = args.Length == 3 && args[2] == "--probe-only";
using var lifetime = new CancellationTokenSource();
using var client = new TcpClient { NoDelay = true };
await client.ConnectAsync(IPAddress.Loopback, port, lifetime.Token);
var stream = client.GetStream();
await Wrc7ProtonProtocol.WriteAsync(stream, new("hello") { Token = args[1] }, lifetime.Token);
using var setupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var setup = await Wrc7ProtonProtocol.ReadAsync(stream, setupTimeout.Token);
if (setup.Kind != "configure" || setup.Vocabulary is null) throw new InvalidDataException("Expected WRC7 relay configuration.");
if (probe)
{
    await Wrc7ProtonProtocol.WriteAsync(stream, new("status") { Detail = "probe-ready" }, lifetime.Token);
    return 0;
}

// Bound the queue so a stalled host cannot accumulate old pacenotes indefinitely.
var outgoing = Channel.CreateBounded<Wrc7ProtonMessage>(new BoundedChannelOptions(64) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
void Send(Wrc7ProtonMessage message)
{
    if (!outgoing.Writer.TryWrite(message)) lifetime.Cancel();
}
var writer = Task.Run(async () =>
{
    try
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(lifetime.Token))
            await Wrc7ProtonProtocol.WriteAsync(stream, message, lifetime.Token);
    }
    finally { lifetime.Cancel(); }
});
var commands = Channel.CreateBounded<Wrc7ProtonMessage>(1);
var reader = Task.Run(async () =>
{
    try
    {
        while (true)
        {
            var command = await Wrc7ProtonProtocol.ReadAsync(stream, lifetime.Token);
            if (command.Kind != "inject" || string.IsNullOrEmpty(command.RequestId)) throw new InvalidDataException("Unexpected WRC7 relay command.");
            await commands.Writer.WriteAsync(command, lifetime.Token);
        }
    }
    finally { lifetime.Cancel(); }
});
try
{
    var processes = Process.GetProcessesByName("WRC7");
    using var process = processes.FirstOrDefault() ?? throw new IOException("WRC7 is no longer running.");
    foreach (var other in processes.Skip(1)) other.Dispose();
    Wrc7MemorySession? memory = null;
    while (!process.HasExited && !lifetime.IsCancellationRequested)
    {
        try
        {
            var modules = process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (modules.Contains("physx64_s.dll") && modules.Contains("fmodstudio64.dll"))
            {
                memory = new Wrc7MemorySession(process); // Includes the existing exact executable hash check.
                break;
            }
        }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 299 or 6 or 87) { }
        Send(new("status") { Detail = "waiting-for-game" });
        await Task.Delay(500, lifetime.Token);
    }
    using var session = memory ?? throw new IOException("WRC7 exited before its modules became ready.");
    using var live = new Wrc7LiveSession(process.Id, session.Pacenotes, setup.Vocabulary.ToHashSet(StringComparer.Ordinal),
        session.ReadPacenoteModes, pacenote => Send(new("pacenote") { Pacenote = pacenote }));
    Task? injection = null;
    var connected = false;
    Send(new("status") { Detail = "ready" });
    while (!process.HasExited && !lifetime.IsCancellationRequested)
    {
        if (commands.Reader.TryRead(out var command))
        {
            if (injection is { IsCompleted: false }) Send(new("inject-result") { RequestId = command.RequestId, Detail = "WRC7 injection is already in progress." });
            else injection = InjectAsync(process, live, command.RequestId!, lifetime.Token);
        }
        if (connected != live.Connected)
        {
            connected = live.Connected;
            Send(new("status") { Connected = connected });
        }
        Send(new("snapshot") { Snapshot = session.Read() });
        await Task.Delay(50, lifetime.Token);
    }
    lifetime.Cancel();
    if (injection is not null) await injection;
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

async Task InjectAsync(Process game, Wrc7LiveSession live, string requestId, CancellationToken token)
{
    try
    {
        if (!live.Connected)
        {
            _ = Wrc7MemorySession.Verify(game);
            var injectorPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Wrc7BridgeAbsoluteInject.exe"));
            var start = new ProcessStartInfo(injectorPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(game.Id.ToString());
            using var injector = Process.Start(start) ?? throw new IOException("WRC7 injector failed to start.");
            var output = injector.StandardOutput.ReadToEndAsync(token);
            var errors = injector.StandardError.ReadToEndAsync(token);
            await injector.WaitForExitAsync(token);
            var detail = await output + await errors;
            if (injector.ExitCode != 0) throw new IOException(detail);
            await live.Ready.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
        }
        Send(new("inject-result") { RequestId = requestId, Succeeded = true, Detail = "WRC7 Proton bridge connected." });
    }
    catch (Exception error) { Send(new("inject-result") { RequestId = requestId, Detail = error.Message }); }
}
