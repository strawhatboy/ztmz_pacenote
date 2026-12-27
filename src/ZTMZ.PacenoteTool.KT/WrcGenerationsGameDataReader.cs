using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsGameDataReader : IGameDataReader, ILivePacenoteAvailability, IDisposable
{
    private volatile WrcGenerationsLiveSession? live;
    private volatile KtProtonSession? proton;
    private CancellationTokenSource? protonLifetime;
    private Task? protonWorker;
    private System.Threading.Timer? memoryPoll;
    private System.Threading.Timer? availabilityTimer;
    private volatile IGame? activeGame;
    private int memoryPollInterval;
    private long lastMemoryFrame = long.MinValue;
    private int silentTicks;
    private bool available;
    public bool RequiresRunningGame => true;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action? onCarReset { add { } remove { } }

    public bool BridgeConnected => live?.Connected == true || proton?.Connected == true;
    public object? LivePacenoteSession => ControlsEnabled(activeGame) ? live?.ConnectionId ?? proton?.ConnectionId : null;
    public bool CanPlayWithoutTelemetry => AllowsVoiceOnlyPlayback(activeGame, BridgeConnected);

    internal bool AllowsVoiceOnlyPlayback(IGame? game, bool connected) =>
        connected && ControlsEnabled(game) && state == GameState.Unknown && !HasFreshTelemetry();

    private static bool ControlsEnabled(IGame? game) =>
        game?.GameConfigurations.TryGetValue(WrcGenerationsConfig.Name, out var config) == true &&
        config is WrcGenerationsConfig { ControlsEnabled: true };

    public string? BridgeError => proton?.Error ?? live?.Error;
    internal string? ProtonStatusKey => proton?.StatusKey;
    internal string? VoiceFailureKey => KtSessionStatus.FailureKey(KtProtonGame.Generations,
        proton?.VoiceFailure ?? live?.Failure ?? KtVoiceFailure.None);
    internal string StatusKey => VoiceFailureKey ?? ResolveStatusKey(BridgeConnected);
    internal string ResolveStatusKey(bool connected)
    {
        if (!connected) return ProtonStatusKey ?? "game.wrcg.disconnected";
        return metadataIncompatible || proton?.TelemetryUnavailable == true ? "game.wrcg.voiceOnly" : "game.wrcg.connected";
    }

    internal Task<GameIntegrationActionResult> InjectProtonAsync(CancellationToken token) => proton?.InjectAsync(token)
        ?? Task.FromResult(new GameIntegrationActionResult(false, "WRCG Proton receiver is not initialized."));
    public event Action<LivePacenoteEvent>? onLivePacenote;
    private long lastProgress;
    private readonly Func<long> clock;
    private readonly object dataLock = new();
    private IWrcGenerationsSessionSource? metadata;
    private WrcGenerationsSessionSnapshot? snapshot;
    private volatile bool metadataIncompatible;
    private bool metadataLoading, resultArmed;
    private long nextDiscovery, lifetime, runGeneration;
    private float? pendingFinish;
    private float rawLapTime;
    private readonly KtMechanicalDamageEvents damageEvents = new();
    private int? livePenaltyMilliseconds;
    private float? publishedFinishTime;
    private int invalidSilentSessionTicks;
    private string pendingIdentity = string.Empty;
    private string? preparedIdentity;
    private (string Identity, ulong? Race, ulong Timer)? runningAttempt;
    private bool retirementPublished;
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    public WrcGenerationsGameDataReader(Func<long>? monotonicMilliseconds = null) => clock = monotonicMilliseconds ?? (() => Environment.TickCount64);
    internal WrcGenerationsGameDataReader(IWrcGenerationsSessionSource source, Func<long>? monotonicMilliseconds = null)
        : this(monotonicMilliseconds) => metadata = source;

    public bool Initialize(IGame game)
    {
        long generation;
        lock (dataLock)
        {
            if (activeGame is not null || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux())) return false;
            activeGame = game;
            memoryPollInterval = MemoryGameConfig.PollIntervalMilliseconds(game, WrcGenerations.DefaultMemoryRate);
            generation = ++lifetime;
            if (OperatingSystem.IsWindows())
                memoryPoll = new System.Threading.Timer(_ => PollMemory(generation), null, 0, memoryPollInterval);
            else
                StartProton(game);
            availabilityTimer = new System.Threading.Timer(_ => CheckAvailability(generation), null, 1000, 1000);
        }
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessesByName("WRCG").FirstOrDefault();
                if (process?.MainModule?.FileName is { } executable)
                {
                    lock (dataLock)
                        if (generation == lifetime) EnsureBridgeSession(process.Id, Path.GetDirectoryName(executable)!);
                }
            }
            catch (Exception error) { NLog.LogManager.GetCurrentClassLogger().Warn(error, "WRCG bridge discovery failed; telemetry and bridge availability are tracked separately"); }
        }
        return true;
    }

    private void StartProton(IGame game)
    {
        lock (dataLock)
        {
            if (protonLifetime is not null) return;
            var cancellation = protonLifetime = new CancellationTokenSource();
            var previous = protonWorker;
            var source = new KtProtonGenerationsSource();
            metadata = source;
            var relay = proton = new KtProtonSession(KtProtonGame.Generations, memoryPollInterval);
            protonWorker = Task.Run(async () =>
            {
                try
                {
                    if (previous is not null) await previous;
                    await relay.RunAsync(Base.Script.ScriptResource.Instance.FilenameToIdDict.Keys.ToHashSet(StringComparer.Ordinal),
                        message =>
                        {
                            lock (dataLock)
                            {
                                if (protonLifetime != cancellation || cancellation.IsCancellationRequested) return;
                                ApplyProtonMessage(source, message);
                            }
                        }, evt =>
                        {
                            lock (dataLock)
                                if (protonLifetime == cancellation && !cancellation.IsCancellationRequested && ControlsEnabled(game))
                                    onLivePacenote?.Invoke(evt);
                        }, cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception error) { Log.Error(error, "WRCG Proton telemetry relay stopped"); }
                finally
                {
                    relay.Dispose(); source.Dispose();
                    lock (dataLock)
                    {
                        if (protonLifetime == cancellation) { protonLifetime = null; proton = null; }
                        cancellation.Dispose();
                    }
                }
            });
        }
    }

    internal void ApplyProtonMessage(KtProtonGenerationsSource source, KtProtonMessage? message)
    {
        source.Update(message?.Generations);
        // Only a null message ends the relay session. A missing sample during
        // a race still gets the normal grace period in CheckTelemetrySilence.
        if (message is null)
        {
            ClearStage();
            silentTicks = 0;
            RefreshAvailability();
        }
        else if (message.Generations?.Snapshot is { } session)
        {
            ProcessMemoryFrame(session, message.Generations.Telemetry);
        }
    }

    internal Task EnsureBridgeSession(int pid, string directory)
    {
        lock (dataLock)
        {
            if (live?.Error is not null) { live.Dispose(); live = null; }
            if (live is null)
            {
                // The pipe worker can still be finishing a callback after disposal.
                WrcGenerationsLiveSession? owner = null;
                live = owner = new WrcGenerationsLiveSession(pid, directory, evt =>
                {
                    lock (dataLock)
                    {
                        if (live != owner || !ControlsEnabled(activeGame)) return;
                        Log.Debug("WRCG live dispatch: resource={0}, state={1}, lapTime={2}, distance={3}",
                            evt.SourceResourceName, GameState, CurrentGameData.LapTime, CurrentGameData.LapDistance);
                        onLivePacenote?.Invoke(evt);
                    }
                });
            }
            return live.Ready.Task;
        }
    }
    private volatile GameState state;
    private readonly GameStageVisit stageVisit = new();
    public GameState GameState
    {
        get => state;
        set
        {
            if (state == value) return;
            var previous = state;
            state = value;
            if (value != GameState.Racing) damageEvents.Reset();
            var change = new GameStateChangeEvent { LastGameState = previous, NewGameState = value };
            stageVisit.MarkStart(change);
            onGameStateChanged?.Invoke(change);
        }
    }
    public GameData LastGameData { get; set; }
    public GameData CurrentGameData { get; set; }
    public string TrackName => Volatile.Read(ref snapshot)?.Track ?? string.Empty;
    public string CarName => Volatile.Read(ref snapshot)?.Car ?? string.Empty;
    public string CarClass => Volatile.Read(ref snapshot)?.CarClass ?? string.Empty;
    public event Action<GameData, GameData>? onNewGameData;
    public event Action<GameStateChangeEvent>? onGameStateChanged;
    public event Action<CarDamageEvent>? onCarDamaged;

    private bool HasFreshTelemetry()
    {
        // The first frame may precede the availability timer by up to one second.
        var last = Volatile.Read(ref lastMemoryFrame);
        if (last == long.MinValue) return false;
        var age = clock() - last;
        return age >= 0 && age < Math.Max(2000, 3 * memoryPollInterval);
    }

    private void CheckAvailability(long generation)
    {
        lock (dataLock)
        {
            if (activeGame is null || generation != lifetime) return;
            try { CheckTelemetrySilence(); }
            catch (Exception error) { Log.Warn(error, "WRCG session status unavailable"); }
            RefreshAvailability();
        }
    }

    internal void RefreshAvailability()
    {
        var fresh = HasFreshTelemetry();
        if (available == fresh) return;
        available = fresh;
        onGameDataAvailabilityChanged?.Invoke(fresh);
    }

    private void PollMemory(long generation)
    {
        if (!Monitor.TryEnter(dataLock)) return;
        try
        {
            if (generation != lifetime || activeGame is null) return;
            if (metadata is null)
            {
                BeginMetadataDiscovery();
                return;
            }
            var session = metadata.Read();
            if (session is null) return;
            ProcessMemoryFrame(session, session.NativeResult?.Retired == true ? null : metadata.ReadTelemetry(session));
        }
        catch (Exception error) { Log.Warn(error, "WRCG memory telemetry sample failed"); }
        finally { Monitor.Exit(dataLock); }
    }

    internal void ProcessMemoryFrame(WrcGenerationsSessionSnapshot session, WrcGenerationsMemoryFrame? frame)
    {
        if (frame is null || session.NativeResult?.Retired == true)
        {
            if (CheckStageChange(session)) return;
        }
        if (TryPublishRetirement(session) || session.NativeResult?.Retired == true) return;
        if (frame is null)
        {
            TryPublishFinishWithoutVehicle(session);
            return;
        }
        Interlocked.Exchange(ref lastMemoryFrame, clock());
        silentTicks = 0;
        ProcessFrame(frame.Data, frame.FinishTime, session);
    }

    internal void CheckTelemetrySilence()
    {
        lock (dataLock)
        {
            if (state == GameState.Unknown) return;
            if (silentTicks < 2) ++silentTicks;
            if (silentTicks < 2) return;
            // Silence alone also happens on race exit or transport failure.
            // Only a live, matching, frozen race timer establishes pause.
            var current = metadata?.Read();
            if (current is not null && CheckStageChange(current)) return;
            if (TryPublishRetirement(current) || TryPublishFinishWithoutVehicle(current)) return;
            if (current is not null && current.Identity == preparedIdentity &&
                (current.VehicleTimerAddress.HasValue || current.NativeResult is not null || current.ResultReady) &&
                state is GameState.RaceBegin or GameState.RaceEnd)
            {
                invalidSilentSessionTicks = 0;
                return;
            }
            if (current?.Identity == preparedIdentity && current?.Timing is { } timing &&
                MathF.Abs(timing.RawLapMilliseconds / 1000f - rawLapTime) <= 0.5f)
            {
                invalidSilentSessionTicks = 0;
                if (state != GameState.Paused)
                    Log.Debug("WRCG telemetry suspended with a valid frozen race timer; preserving session");
                GameState = GameState.Paused;
                return;
            }
            // Tolerate torn reads. A different identity is immediate scene-exit
            // evidence; missing timing must persist before invalidating a session.
            if (++invalidSilentSessionTicks >= 10)
            {
                Log.Info("WRCG silent session is no longer verifiable; clearing active state without publishing a finish");
                ClearStage();
            }
        }
    }

    // The game can reuse profile and timer addresses when reloading the same track.
    // Check the scene before accepting a result, even if the vehicle has unloaded.
    private bool CheckStageChange(WrcGenerationsSessionSnapshot current)
    {
        if (preparedIdentity is null || (current.Identity == preparedIdentity &&
            !stageVisit.IsDifferentStage(current.StageAddress, current.Track))) return false;
        ClearStage();
        return true;
    }

    private void ClearStage()
    {
        ResetResult();
        snapshot = null;
        preparedIdentity = null;
        stageVisit.Reset();
        rawLapTime = 0;
        Interlocked.Exchange(ref lastMemoryFrame, long.MinValue);
        invalidSilentSessionTicks = 0;
        LastGameData = CurrentGameData = default;
        GameState = GameState.Unknown;
    }

    private void ProcessFrame(GameData next, float? finishTime, WrcGenerationsSessionSnapshot memorySession)
    {
        var raw = next.LapTime;
        var previousRaw = rawLapTime;
        var restarting = raw < previousRaw - 1 || (raw <= 0 && previousRaw > 0);
        if (restarting && !retirementPublished) ResetResult();
        ApplyMetadata(memorySession);
        var stageChanged = stageVisit.Observe(memorySession.StageAddress, memorySession.Track);
        if (retirementPublished)
        {
            // Results may continue sending frozen stage timers. Do not reopen
            // the race or turn an already reported retirement into a finish.
            if (!stageChanged && snapshot?.NativeResult?.Pending != true && snapshot?.Identity == preparedIdentity) return;
            if (snapshot is null) return;
            ResetResult();
            state = GameState.Unknown;
        }
        if (snapshot is { } current && (stageChanged || preparedIdentity != current.Identity))
        {
            // Also recover if metadata was briefly unavailable at initial attach.
            // This must happen before lifecycle callbacks capture the names.
            if (state != GameState.Unknown)
            {
                ResetResult();
                resultArmed = !current.ResultReady;
                state = GameState.Unknown;
            }
            preparedIdentity = current.Identity;
        }
        invalidSilentSessionTicks = 0;
        rawLapTime = raw;
        UpdateLivePenalty(raw);
        next.LapTime = publishedFinishTime ?? (raw > 0 ? raw + (livePenaltyMilliseconds ?? 0) / 1000f : raw);
        next = KtShiftLights.ApplyWarning(next, snapshot?.ShiftWarningRpm ?? 0);
        next.CarDamage = snapshot?.VehicleTimerAddress is { } damageTimer
            ? metadata?.ReadDamage(damageTimer) : null;
        next.Hybrid = snapshot?.VehicleTimerAddress is { } hybridTimer
            ? metadata?.ReadHybrid(hybridTimer) : null;
        LastGameData = restarting || stageChanged || state == GameState.Unknown ? default : CurrentGameData;
        CurrentGameData = next;
        if (publishedFinishTime.HasValue)
        {
            // Vehicle sampling may resume on the results screen without a finish
            // marker. A restart or identity change above releases the result.
            onNewGameData?.Invoke(LastGameData, CurrentGameData);
            return;
        }
        if (raw > 0 && snapshot is { ResultReady: false, Timing: { LapEnded: false } timing } observed &&
            MathF.Abs(timing.RawLapMilliseconds / 1000f - raw) <= 0.5f)
        {
            if (observed.NativeResult is { Pending: true, TimerStarted: true } native && timing.TimerAddress == native.TimerAddress)
                runningAttempt = (observed.Identity, native.RaceAddress, native.TimerAddress);
            else if (observed.NativeResult is null && runningAttempt?.Timer != timing.TimerAddress)
                runningAttempt = (observed.Identity, null, timing.TimerAddress);
        }
        if (finishTime is { } finishedSeconds)
        {
            damageEvents.Reset();
            if (state != GameState.RaceEnd && pendingFinish is null)
            {
                pendingFinish = finishedSeconds;
                pendingIdentity = snapshot?.Identity ?? string.Empty;
                if (!TryPublishOfficialResult())
                {
                    if (metadata is null) PublishFinish(finishedSeconds, null);
                    else _ = AwaitFinalResultAsync(runGeneration, lifetime);
                }
            }
            onNewGameData?.Invoke(LastGameData, CurrentGameData);
            return;
        }
        // A first sample in a running stage must pass through AdHocRaceBegin so
        // the shared core prepares audio with the identity read above.
        if (raw > 0)
        {
            if (GameState == GameState.Unknown)
            {
                lastProgress = clock();
                GameState = GameState.AdHocRaceBegin;
            }
            else if (raw != previousRaw)
            {
                lastProgress = clock();
                // WRCG corrects the final clock backwards by a few milliseconds.
                // That must not be interpreted as a new race.
                GameState = restarting ? GameState.AdHocRaceBegin : GameState.Racing;
            }
            else if (clock() - lastProgress > 500) GameState = GameState.Paused;
        }
        else if (next.LapDistance <= 0) GameState = GameState.RaceBegin;
        foreach (var damage in damageEvents.Update(next.CarDamage,
            snapshot is null ? null : $"{snapshot.Identity}:{snapshot.Timing?.TimerAddress:x}", raw, GameState, restarting))
            onCarDamaged?.Invoke(damage);
        onNewGameData?.Invoke(LastGameData, next);
    }

    public void Uninitialize(IGame game) => Dispose();

    public void Dispose()
    {
        lock (dataLock)
        {
            activeGame = null;
            live?.Dispose(); live = null;
            memoryPoll?.Dispose(); memoryPoll = null;
            availabilityTimer?.Dispose(); availabilityTimer = null;
            silentTicks = invalidSilentSessionTicks = 0;
            Interlocked.Exchange(ref lastMemoryFrame, long.MinValue);
            if (available) { available = false; onGameDataAvailabilityChanged?.Invoke(false); }
            protonLifetime?.Cancel(); protonLifetime = null;
            proton?.Dispose(); proton = null;
            ++lifetime;
            ResetResult();
            metadata?.Dispose(); metadata = null; snapshot = null;
            preparedIdentity = null;
            stageVisit.Reset();
            metadataLoading = metadataIncompatible = false; nextDiscovery = 0;
            LastGameData = CurrentGameData = default;
            rawLapTime = 0;
            GameState = GameState.Unknown;
        }
    }

    private void BeginMetadataDiscovery()
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = DiscoverMetadataAsync(() =>
        {
            if (!OperatingSystem.IsWindows()) return null;
            using var process = System.Diagnostics.Process.GetProcessesByName("WRCG").FirstOrDefault();
            return process is null ? null : new WrcGenerationsMemorySession(process);
        });
    }

    internal Task DiscoverMetadataAsync(Func<IWrcGenerationsSessionSource?> create)
    {
        lock (dataLock)
        {
            if (metadata is not null || metadataLoading || clock() < nextDiscovery) return Task.CompletedTask;
            metadataLoading = true;
            var generation = lifetime;
            return Task.Run(() =>
            {
                IWrcGenerationsSessionSource? source = null;
                var incompatible = false;
                try { source = create(); }
                catch (Exception error)
                {
                    // A slow game launch or a busy file is not evidence of an incompatible edition.
                    incompatible = error is NotSupportedException or InvalidDataException;
                    Log.Warn(error, "WRCG session metadata unavailable; retrying in 5 seconds");
                }
                lock (dataLock)
                {
                    if (generation != lifetime) { source?.Dispose(); return; }
                    metadata = source;
                    metadataIncompatible = incompatible;
                    metadataLoading = false;
                    if (source is null) nextDiscovery = clock() + 5000;
                    if (source is not null) Log.Info("WRCG read-only session metadata attached");
                }
            });
        }
    }

    private void RefreshMetadata()
    {
        if (metadata is null) return;
        var current = metadata.Read();
        if (current is null)
        {
            // Never retain a previous scene's identity through invalid pointers.
            snapshot = null;
            return;
        }
        if (!CheckStageChange(current)) ApplyMetadata(current);
    }

    private void ApplyMetadata(WrcGenerationsSessionSnapshot current)
    {
        if (snapshot?.Identity != current.Identity)
        {
            if (snapshot is not null) ResetResult();
            Log.Info("WRCG session: track={0}, car={1}, class={2}", current.Track, current.Car, current.CarClass);
        }
        snapshot = current;
        if (!current.ResultReady) resultArmed = true;
    }

    private void ResetResult()
    {
        damageEvents.Reset();
        ++runGeneration;
        pendingFinish = null;
        resultArmed = false;
        livePenaltyMilliseconds = null;
        publishedFinishTime = null;
        runningAttempt = null;
        retirementPublished = false;
    }

    private bool TryPublishRetirement(WrcGenerationsSessionSnapshot? current)
    {
        if (runningAttempt is { } armed && current is not null &&
            (current.Identity != armed.Identity ||
             current.NativeResult is { } live && (!live.TimerStarted || live.TimerAddress != armed.Timer ||
                 (armed.Race.HasValue && live.RaceAddress != armed.Race)) ||
             current.Timing is { } timing && timing.RawLapMilliseconds / 1000f < rawLapTime - 1))
            runningAttempt = null;
        if (state is not (GameState.Racing or GameState.AdHocRaceBegin or GameState.Paused) ||
            pendingFinish is not null || retirementPublished || runningAttempt is not { } attempt ||
            current is not { NativeResult: { Retired: true } result } ||
            current.Identity != preparedIdentity || current.Identity != attempt.Identity ||
            result.RaceAddress != attempt.Race || result.TimerAddress != attempt.Timer) return false;
        var previous = state;
        ResetResult();
        snapshot = current;
        retirementPublished = true;
        state = GameState.RaceEnd;
        Log.Info("WRCG retirement: verified current timer and player-profile failure result; track={0}", current.Track);
        onGameStateChanged?.Invoke(new()
        {
            LastGameState = previous, NewGameState = state,
            Parameters = new() { [GameStateRaceEndProperty.FINISH_STATE] = GameStateRaceEnd.Retired }
        });
        return true;
    }

    private void UpdateLivePenalty(float raw)
    {
        // Reject clocks from another run;
        // retain an accepted cumulative value through transient read failures.
        if (snapshot?.Timing is not { } timing ||
            MathF.Abs(timing.RawLapMilliseconds / 1000f - raw) > 0.5f) return;
        if (livePenaltyMilliseconds != timing.PenaltyMilliseconds)
            Log.Info("WRCG cumulative penalty: {0} ms, raw lap time={1}s", timing.PenaltyMilliseconds, raw);
        livePenaltyMilliseconds = timing.PenaltyMilliseconds;
    }

    private bool TryPublishOfficialResult()
    {
        if (pendingFinish is not { } raw || !resultArmed || snapshot is not { ResultReady: true } result ||
            result.Identity != pendingIdentity || MathF.Abs(result.RaceMilliseconds / 1000f - raw) > 0.002f)
            return false;
        PublishFinish(result.ResultMilliseconds / 1000f, (result.ResultMilliseconds - result.RaceMilliseconds) / 1000f);
        return true;
    }

    private bool TryPublishFinishWithoutVehicle(WrcGenerationsSessionSnapshot? current)
    {
        if (state is not (GameState.Racing or GameState.AdHocRaceBegin or GameState.Paused) ||
            !resultArmed || runningAttempt is not { } attempt || current is not { ResultReady: true } ||
            current.Identity != attempt.Identity)
            return false;

        // Either terminal timer flags or the completed lap interval may outlive
        // the participant. Check both if both are readable.
        if (current.NativeResult is { } result &&
            (!result.TimerStarted || !result.TimerEnded || result.TimerFailed || !result.ProfileReady || result.ProfileFailed ||
             (attempt.Race.HasValue && result.RaceAddress != attempt.Race) || result.TimerAddress != attempt.Timer))
            return false;
        if (current.Timing is { } timing)
        {
            if (timing.TimerAddress != attempt.Timer || !timing.LapEnded ||
                Math.Abs((long)timing.RawLapMilliseconds - current.RaceMilliseconds) > 2) return false;
        }
        else if (current.NativeResult is null || attempt.Race is null) return false;

        var raw = current.RaceMilliseconds / 1000f;
        if (raw < rawLapTime - 1) return false;
        if (pendingFinish is { } pending && MathF.Abs(pending - raw) > 0.002f) return false;
        ApplyMetadata(current);
        pendingIdentity = current.Identity;
        pendingFinish = raw;
        rawLapTime = raw;
        return TryPublishOfficialResult();
    }

    private async Task AwaitFinalResultAsync(long generation, long owner)
    {
        try
        {
            // The game fills WrcPlayerProfile statistics just after crossing the
            // line. Do not save the raw stage clock as a penalty-inclusive result.
            for (var attempt = 0; attempt < 40; attempt++)
            {
                await Task.Delay(50).ConfigureAwait(false);
                lock (dataLock)
                {
                    if (owner != lifetime || generation != runGeneration || pendingFinish is null) return;
                    RefreshMetadata();
                    if (generation != runGeneration || pendingFinish is null) return;
                    if (TryPublishOfficialResult()) return;
                }
            }
            lock (dataLock)
                if (owner == lifetime && generation == runGeneration && pendingFinish is { } raw)
                    PublishFinish(raw, null);
        }
        catch (Exception error) { Log.Error(error, "WRCG final result publication failed"); }
    }

    private void PublishFinish(float time, float? penalty)
    {
        var official = penalty.HasValue;
        if (!official && livePenaltyMilliseconds is { } milliseconds)
        {
            penalty = milliseconds / 1000f;
            time += penalty.Value;
        }
        publishedFinishTime = time;
        var finalData = CurrentGameData;
        finalData.LapTime = time;
        CurrentGameData = finalData;
        var previous = state;
        state = GameState.RaceEnd;
        pendingFinish = null;
        var parameters = new Dictionary<string, object>
        {
            [GameStateRaceEndProperty.FINISH_STATE] = GameStateRaceEnd.Normal,
            [GameStateRaceEndProperty.FINISH_TIME] = time
        };
        if (penalty is { } value) parameters[GameStateRaceEndProperty.FINISH_TIME_PANALTY] = value;
        Log.Info("WRCG finish result: time={0}s, penalty={1}, source={2}", time,
            penalty?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown",
            official ? "player-profile (including penalties)" :
            penalty.HasValue ? "stage clock plus live cumulative penalty" : "stage clock (penalties unavailable)");
        onGameStateChanged?.Invoke(new() { LastGameState = previous, NewGameState = state, Parameters = parameters });
    }
}
