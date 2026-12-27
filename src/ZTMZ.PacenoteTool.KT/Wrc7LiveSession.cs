using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal sealed class Wrc7LiveSession : IDisposable
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private readonly KtLivePipeSession session;
    public TaskCompletionSource Ready => session.Ready;
    public bool Connected => session.Connected;
    public object? ConnectionId => session.ConnectionId;
    public string? Error => session.Error;
    public KtVoiceFailure Failure => session.Failure;

    public Wrc7LiveSession(int pid, Wrc7PacenoteCatalog catalog, IReadOnlySet<string> vocabulary,
        Func<Wrc7PacenoteModes> readModes, Action<LivePacenoteEvent> publish)
    {
        session = new("WRC7", pid, () =>
        {
            var decoder = new Wrc7LivePacenoteDecoder(catalog, vocabulary);
            Wrc7PacenoteModes? previousModes = null;
            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return (tick, resource) =>
            {
                var modes = readModes();
                if (modes != previousModes)
                {
                    Log.Info("WRC7 pacenote modes: direction={0}, hairpin={1}, hazard={2}", modes.Direction, modes.Hairpin, modes.Hazard);
                    previousModes = modes;
                    reported.Clear();
                }
                if (decoder.TryDecodeWithModes(pid, tick, resource, modes, out var pacenote)) publish(pacenote!);
                else if (reported.Add(resource)) Log.Warn("Unresolved WRC7 voice or ambiguous mode: {0}; preserving game audio", resource);
            };
        }, publish);
    }

    internal static Task<string?> ReadLineAsync(StreamReader reader, CancellationToken token) => KtLivePipeSession.ReadLineAsync(reader, token);
    public void Dispose() => session.Dispose();
}
