using System.Diagnostics;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Base.Script;

namespace ZTMZ.PacenoteTool.KT;

public sealed class Wrc7GameDataReader : IGameDataReader
    , IGameLivePacenoteSource
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private readonly object gate = new();
    private CancellationTokenSource? cancellation;
    private Task? worker;
    private Wrc7LiveSession? live;
    private KtProtonSession? proton;
    private Wrc7Snapshot? snapshot;
    private TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private GameState state;
    public bool BridgeConnected => live?.Connected == true || proton?.Connected == true;
    private string? error;
    public string? Error { get => proton?.Error ?? error; private set => error = value; }
    internal string? ProtonStatusKey => proton?.StatusKey;
    internal Task<GameIntegrationActionResult> InjectProtonAsync(CancellationToken token) => proton?.InjectAsync(token)
        ?? Task.FromResult(new GameIntegrationActionResult(false, "WRC7 Proton receiver is not initialized."));
    internal Task Listening => listening.Task;
    internal Task BridgeReady => live?.Ready.Task ?? Task.FromException(new InvalidOperationException("WRC7 receiver is not initialized"));
    public GameState GameState
    {
        get => state;
        set { if (state == value) return; var old = state; state = value; onGameStateChanged?.Invoke(new() { LastGameState = old, NewGameState = value }); }
    }
    public GameData LastGameData { get; set; }
    public GameData CurrentGameData { get; set; }
    public string TrackName => snapshot?.Track ?? string.Empty;
    public string CarName => snapshot?.Car ?? string.Empty;
    public string CarClass => snapshot?.CarClass ?? string.Empty;
    public event Action<GameData, GameData>? onNewGameData;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action<GameStateChangeEvent>? onGameStateChanged;
    public event Action<LivePacenoteEvent>? onLivePacenote;
    public event Action<CarDamageEvent>? onCarDamaged;
    // Manual reset signal is not verified.
    public event Action? onCarReset { add { } remove { } }

    public bool Initialize(IGame game)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return false;
        lock (gate)
        {
            if (cancellation is not null) return true;
            var pollInterval = MemoryGameConfig.PollIntervalMilliseconds(game, Wrc7.DefaultMemoryRate);
            var lifetime = cancellation = new CancellationTokenSource();
            listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Error = null;
            var previousWorker = worker;
            worker = Task.Run(async () =>
            {
                Wrc7LiveSession? receiver = null;
                try
                {
                    // Release the previous pipe before a rapid game re-selection
                    // starts another receiver for the same process.
                    if (previousWorker is not null) await previousWorker;
                    lifetime.Token.ThrowIfCancellationRequested();
                    if (OperatingSystem.IsLinux())
                    {
                        using var relay = new KtProtonSession(KtProtonGame.Wrc7, pollInterval);
                        lock (gate)
                        {
                            if (cancellation != lifetime) return;
                            proton = relay;
                        }
                        var race = new Wrc7RaceSession();
                        var damage = new Wrc7DamageEvents();
                        var available = false;
                        var vehicleTelemetry = false;
                        await relay.RunAsync(ScriptResource.Instance.FilenameToIdDict.Keys.ToHashSet(StringComparer.Ordinal), current =>
                        {
                            lock (gate)
                            {
                                if (cancellation != lifetime || lifetime.IsCancellationRequested) return;
                                listening.TrySetResult();
                                ApplySnapshot(current?.Snapshot, race, damage, ref available, ref vehicleTelemetry);
                            }
                        }, evt =>
                        {
                            lock (gate)
                                if (cancellation == lifetime && !lifetime.IsCancellationRequested && ((Wrc7Config)game.GameConfigurations[Wrc7Config.Name]).ControlsEnabled)
                                    onLivePacenote?.Invoke(evt);
                        }, lifetime.Token);
                        return;
                    }
                    if (!OperatingSystem.IsWindows()) return;
                    while (!lifetime.IsCancellationRequested)
                    {
                    // Selecting a game before launching it is normal. Keep the
                    // receiver lifetime alive instead of caching a failed task.
                    using var process = await WaitForProcessAsync(lifetime.Token);
                    using var memory = await OpenSessionAsync(process, lifetime.Token);
                    if (memory is null) continue; // Launcher exited/replaced its process.
                    lifetime.Token.ThrowIfCancellationRequested();
                    receiver = new Wrc7LiveSession(process.Id, memory.Pacenotes,
                        ScriptResource.Instance.FilenameToIdDict.Keys.ToHashSet(StringComparer.Ordinal), memory.ReadPacenoteModes, evt =>
                        {
                            lock (gate)
                                if (cancellation == lifetime && !lifetime.IsCancellationRequested && ((Wrc7Config)game.GameConfigurations[Wrc7Config.Name]).ControlsEnabled)
                                    onLivePacenote?.Invoke(evt);
                        });
                    lock (gate)
                    {
                        if (cancellation != lifetime || lifetime.IsCancellationRequested) return;
                        live = receiver; listening.TrySetResult();
                    }
                    var session = new Wrc7RaceSession();
                    var damageEvents = new Wrc7DamageEvents();
                    var available = false;
                    var vehicleTelemetryAvailable = false;
                    while (!lifetime.IsCancellationRequested && !process.HasExited)
                    {
                        var current = memory.Read();
                        lock (gate)
                        {
                            if (cancellation != lifetime || lifetime.IsCancellationRequested) return;
                            ApplySnapshot(current, session, damageEvents, ref available, ref vehicleTelemetryAvailable);
                        }
                        await Task.Delay(pollInterval, lifetime.Token);
                    }
                    receiver.Dispose(); receiver = null;
                    lock (gate)
                    {
                        if (cancellation != lifetime || lifetime.IsCancellationRequested) return;
                        live = null; snapshot = null;
                        listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        GameState = GameState.Unknown;
                        onGameDataAvailabilityChanged?.Invoke(false);
                    }
                    }
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                catch (Exception error)
                {
                    lock (gate) if (cancellation == lifetime) { Error = error.Message; listening.TrySetException(error); }
                    Log.Error(error, "WRC7 session failed");
                }
                finally
                {
                    receiver?.Dispose();
                    lock (gate) if (cancellation == lifetime) { live = null; proton = null; snapshot = null; GameState = GameState.Unknown; onGameDataAvailabilityChanged?.Invoke(false); }
                }
            });
            return true;
        }
    }
    private void ApplySnapshot(Wrc7Snapshot? current, Wrc7RaceSession session, Wrc7DamageEvents damageEvents,
        ref bool available, ref bool vehicleTelemetryAvailable)
    {
        var nextState = session.Update(current, Environment.TickCount64);
        snapshot = current;
        if (available != (current is not null)) { available = current is not null; onGameDataAvailabilityChanged?.Invoke(available); }
        LastGameData = CurrentGameData;
        CurrentGameData = current?.Telemetry ?? new() { TimeStamp = DateTime.Now };
        var hasVehicleTelemetry = CurrentGameData.MaxRPM > 0;
        if (hasVehicleTelemetry != vehicleTelemetryAvailable)
        {
            vehicleTelemetryAvailable = hasVehicleTelemetry;
            Log.Info("WRC7 vehicle telemetry {0}: speed={1:F1} km/h, gear={2}, RPM={3:F0}, maxRPM={4:F0}",
                hasVehicleTelemetry ? "available" : "unavailable", CurrentGameData.Speed,
                CurrentGameData.Gear, CurrentGameData.RPM, CurrentGameData.MaxRPM);
        }
        if (session.IsNewSession && nextState != GameState.RaceEnd) GameState = current!.RawMilliseconds > 0 ? GameState.AdHocRaceBegin : GameState.RaceBegin;
        if (nextState == GameState.RaceEnd && state != GameState.RaceEnd)
        {
            var oldState = state;
            state = GameState.RaceEnd;
            Log.Info("WRC7 verified finish: state={0}, raw={1} ms, penalty={2} ms, total={3} ms",
                session.FinishState, current!.RawMilliseconds, current.PenaltyMilliseconds, current.ResultMilliseconds);
            onGameStateChanged?.Invoke(new()
            {
                LastGameState = oldState, NewGameState = state,
                Parameters = session.EndParameters(current)
            });
        }
        else GameState = nextState;
        foreach (var damage in damageEvents.Update(current, nextState, session.IsNewSession)) onCarDamaged?.Invoke(damage);
        if (current is not null) onNewGameData?.Invoke(LastGameData, CurrentGameData);
    }
    private static async Task<Process> WaitForProcessAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var processes = Process.GetProcessesByName("WRC7");
            var selected = processes.FirstOrDefault();
            foreach (var other in processes.Skip(1)) other.Dispose();
            if (selected is not null)
            {
                try
                {
                    if (!selected.HasExited && selected.MainWindowHandle != IntPtr.Zero) return selected;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 299 or 6 or 87) { }
                selected.Dispose();
            }
            await Task.Delay(250, token);
        }
    }
    private static async Task<Wrc7MemorySession?> OpenSessionAsync(Process process, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            process.Refresh();
            if (process.HasExited) return null;
            try
            {
                var modules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (modules.Contains("physx64_s.dll") && modules.Contains("fmodstudio64.dll"))
                    return new Wrc7MemorySession(process);
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 299 or 6 or 87)
            {
                // Windows loader/module enumeration is not stable during startup.
                // Do not fault the lifetime task or repeatedly prompt the user.
                Log.Debug("Waiting for WRC7 PID {0} modules: Win32 {1}", process.Id, error.NativeErrorCode);
            }
            catch (InvalidOperationException) when (process.HasExited) { return null; }
            await Task.Delay(250, token);
        }
    }
    public void Uninitialize(IGame game)
    {
        lock (gate)
        {
            var old = cancellation; if (old is null) return;
            cancellation = null; old.Cancel(); listening.TrySetCanceled(); live = null; proton?.Dispose(); proton = null; snapshot = null;
            GameState = GameState.Unknown; onGameDataAvailabilityChanged?.Invoke(false);
            _ = worker!.ContinueWith(_ => old.Dispose(), TaskScheduler.Default);
        }
    }
}
