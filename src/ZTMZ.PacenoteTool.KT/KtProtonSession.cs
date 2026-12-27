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
    private volatile object? connectionId;
    public object? ConnectionId => connectionId;
    public bool Connected => connectionId != null;
    public KtVoiceFailure VoiceFailure { get; private set; }
    public bool VoiceUnavailable => VoiceFailure != KtVoiceFailure.None;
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
                                ApplyStatus(message);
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
                    // Invalidate queued calls and the old stage before waiting for the helper.
                    try { Disconnect(snapshot); }
                    finally { await ProtonRelayTransport.WaitForHelperExitAsync(process, TimeSpan.FromSeconds(3)); }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                StatusKey = game.Status("disconnected");
                Error = error.Message;
                NLog.LogManager.GetCurrentClassLogger().Warn(error, "KT Proton session disconnected.");
            }
            await Task.Delay(2000, token);
        }
    }

    private void Disconnect(Action<KtProtonMessage?> snapshot)
    {
        lock (gate)
        {
            if (stream == null) return;
            stream = null;
            connectionId = null;
            VoiceFailure = KtVoiceFailure.None;
            TelemetryUnavailable = false;
            StatusKey = game.Status("disconnected");
            if (ready.Task.IsCompleted) ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            injection?.TrySetException(new IOException("KT relay disconnected."));
        }
        snapshot(null);
    }

    internal void ApplyStatus(KtProtonMessage message)
    {
        VoiceFailure = message.VoiceUnavailable && message.VoiceFailure == KtVoiceFailure.None
            ? KtVoiceFailure.Unsupported : message.VoiceFailure;
        TelemetryUnavailable = message.TelemetryUnavailable;
        // The relay emits a connected status on each new pipe handshake,
        // even if it reconnects between two consecutive telemetry polls.
        if (!message.Connected || VoiceUnavailable) connectionId = null;
        else if (connectionId == null || message.Detail != "ready") connectionId = new object();

        StatusKey = KtSessionStatus.FailureKey(game, VoiceFailure) ?? game.Status(
            Connected ? (TelemetryUnavailable ? "voiceOnly" : "connected") :
            message.Detail == "waiting-for-game" ? "connecting" : "telemetryReady");
        if (message.Detail == "ready")
        {
            lock (gate) ready.TrySetResult();
            NLog.LogManager.GetCurrentClassLogger().Info("KT Proton relay ready.");
        }
    }

    internal GameIntegrationActionResult ConnectionResult(KtProtonMessage result) =>
        result.Succeeded
            ? new(true, game.Status(TelemetryUnavailable ? "voiceOnly" : "connected"), MessageIsResourceKey: true)
            : new(false, result.Detail ?? game.Status("disconnected"), MessageIsResourceKey: result.Detail == null);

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
            if (VoiceUnavailable) return new(false, StatusKey, MessageIsResourceKey: true);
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
            return ConnectionResult(result);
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
            connectionId = null;
            lifetime.Cancel();
            stream?.Close();
        }
    }
}
