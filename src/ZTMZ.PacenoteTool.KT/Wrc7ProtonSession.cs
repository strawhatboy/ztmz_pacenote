using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal sealed class Wrc7ProtonSession : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly object gate = new();
    private NetworkStream? stream;
    private TaskCompletionSource<Wrc7ProtonMessage>? injection;
    private string? injectionId;
    private bool disposed;
    public bool Connected { get; private set; }
    public string? Error { get; private set; }
    public static string RelayPath => Path.Combine(Wrc7.BridgeDirectory, "relay", "ZTMZ.Wrc7.ProtonRelay.exe");
    public static bool IsAvailable => File.Exists(RelayPath) &&
        File.Exists(Path.Combine(Wrc7.BridgeDirectory, "Wrc7BridgeAbsolute.dll")) &&
        File.Exists(Path.Combine(Wrc7.BridgeDirectory, "Wrc7BridgeAbsoluteInject.exe"));

    public async Task RunAsync(IReadOnlySet<string> vocabulary, Action<Wrc7Snapshot?> snapshot,
        Action<LivePacenoteEvent> pacenote, CancellationToken cancellation)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
        var token = linked.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!IsAvailable) throw new FileNotFoundException("WRC7 Proton bridge bundle is missing. Run build/build-linux-avalonia.sh.");
                var context = Wrc7ProtonProcess.Find();
                if (context is null) { await Task.Delay(1000, token); continue; }
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                using var process = context.Start(RelayPath, ((IPEndPoint)listener.LocalEndpoint).Port, secret);
                try
                {
                    using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
                    startup.CancelAfter(TimeSpan.FromSeconds(45));
                    using var client = await AcceptAuthenticatedAsync(listener, secret, startup.Token);
                    listener.Stop();
                    var connection = client.GetStream();
                    await Wrc7ProtonProtocol.WriteAsync(connection, new("configure") { Vocabulary = vocabulary.ToArray() }, token);
                    lock (gate) stream = connection;
                    Error = null;
                    while (true)
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(30));
                        var message = await Wrc7ProtonProtocol.ReadAsync(connection, deadline.Token);
                        switch (message.Kind)
                        {
                            case "snapshot": snapshot(message.Snapshot); break;
                            case "pacenote" when message.Pacenote is not null:
                                // Both processes share the host clock. Do not play
                                // queued calls after a suspend or stalled connection.
                                var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - message.CreatedAtMilliseconds;
                                if (age is >= 0 and <= 500) pacenote(message.Pacenote);
                                break;
                            case "status": Connected = message.Connected; break;
                            case "inject-result":
                                lock (gate) if (message.RequestId == injectionId) injection?.TrySetResult(message);
                                break;
                            case "error": throw new IOException(message.Detail ?? "WRC7 relay failed.");
                            default: throw new InvalidDataException("Unexpected WRC7 relay message.");
                        }
                    }
                }
                finally
                {
                    // Closing the TCP connection asks the relay to stop. Kill only
                    // our own runner if it fails to exit; never kill the game tree.
                    if (!process.HasExited)
                    {
                        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
                        catch (TimeoutException) { try { process.Kill(); } catch (InvalidOperationException) { } }
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                Error = error.Message;
                NLog.LogManager.GetCurrentClassLogger().Warn(error, "WRC7 Proton session disconnected.");
            }
            finally
            {
                lock (gate) { stream = null; injection?.TrySetException(new IOException(Error ?? "WRC7 relay disconnected.")); }
                Connected = false;
                snapshot(null);
            }
            await Task.Delay(2000, token);
        }
    }

    internal static async Task<TcpClient> AcceptAuthenticatedAsync(TcpListener listener, string secret, CancellationToken token)
    {
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var hello = await Wrc7ProtonProtocol.ReadAsync(client.GetStream(), timeout.Token);
                if (hello.Kind != "hello" || hello.Token is null ||
                    !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(hello.Token), System.Text.Encoding.UTF8.GetBytes(secret)))
                    throw new InvalidDataException("WRC7 relay authentication failed.");
                client.NoDelay = true;
                return client;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException)
            {
                client.Dispose();
                token.ThrowIfCancellationRequested();
            }
            catch { client.Dispose(); throw; }
        }
    }

    public async Task<GameIntegrationActionResult> InjectAsync(CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            NetworkStream connection;
            TaskCompletionSource<Wrc7ProtonMessage> pending;
            lock (gate)
            {
                connection = stream ?? throw new IOException(Error ?? "WRC7 Proton relay is not connected yet.");
                pending = injection = new(TaskCreationOptions.RunContinuationsAsynchronously);
                injectionId = Guid.NewGuid().ToString("N");
            }
            await Wrc7ProtonProtocol.WriteAsync(connection, new("inject") { RequestId = injectionId }, token);
            var result = await pending.Task.WaitAsync(TimeSpan.FromSeconds(25), token);
            return new(result.Succeeded, result.Detail ?? "WRC7 bridge request completed.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) { return new(false, error.Message); }
        finally { lock (gate) { injection = null; injectionId = null; } writes.Release(); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            stream?.Close();
        }
    }
}
