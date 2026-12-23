using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO.Pipes;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

/// <summary>
/// Receives pacenote calls from the optional in-process ACR bridge. The game never
/// connects to the network: the bridge is a local named-pipe client only.
/// </summary>
internal sealed class ACRLivePacenoteBridge : IDisposable
{
    internal const string PipeName = "ZTMZPacenote.ACR.Live.v1";
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly Action<LivePacenoteEvent> _publish;
    private readonly ACRPacenoteDisplayAssembler _displayAssembler = new();
    private readonly Action<GameState, Dictionary<string, object>?> _publishGameState;
    private readonly Action<CarDamageEvent> _publishCarDamage;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Channel<string> _messageQueue = Channel.CreateBounded<string>(new BoundedChannelOptions(256)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
        SingleWriter = true
    });
    private readonly Task _listenerTask;
    private readonly Task _messageProcessorTask;
    private readonly object _countdownLock = new();
    private CancellationTokenSource? _countdownCancellation;
    private Task? _countdownTask;
    private DateTime _lastCountdownGoAtUtc = DateTime.MinValue;
    private bool _hasObservedRaceLifecycle;
    private int _messageQueueOverflowLogged;

    private static readonly TimeSpan CountdownInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountdownGoDuplicateWindow = TimeSpan.FromSeconds(3);

    public ACRLivePacenoteBridge(
        Action<LivePacenoteEvent> publish,
        Action<GameState, Dictionary<string, object>?> publishGameState,
        Action<CarDamageEvent> publishCarDamage,
        bool listenForNamedPipe = true)
    {
        _publish = publish;
        _publishGameState = publishGameState;
        _publishCarDamage = publishCarDamage;
        _listenerTask = listenForNamedPipe ? Task.Run(ListenAsync) : Task.CompletedTask;
        _messageProcessorTask = Task.Run(ProcessMessagesAsync);
    }

    internal bool EnqueueMessage(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);
        return _messageQueue.Writer.TryWrite(line);
    }

    private async Task ListenAsync()
    {
        Logger.Info("ACR live-pacenote bridge listener started as {0}.", GetCurrentProcessIdentity());
        while (!_cancellation.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_cancellation.Token);

                using var reader = new StreamReader(pipe, leaveOpen: true);
                while (!_cancellation.IsCancellationRequested && pipe.IsConnected)
                {
                    var line = await reader.ReadLineAsync(_cancellation.Token);
                    if (line is null)
                    {
                        break;
                    }

                    if (_messageQueue.Writer.TryWrite(line))
                    {
                        Interlocked.Exchange(ref _messageQueueOverflowLogged, 0);
                    }
                    else if (Interlocked.Exchange(ref _messageQueueOverflowLogged, 1) == 0)
                    {
                        Logger.Warn("ACR live-pacenote bridge receive queue is full; dropping incoming messages until it recovers.");
                    }
                }
            }
            catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Logger.Warn(exception, "ACR live-pacenote bridge listener failed; retrying.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), _cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task ProcessMessagesAsync()
    {
        try
        {
            await foreach (var line in _messageQueue.Reader.ReadAllAsync(_cancellation.Token))
            {
                try
                {
                    Publish(line);
                }
                catch (Exception exception)
                {
                    Logger.Error(exception, "Failed to process an ACR live-pacenote bridge message.");
                }
            }
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
        }
    }

    private static string GetCurrentProcessIdentity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Environment.UserName;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return $"{identity.Name} (elevated={principal.IsInRole(WindowsBuiltInRole.Administrator)})";
        }
        catch
        {
            return "<unavailable>";
        }
    }

    private void Publish(string line)
    {
        ACRLivePacenoteMessage? message;
        try
        {
            message = JsonSerializer.Deserialize(line, AcrMessageJson.Default.ACRLivePacenoteMessage);
        }
        catch (JsonException exception)
        {
            Logger.Warn(exception, "Ignoring malformed ACR live-pacenote bridge message.");
            return;
        }

        if (message is null || message.Version != 1 || message.Tokens is not { Count: > 0 })
        {
            Logger.Warn("Ignoring unsupported ACR live-pacenote bridge message.");
            return;
        }

        var record = ACRPacenoteTokenTranslator.Translate(message.Tokens);
        if (record.Pacenotes.Count == 0 && !IsHandledSystemCue(message.Token ?? message.Tokens.FirstOrDefault()))
        {
            Logger.Warn(
                "ACR bridge received an unmapped PN resource: raw={0}, token={1}, placement={2}, variant={3}",
                message.RawSoundName ?? "<unknown>",
                message.Token ?? string.Join(", ", message.Tokens),
                message.Placement ?? "<unknown>",
                message.Variant ?? "<unknown>");
        }

        var eventId = string.IsNullOrWhiteSpace(message.Id) ? Guid.NewGuid().ToString("N") : message.Id;

        // If ZTMZ attaches after ACR has already started, the bridge will not
        // replay the earlier countdown resources. Attach to the active race
        // before forwarding the first mapped live pacenote so the core does
        // not discard it while still in Unknown.
        if (record.Pacenotes.Count > 0)
        {
            EnsureActiveRaceAttached();
        }

        var display = _displayAssembler.Append(record, message.Placement);
        _publish(new LivePacenoteEvent
        {
            Id = eventId,
            DisplayRecord = display.Record,
            DisplayGroupId = display.GroupId,
            StageId = message.StageId ?? string.Empty,
            Record = record,
            SourceResourceName = message.RawSoundName,
            SourceToken = message.Token,
            SourcePlacement = message.Placement,
            SourceVariant = message.Variant
        });

        PublishSystemCue(message, eventId);
    }

    private void PublishSystemCue(ACRLivePacenoteMessage message, string eventId)
    {
        var token = string.IsNullOrWhiteSpace(message.Token)
            ? message.Tokens.FirstOrDefault()
            : message.Token;
        if (string.Equals(token, "EventCountdown", StringComparison.OrdinalIgnoreCase))
        {
            StartCountdown(message, eventId);
        }
        else if (string.Equals(token, "EventCountdownGo", StringComparison.OrdinalIgnoreCase))
        {
            PublishCountdownGo();
        }
        else if (string.Equals(token, "StopAtMarshals", StringComparison.OrdinalIgnoreCase))
        {
            PublishRaceEnd(GameStateRaceEnd.Normal);
        }
        else if (IsDisqualifiedToken(token))
        {
            PublishRaceEnd(GameStateRaceEnd.Disqualified);
        }
        else if (string.Equals(token, "EventOutOfTrack", StringComparison.OrdinalIgnoreCase))
        {
            PublishSystemSound(message, $"{eventId}-out-of-track", "outtrack");
        }
        else if (string.Equals(token, "EventCollide", StringComparison.OrdinalIgnoreCase))
        {
            // FMOD variants select voice takes, not collision severity.
            PublishCollision();
        }
        else if (TryGetEventCountSound(token, out var systemSoundToken))
        {
            PublishSystemSound(message, $"{eventId}-count", systemSoundToken);
        }
    }

    private void StartCountdown(ACRLivePacenoteMessage source, string eventId)
    {
        CancellationTokenSource cancellation;
        lock (_countdownLock)
        {
            if (_countdownTask is { IsCompleted: false })
            {
                Logger.Debug("Ignoring duplicate ACR EventCountdown while the current countdown is active.");
                return;
            }

            _countdownCancellation?.Dispose();
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
            _countdownCancellation = cancellation;
            _hasObservedRaceLifecycle = true;
            _publishGameState(GameState.RaceBegin, null);
            _countdownTask = PublishCountdownAsync(source, eventId, cancellation);
        }
    }

    private void EnsureActiveRaceAttached()
    {
        if (_hasObservedRaceLifecycle)
        {
            return;
        }

        _hasObservedRaceLifecycle = true;
        Logger.Info("ACR live bridge attached after race start; emitting AdHocRaceBegin and Racing without countdown.");
        _publishGameState(GameState.AdHocRaceBegin, null);
        _publishGameState(GameState.Racing, null);
    }

    private async Task PublishCountdownAsync(ACRLivePacenoteMessage source, string eventId, CancellationTokenSource cancellation)
    {
        try
        {
            Logger.Info("ACR EventCountdown received; publishing ZTMZ countdown 5 to 1.");
            var started = Stopwatch.GetTimestamp();
            for (var number = 5; number >= 1; --number)
            {
                var due = CountdownInterval * (5 - number);
                var remaining = due - Stopwatch.GetElapsedTime(started);
                while (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, cancellation.Token);
                    remaining = due - Stopwatch.GetElapsedTime(started);
                }
                cancellation.Token.ThrowIfCancellationRequested();
                // After a scheduler stall, do not rapidly replay obsolete numbers.
                if (Stopwatch.GetElapsedTime(started) - due >= CountdownInterval) continue;
                _publish(CreateSystemSoundEvent(
                    source,
                    $"{eventId}-countdown-{number}",
                    Constants.SYSTEM_COUNTDOWNS[number - 1],
                    isSequential: false));

            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to publish the ZTMZ countdown for ACR.");
        }
        finally
        {
            lock (_countdownLock)
            {
                if (ReferenceEquals(_countdownCancellation, cancellation))
                {
                    _countdownCancellation = null;
                    _countdownTask = null;
                }
            }

            cancellation.Dispose();
        }
    }

    private void PublishCountdownGo()
    {
        var joinedAfterCountdown = false;
        lock (_countdownLock)
        {
            var now = DateTime.UtcNow;
            if (now - _lastCountdownGoAtUtc < CountdownGoDuplicateWindow)
            {
                Logger.Debug("Ignoring duplicate ACR EventCountdownGo resource.");
                return;
            }

            _lastCountdownGoAtUtc = now;
            _countdownCancellation?.Cancel();
            joinedAfterCountdown = !_hasObservedRaceLifecycle;
        }

        if (joinedAfterCountdown)
        {
            // ZTMZ can attach after EventCountdown but before EventCountdownGo.
            // Treat this as a late join so the core initializes its active-race
            // state without replaying either the countdown or Go.
            EnsureActiveRaceAttached();
            return;
        }

        _hasObservedRaceLifecycle = true;
        Logger.Info("ACR EventCountdownGo received; emitting ZTMZ Racing state.");
        _publishGameState(GameState.Racing, null);
    }

    private void PublishRaceEnd(GameStateRaceEnd? finishState)
    {
        var parameters = finishState is null
            ? null
            : new Dictionary<string, object>
            {
                [GameStateRaceEndProperty.FINISH_STATE] = finishState.Value
            };
        Logger.Info(
            "ACR ending resource received; emitting ZTMZ RaceEnd state with finish state {0}.",
            finishState?.ToString() ?? "Unknown");
        _publishGameState(GameState.RaceEnd, parameters);
    }

    private void PublishSystemSound(ACRLivePacenoteMessage source, string eventId, string systemSoundToken)
    {
        Logger.Info("ACR {0} received; playing ZTMZ sound {1}.", source.Token, systemSoundToken);
        _publish(CreateSystemSoundEvent(source, eventId, systemSoundToken, isSequential: false));
    }

    private void PublishCollision()
    {
        Logger.Info("ACR EventCollide received; publishing a medium collision event.");
        _publishCarDamage(new CarDamageEvent
        {
            DamageType = CarDamage.Collision,
            Parameters = new Dictionary<string, object>
            {
                [CarDamageConstants.SEVERITY] = (int)CollisionSeverity.Medium
            }
        });
    }

    private static bool TryGetEventCountSound(string? token, out string systemSoundToken)
    {
        systemSoundToken = string.Empty;
        if (token is null || !token.StartsWith("EventCount", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(token["EventCount".Length..], out var count) || count is < 1 or > 5)
        {
            return false;
        }

        systemSoundToken = Constants.SYSTEM_COUNTDOWNS[count - 1];
        return true;
    }

    private static bool IsHandledSystemCue(string? token)
    {
        return string.Equals(token, "EventCountdown", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "EventCountdownGo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "StopAtMarshals", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "EventOutOfTrack", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "EventCollide", StringComparison.OrdinalIgnoreCase)
            || TryGetEventCountSound(token, out _)
            || IsDisqualifiedToken(token);
    }

    private static bool IsDisqualifiedToken(string? token)
    {
        return string.Equals(token, "EventDisqualified", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "EventDisqualified1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "EventDisqualified2", StringComparison.OrdinalIgnoreCase);
    }

    private static LivePacenoteEvent CreateSystemSoundEvent(
        ACRLivePacenoteMessage source,
        string eventId,
        string systemSoundToken,
        bool isSequential)
    {
        return new LivePacenoteEvent
        {
            Id = eventId,
            StageId = source.StageId ?? string.Empty,
            SourceResourceName = source.RawSoundName ?? string.Empty,
            SourceToken = source.Token ?? string.Empty,
            SourcePlacement = source.Placement ?? string.Empty,
            SourceVariant = source.Variant ?? string.Empty,
            SystemSoundToken = systemSoundToken,
            SystemSoundSequential = isSequential
        };
    }

    public void Dispose()
    {
        CancellationTokenSource? countdownCancellation;
        lock (_countdownLock)
        {
            countdownCancellation = _countdownCancellation;
            _countdownCancellation = null;
            _countdownTask = null;
        }
        countdownCancellation?.Cancel();

        _cancellation.Cancel();
        _messageQueue.Writer.TryComplete();
        try
        {
            Task.WaitAll(new[] { _listenerTask, _messageProcessorTask }, TimeSpan.FromSeconds(1));
        }
        catch (AggregateException exception) when (exception.InnerExceptions.All(inner => inner is OperationCanceledException))
        {
        }
        countdownCancellation?.Dispose();
        _cancellation.Dispose();
    }

    internal sealed class ACRLivePacenoteMessage
    {
        public int Version { get; init; }
        public string Id { get; init; } = string.Empty;
        public string? StageId { get; init; }
        public List<string> Tokens { get; init; } = new();
        public string? RawSoundName { get; init; }
        public string? Token { get; init; }
        public string? Placement { get; init; }
        public string? Variant { get; init; }
    }
}

internal static class ACRPacenoteTokenTranslator
{
    public static PacenoteRecord Translate(IEnumerable<string> sourceTokens)
    {
        var source = sourceTokens.ToArray();
        var vocabulary = ZTMZ.PacenoteTool.Base.Script.ScriptResource.LoadedInstance?.FilenameToIdDict;
        IEnumerable<string> distances = vocabulary is { Count: > 0 }
            ? vocabulary.Keys : ZTMZ.PacenoteTool.Base.Script.PacenoteDistance.StandardTokens;
        var record = new PacenoteRecord { RawText = string.Join(" ", source) };
        foreach (var token in source)
        {
            if (!ACRPacenoteTokenMap.TryMap(token, distances, out var translated)) continue;
            foreach (var name in translated) record.Pacenotes.Add(new Pacenote { Note = name });
        }
        return record;
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ACRLivePacenoteBridge.ACRLivePacenoteMessage))]
[JsonSerializable(typeof(ACRBridgeManifest))]
internal partial class AcrMessageJson : JsonSerializerContext { }
