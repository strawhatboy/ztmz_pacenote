using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal sealed class KtProtonSession(KtProtonGame game, int pollInterval) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly object gate = new();
    private NetworkStream? stream;
    private TaskCompletionSource<KtProtonMessage>? injection;
    private string? injectionId;
    private TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool disposed;
    public bool Connected { get; private set; }
    public bool VoiceUnavailable { get; private set; }
    public bool TelemetryUnavailable { get; private set; }
    public string StatusKey { get; private set; } = game.Status("waitingForGame");
    public string? Error { get; private set; }

    public async Task RunAsync(IReadOnlySet<string> vocabulary, Action<KtProtonMessage?> snapshot,
        Action<LivePacenoteEvent> pacenote, CancellationToken cancellation)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
        var token = linked.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!game.IsAvailable) throw new FileNotFoundException("KT Proton bridge bundle is missing. Run build/build-linux-avalonia.sh.");
                var context = ProtonGameProcess.Find(game: game);
                if (context is null) { StatusKey = game.Status("waitingForGame"); await Task.Delay(1000, token); continue; }
                StatusKey = game.Status("connecting");
                Error = null;
                using var payload = context.PrepareRelay(KtProtonGame.RelayPath);
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var secret = ProtonRelayTransport.CreateToken();
                using var process = context.Start(payload.RelayPath, ((IPEndPoint)listener.LocalEndpoint).Port, secret);
                try
                {
                    using var client = await ProtonRelayTransport.AcceptUntilExitAsync(
                        deadline => AcceptAuthenticatedAsync(listener, secret, deadline, game.Id), process, TimeSpan.FromSeconds(45), token);
                    listener.Stop();
                    var connection = client.GetStream();
                    await KtProtonProtocol.WriteAsync(connection, new("configure")
                    {
                        GameId = game.Id,
                        Vocabulary = vocabulary.ToArray(),
                        PollIntervalMilliseconds = pollInterval
                    }, token);
                    lock (gate) stream = connection;
                    Error = null;
                    while (true)
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(30));
                        var message = await KtProtonProtocol.ReadAsync(connection, deadline.Token);
                        if (message.GameId != game.Id) throw new InvalidDataException("Relay game identity changed.");
                        switch (message.Kind)
                        {
                            case "snapshot": snapshot(message); break;
                            case "pacenote" when message.Pacenote is not null:
                                // Both processes share the host clock. Do not play
                                // queued calls after a suspend or stalled connection.
                                var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - message.CreatedAtMilliseconds;
                                if (age is >= 0 and <= 500)
                                {
                                    NLog.LogManager.GetCurrentClassLogger().Debug("KT Proton pacenote: {0}",
                                        string.IsNullOrEmpty(message.Pacenote.SystemSoundToken)
                                            ? message.Pacenote.Record?.RawText : message.Pacenote.SystemSoundToken);
                                    pacenote(message.Pacenote);
                                }
                                break;
                            case "status":
                                VoiceUnavailable = message.VoiceUnavailable;
                                TelemetryUnavailable = message.TelemetryUnavailable;
                                Connected = message.Connected;
                                if (message.Detail == "ready")
                                {
                                    StatusKey = game.Status("telemetryReady");
                                    lock (gate) ready.TrySetResult();
                                    NLog.LogManager.GetCurrentClassLogger().Info("KT Proton telemetry relay ready.");
                                }
                                else if (message.Detail == "waiting-for-game") StatusKey = game.Status("connecting");
                                else StatusKey = Connected ? game.Status("connected") : game.Status("telemetryReady");
                                break;
                            case "inject-result":
                                lock (gate) if (message.RequestId == injectionId) injection?.TrySetResult(message);
                                break;
                            case "error": throw new IOException(message.Detail ?? "KT relay failed.");
                            default: throw new InvalidDataException("Unexpected KT relay message.");
                        }
                    }
                }
                finally
                {
                    // Closing the TCP connection asks the relay to stop. Kill only
                    // our own runner if it fails to exit; never kill the game tree.
                    await ProtonRelayTransport.WaitForHelperExitAsync(process, TimeSpan.FromSeconds(3));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                StatusKey = game.Status("disconnected");
                Error = error.Message;
                NLog.LogManager.GetCurrentClassLogger().Warn(error, "KT Proton session disconnected.");
            }
            finally
            {
                lock (gate)
                {
                    stream = null;
                    if (ready.Task.IsCompleted) ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    injection?.TrySetException(new IOException(Error ?? "KT relay disconnected."));
                }
                Connected = false;
                VoiceUnavailable = TelemetryUnavailable = false;
                snapshot(null);
            }
            await Task.Delay(2000, token);
        }
    }

    internal static Task<TcpClient> AcceptAuthenticatedAsync(TcpListener listener, string secret, CancellationToken token, string? expectedGameId = null) =>
        ProtonRelayTransport.AcceptAuthenticatedAsync(listener, secret, KtProtonProtocol.ReadAsync,
            hello => hello.Kind == "hello" && (expectedGameId is null || hello.GameId == expectedGameId), hello => hello.Token, token);

    public async Task<GameIntegrationActionResult> InjectAsync(CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var entered = false;
        try
        {
            Task readyTask;
            lock (gate) readyTask = ready.Task;
            await readyTask.WaitAsync(TimeSpan.FromSeconds(45), linked.Token);
            if (VoiceUnavailable) return new(false, game.Status("unsupportedVoice"), MessageIsResourceKey: true);
            await writes.WaitAsync(linked.Token);
            entered = true;
            NetworkStream connection;
            TaskCompletionSource<KtProtonMessage> pending;
            lock (gate)
            {
                connection = stream ?? throw new IOException(Error ?? "KT Proton relay is not connected yet.");
                pending = injection = new(TaskCreationOptions.RunContinuationsAsynchronously);
                injectionId = Guid.NewGuid().ToString("N");
            }
            await KtProtonProtocol.WriteAsync(connection, new("inject") { RequestId = injectionId }, linked.Token);
            var result = await pending.Task.WaitAsync(TimeSpan.FromSeconds(25), linked.Token);
            return new(result.Succeeded, result.Detail ?? "KT bridge request completed.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) { return new(false, error.Message); }
        finally
        {
            if (entered)
            {
                lock (gate) { injection = null; injectionId = null; }
                writes.Release();
            }
        }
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
