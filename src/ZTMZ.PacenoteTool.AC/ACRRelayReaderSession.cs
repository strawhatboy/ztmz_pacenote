using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

// Forward every output of the Windows reader. All game-specific interpretation
// stays in that reader, shared with WPF and Windows Avalonia.
internal sealed class ACRRelayReaderSession : IDisposable
{
    private readonly IGameDataReader reader;
    private readonly Action<ACRRelayMessage> send;
    public ACRRelayReaderSession(IGameDataReader reader, Action<ACRRelayMessage> send)
    {
        this.reader = reader;
        this.send = send;
        reader.onNewGameData += OnData;
        reader.onGameDataAvailabilityChanged += OnAvailability;
        reader.onGameStateChanged += OnState;
        reader.onCarDamaged += OnDamage;
        reader.onCarReset += OnReset;
        if (reader is IGameLivePacenoteSource live) live.onLivePacenote += OnPacenote;
    }
    private void OnData(GameData previous, GameData current) => send(new("snapshot")
    {
        Snapshot = new(current, reader.TrackName, reader.CarName, reader.CarClass)
    });
    private void OnAvailability(bool available) => send(new("availability") { Available = available });
    private ACRRelaySnapshot Snapshot() => new(reader.CurrentGameData, reader.TrackName, reader.CarName, reader.CarClass);
    private void OnState(GameStateChangeEvent state) => send(new("state") { State = state, Snapshot = Snapshot() });
    private void OnDamage(CarDamageEvent damage) => send(new("damage") { Damage = damage });
    private void OnReset() => send(new("reset"));
    private void OnPacenote(LivePacenoteEvent pacenote) => send(new("pacenote") { Pacenote = pacenote, Snapshot = Snapshot() });
    public void Dispose()
    {
        reader.onNewGameData -= OnData;
        reader.onGameDataAvailabilityChanged -= OnAvailability;
        reader.onGameStateChanged -= OnState;
        reader.onCarDamaged -= OnDamage;
        reader.onCarReset -= OnReset;
        if (reader is IGameLivePacenoteSource live) live.onLivePacenote -= OnPacenote;
    }
}
