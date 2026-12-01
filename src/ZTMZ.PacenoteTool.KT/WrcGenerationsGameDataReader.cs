using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsGameDataReader : IGameDataReader, IGameLivePacenoteSource, IDisposable
{
    private WrcGenerationsLiveSession? live;
    private KtProtonSession? proton;
    private CancellationTokenSource? protonLifetime;
    private Task? protonWorker;
    private System.Threading.Timer? memoryPoll;
    private System.Threading.Timer? availabilityTimer;
    private bool isInitialized;
    private int memoryPollInterval;
    private long lastMemoryFrame = long.MinValue;
    private int silentTicks;
    private bool available;
    public bool RequiresRunningGame => true;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action? onCarReset { add { } remove { } }

    public bool BridgeConnected => live?.Connected == true || proton?.Connected == true;
    public string? BridgeError => proton?.Error ?? live?.Error;
    internal string? ProtonStatusKey => proton?.StatusKey;
    internal Task<GameIntegrationActionResult> InjectProtonAsync(CancellationToken token) => proton?.InjectAsync(token)
        ?? Task.FromResult(new GameIntegrationActionResult(false, "WRCG Proton receiver is not initialized."));
    public event Action<LivePacenoteEvent>? onLivePacenote;
    private long lastProgress;
    private readonly Func<long> clock;
    private readonly object sessionLock = new();
    private readonly object dataLock = new();
    private IWrcGenerationsSessionSource? metadata;
    private WrcGenerationsSessionSnapshot? snapshot;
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
    private (string Identity, ulong Race, ulong Timer)? retirementAttempt;
    private bool retirementPublished;
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    public WrcGenerationsGameDataReader(Func<long>? monotonicMilliseconds = null) => clock = monotonicMilliseconds ?? (() => Environment.TickCount64);
    internal WrcGenerationsGameDataReader(IWrcGenerationsSessionSource source, Func<long>? monotonicMilliseconds = null)
        : this(monotonicMilliseconds) => metadata = source;

    public bool Initialize(IGame game)
    {
        lock (dataLock)
        {
            if (isInitialized || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux())) return false;
            isInitialized = true;
            memoryPollInterval = MemoryGameConfig.PollIntervalMilliseconds(game, WrcGenerations.DefaultMemoryRate);
            var generation = ++lifetime;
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
                if (process?.MainModule?.FileName is { } executable) EnsureBridgeSession(process.Id, Path.GetDirectoryName(executable)!);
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
                                source.Update(message?.Generations);
                                if (message?.Generations?.Snapshot is { } session)
                                {
                                    if (session.NativeResult?.Retired == true) TryPublishRetirement(session);
                                    else if (message.Generations.Telemetry is { } frame) ProcessMemoryFrame(session, frame);
                                }
                            }
                        }, evt =>
                        {
                            lock (dataLock)
                                if (protonLifetime == cancellation && !cancellation.IsCancellationRequested &&
                                    ((WrcGenerationsConfig)game.GameConfigurations[WrcGenerationsConfig.Name]).ControlsEnabled)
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

    internal Task EnsureBridgeSession(int pid, string directory)
    {
        lock (sessionLock)
        {
            if (live?.Error is not null) { live.Dispose(); live = null; }
            live ??= new WrcGenerationsLiveSession(pid, directory, evt =>
            {
                NLog.LogManager.GetCurrentClassLogger().Debug("WRCG live dispatch: resource={0}, state={1}, lapTime={2}, distance={3}",
                    evt.SourceResourceName, GameState, CurrentGameData.LapTime, CurrentGameData.LapDistance);
                onLivePacenote?.Invoke(evt);
            });
            return live.Ready.Task;
        }
    }
    private GameState state;
    public GameState GameState
    {
        get => state;
        set
        {
            if (state == value) return;
            var previous = state;
            state = value;
            if (value != GameState.Racing) damageEvents.Reset();
            onGameStateChanged?.Invoke(new() { LastGameState = previous, NewGameState = value });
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

    private void CheckAvailability(long generation)
    {
        lock (dataLock)
        {
            if (!isInitialized || generation != lifetime) return;
            try { CheckTelemetrySilence(); }
            catch (Exception error) { Log.Warn(error, "WRCG session status unavailable"); }
            var age = lastMemoryFrame == long.MinValue ? long.MaxValue : clock() - lastMemoryFrame;
            var fresh = age >= 0 && age < Math.Max(2000, 3 * memoryPollInterval);
            if (available == fresh) return;
            available = fresh;
            onGameDataAvailabilityChanged?.Invoke(fresh);
        }
    }

    private void PollMemory(long generation)
    {
        if (!Monitor.TryEnter(dataLock)) return;
        try
        {
            if (generation != lifetime || !isInitialized) return;
            if (metadata is null)
            {
                BeginMetadataDiscovery();
                return;
            }
            var session = metadata.Read();
            if (session is null) return;
            if (session.NativeResult?.Retired == true)
            {
                TryPublishRetirement(session);
                return;
            }
            if (metadata.ReadTelemetry(session) is { } frame)
                ProcessMemoryFrame(session, frame);
        }
        catch (Exception error) { Log.Warn(error, "WRCG memory telemetry sample failed"); }
        finally { Monitor.Exit(dataLock); }
    }

    internal void ProcessMemoryFrame(WrcGenerationsSessionSnapshot session, WrcGenerationsMemoryFrame frame)
    {
        Interlocked.Exchange(ref lastMemoryFrame, clock());
        silentTicks = 0;
        if (TryPublishRetirement(session)) return;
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
            if (TryPublishRetirement(current)) return;
            if (current?.Identity == preparedIdentity && state is GameState.RaceBegin or GameState.RaceEnd)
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
            if (current is not null && current.Identity != preparedIdentity || ++invalidSilentSessionTicks >= 10)
            {
                Log.Info("WRCG silent session is no longer verifiable; clearing active state without publishing a finish");
                ResetResult();
                snapshot = null;
                preparedIdentity = null;
                rawLapTime = 0;
                LastGameData = CurrentGameData = default;
                GameState = GameState.Unknown;
            }
        }
    }

    private void ProcessFrame(GameData next, float? finishTime, WrcGenerationsSessionSnapshot memorySession)
    {
        var raw = next.LapTime;
        var previousRaw = rawLapTime;
        var restarting = raw < previousRaw - 1 || (raw <= 0 && previousRaw > 0);
        if (restarting && !retirementPublished) ResetResult();
        ApplyMetadata(memorySession);
        if (retirementPublished)
        {
            // Results may continue sending frozen stage timers. Do not reopen
            // the race or turn an already reported retirement into a finish.
            if (snapshot?.NativeResult?.Pending != true && snapshot?.Identity == preparedIdentity) return;
            if (snapshot is null) return;
            ResetResult();
            state = GameState.Unknown;
        }
        if (snapshot is { } current && preparedIdentity != current.Identity)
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
        LastGameData = CurrentGameData;
        CurrentGameData = next;
        // A failed native result at late attachment is not a fresh retirement,
        // but it must not be reinterpreted as a successful finish either.
        if (snapshot?.NativeResult?.Retired == true)
        {
            onNewGameData?.Invoke(LastGameData, CurrentGameData);
            return;
        }
        if (raw > 0 && snapshot is { NativeResult: { Pending: true, TimerStarted: true } native, Timing: { } timing } observed &&
            timing.TimerAddress == native.TimerAddress && MathF.Abs(timing.RawLapMilliseconds / 1000f - raw) <= 0.5f)
            retirementAttempt = (observed.Identity, native.RaceAddress, native.TimerAddress);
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
        lock (sessionLock) { live?.Dispose(); live = null; }
        lock (dataLock)
        {
            memoryPoll?.Dispose(); memoryPoll = null;
            availabilityTimer?.Dispose(); availabilityTimer = null;
            isInitialized = false;
            silentTicks = invalidSilentSessionTicks = 0;
            lastMemoryFrame = long.MinValue;
            if (available) { available = false; onGameDataAvailabilityChanged?.Invoke(false); }
            protonLifetime?.Cancel(); protonLifetime = null;
            proton?.Dispose(); proton = null;
            ++lifetime;
            ResetResult();
            metadata?.Dispose(); metadata = null; snapshot = null;
            preparedIdentity = null;
            metadataLoading = false; nextDiscovery = 0;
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
                try { source = create(); }
                catch (Exception error) { Log.Warn(error, "WRCG session metadata unavailable; retrying in 5 seconds"); }
                lock (dataLock)
                {
                    if (generation != lifetime) { source?.Dispose(); return; }
                    metadata = source;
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
        ApplyMetadata(current);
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
        retirementAttempt = null;
        retirementPublished = false;
    }

    private bool TryPublishRetirement(WrcGenerationsSessionSnapshot? current)
    {
        if (retirementAttempt is { } armed && current is not null &&
            (current.Identity != armed.Identity ||
             current.NativeResult is { } live && (!live.TimerStarted || live.RaceAddress != armed.Race || live.TimerAddress != armed.Timer) ||
             current.Timing is { } timing && timing.RawLapMilliseconds / 1000f < rawLapTime - 1))
            retirementAttempt = null;
        if (state is not (GameState.Racing or GameState.AdHocRaceBegin or GameState.Paused) ||
            pendingFinish is not null || retirementPublished || retirementAttempt is not { } attempt ||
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
