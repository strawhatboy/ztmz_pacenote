using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

internal sealed class ACRProtonGameDataReader : IGameDataReader, IGameLivePacenoteSource
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private CancellationTokenSource? cancellation;
    private TcpListener? listener;
    private Task? listenerTask;
    private ACRProtonEndpoint? endpoint;
    private bool dataAvailable;

    public GameState GameState { get; set; } = GameState.Unknown;
    public GameData LastGameData { get; set; }
    public GameData CurrentGameData { get; set; }
    public string TrackName { get; private set; } = string.Empty;
    public string CarName { get; private set; } = string.Empty;
    public string CarClass { get; private set; } = string.Empty;
    public event Action<GameData, GameData>? onNewGameData;
    public event Action<bool>? onGameDataAvailabilityChanged;
    public event Action<GameStateChangeEvent>? onGameStateChanged;
    public event Action<CarDamageEvent>? onCarDamaged;
    public event Action? onCarReset;
    public event Action<LivePacenoteEvent>? onLivePacenote;

    public bool Initialize(IGame game)
    {
        if (cancellation is not null) return true;
        try
        {
            var lifetime = cancellation = new CancellationTokenSource();
            var server = listener = new TcpListener(IPAddress.Loopback, 0);
            server.Start(1);
            var refreshRate = game.GameConfigurations.TryGetValue(MemoryGameConfig.Name, out var config)
                && config is MemoryGameConfig memory ? memory.RefreshRate : ACRGameDataReader.TARGET_FPS;
            var session = endpoint = new(((IPEndPoint)server.LocalEndpoint).Port,
                Convert.ToHexString(RandomNumberGenerator.GetBytes(24)), refreshRate);
            ACRProtonBridgeRuntime.RegisterEndpoint(session);
            listenerTask = Task.Run(() => ListenAsync(server, session, lifetime.Token));
            Logger.Info("ACR Proton relay listener started on loopback port {0}.", session.Port);
            return true;
        }
        catch (Exception error)
        {
            Logger.Error(error, "Unable to start the ACR Proton relay listener.");
            Uninitialize(game);
            return false;
        }
    }

    public void Uninitialize(IGame game)
    {
        cancellation?.Cancel();
        listener?.Stop();
        try { listenerTask?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        cancellation?.Dispose();
        cancellation = null;
        listener = null;
        listenerTask = null;
        if (endpoint is not null) ACRProtonBridgeRuntime.ClearEndpoint(endpoint);
        endpoint = null;
        ResetConnection();
        Logger.Info("ACR Proton relay listener stopped.");
    }

    private async Task ListenAsync(TcpListener server, ACRProtonEndpoint session, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var client = await server.AcceptTcpClientAsync(token).ConfigureAwait(false);
                client.NoDelay = true;
                var stream = client.GetStream();
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
                handshake.CancelAfter(TimeSpan.FromSeconds(5));
                var hello = await ACRRelayProtocol.ReadAsync(stream, handshake.Token).ConfigureAwait(false);
                if (hello.Kind != "hello" || hello.Token != session.Token)
                {
                    Logger.Warn("Rejected an unauthenticated ACR Proton relay connection.");
                    continue;
                }
                await ACRRelayProtocol.WriteAsync(stream, new("configure") { RefreshRate = session.RefreshRate }, handshake.Token).ConfigureAwait(false);
                ACRProtonBridgeRuntime.SetConnected(true);
                Logger.Info("ACR Proton relay connected (shared Windows reader).");
                while (!token.IsCancellationRequested)
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(TimeSpan.FromSeconds(10));
                    Apply(await ACRRelayProtocol.ReadAsync(stream, deadline.Token).ConfigureAwait(false));
                }
            }
            catch (Exception error) when (token.IsCancellationRequested && error is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            catch (EndOfStreamException) { Logger.Info("ACR Proton relay disconnected."); }
            catch (Exception error) { Logger.Warn(error, "ACR Proton relay connection failed; waiting for a replacement."); }
            finally { ResetConnection(); }
        }
    }

    internal void Apply(ACRRelayMessage message)
    {
        // A stage-entry event can precede the next telemetry tick. Make its
        // current metadata/data visible to Core before publishing that event.
        if (message.Snapshot is { } update)
        {
            TrackName = update.TrackName;
            CarName = update.CarName;
            CarClass = update.CarClass;
            LastGameData = CurrentGameData;
            CurrentGameData = update.Data;
        }
        switch (message.Kind)
        {
            case "snapshot" when message.Snapshot is not null:
                SetDataAvailable(true);
                onNewGameData?.Invoke(LastGameData, CurrentGameData);
                break;
            case "availability": SetDataAvailable(message.Available); break;
            case "state" when message.State is { } state:
                GameState = state.NewGameState;
                onGameStateChanged?.Invoke(state);
                break;
            case "pacenote" when message.Pacenote is { } pacenote: onLivePacenote?.Invoke(pacenote); break;
            case "damage" when message.Damage is { } damage: onCarDamaged?.Invoke(damage); break;
            case "reset": onCarReset?.Invoke(); break;
            case "status" when message.Status is { } status:
                ACRProtonBridgeRuntime.SetRelayStatus(status, message.Detail);
                if (status != "heartbeat") Logger.Info("ACR Proton relay status: {0} {1}", status, message.Detail);
                break;
            default: throw new InvalidDataException("Unexpected ACR relay message: " + message.Kind);
        }
    }

    private void ResetConnection()
    {
        ACRProtonBridgeRuntime.SetConnected(false);
        LastGameData = CurrentGameData = default;
        TrackName = CarName = CarClass = string.Empty;
        GameState = GameState.Unknown;
        SetDataAvailable(false);
    }

    private void SetDataAvailable(bool available)
    {
        if (!available) CurrentGameData = default;
        if (dataAvailable == available) return;
        dataAvailable = available;
        onGameDataAvailabilityChanged?.Invoke(available);
    }
}
