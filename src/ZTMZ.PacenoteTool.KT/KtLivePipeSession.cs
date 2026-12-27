using System.IO.Pipes;
using System.Text;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

/// <summary>Shared KT sound transport; decoding and catalog/mode choices belong to each game.</summary>
internal sealed class KtLivePipeSession : IDisposable
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task worker;
    private volatile TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Ready => ready;
    public object? ConnectionId
    {
        get
        {
            var current = ready;
            return current.Task.IsCompletedSuccessfully && !cancellation.IsCancellationRequested ? current : null;
        }
    }
    public bool Connected => ConnectionId != null;
    public string? Error { get; private set; }
    private volatile KtVoiceFailure failure;
    public KtVoiceFailure Failure => failure;

    public KtLivePipeSession(string game, int pid, Func<Action<long, string>> createDecoder,
        Action<LivePacenoteEvent> publish, bool rejectMalformed = true)
    {
        worker = Task.Run(async () =>
        {
            var initializing = true;
            try
            {
                var decode = createDecoder();
                initializing = false;
                while (!cancellation.IsCancellationRequested)
                {
                    await using var pipe = new NamedPipeServerStream($"ZTMZ.{game}.Live.v1.{pid}", PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    try
                    {
                        await pipe.WaitForConnectionAsync(cancellation.Token);
                        using var reader = new StreamReader(pipe, Encoding.UTF8);
                        if (await ReadLineAsync(reader, cancellation.Token) != "READY")
                            throw new InvalidDataException($"Missing {game} READY handshake");
                        Ready.TrySetResult();
                        Log.Info("{0} bridge ready for process {1}", game, pid);
                        while (await ReadLineAsync(reader, cancellation.Token) is { } line)
                        {
                            if (line.StartsWith("STATS ", StringComparison.Ordinal) || line.StartsWith("DROPPED ", StringComparison.Ordinal))
                            {
                                if (line.StartsWith("DROPPED ", StringComparison.Ordinal) ||
                                    (line.StartsWith("STATS dropped=", StringComparison.Ordinal) &&
                                     line != "STATS dropped=0" && line != "STATS dropped=0 countdown=1"))
                                    Log.Warn("{0} bridge: {1}", game, line);
                                else Log.Debug("{0} bridge: {1}", game, line);
                                continue;
                            }
                            var fields = line.Split('\t', 2);
                            if (fields.Length != 2 || !long.TryParse(fields[0], out var tick))
                            {
                                if (rejectMalformed) throw new InvalidDataException($"Invalid {game} sound record");
                                continue;
                            }
                            var age = Environment.TickCount64 - tick;
                            if (age is < 0 or > 500) { Log.Debug("Discarding stale {0} voice: {1} ms", game, age); continue; }
                            if (TryGetCountdownSound(fields[1], out var sound))
                            {
                                publish(new LivePacenoteEvent { Id = $"{pid}:{tick}:countdown", SourceResourceName = fields[1],
                                    SystemSoundToken = sound, SystemSoundSequential = false });
                            }
                            else decode(tick, fields[1]);
                        }
                    }
                    catch (IOException error) { Log.Debug(error, "{0} bridge disconnected; awaiting reconnection", game); }
                    catch (InvalidDataException error) { Log.Warn(error, "Rejected {0} bridge connection", game); }
                    finally
                    {
                        // The next client needs its own READY. A malformed first
                        // handshake must leave the original waiter in place.
                        if (ready.Task.IsCompletedSuccessfully)
                            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { Ready.TrySetCanceled(); }
            catch (Exception error)
            {
                Error = error.Message;
                failure = initializing ? KtVoiceFailure.Definitions : KtVoiceFailure.Receiver;
                Ready.TrySetException(error);
                Log.Error(error, "{0} bridge session failed", game);
            }
            finally { ready.TrySetCanceled(); }
        });
    }

    internal static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken token)
    {
        var text = new StringBuilder();
        var character = new char[1];
        while (await reader.ReadAsync(character.AsMemory(), token) != 0)
        {
            if (character[0] == '\n') return text.ToString().TrimEnd('\r');
            if (text.Length == 1024) throw new InvalidDataException("Oversized KT bridge message");
            text.Append(character[0]);
        }
        if (text.Length != 0) throw new InvalidDataException("Truncated KT bridge message");
        return null;
    }

    internal static bool TryGetCountdownSound(string resource, out string token)
    {
        const string prefix = "ztmz:/countdown/";
        token = string.Empty;
        if (!resource.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(resource.AsSpan(prefix.Length), out var number) || number < 0 || number > 5) return false;
        token = number == 0 ? Constants.SYSTEM_GO : Constants.SYSTEM_COUNTDOWNS[number - 1];
        return true;
    }

    public void Dispose()
    {
        cancellation.Cancel();
        _ = worker.ContinueWith(_ => cancellation.Dispose(), TaskScheduler.Default);
    }
}
