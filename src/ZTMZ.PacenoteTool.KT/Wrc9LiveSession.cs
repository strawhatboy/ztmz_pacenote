using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal sealed class Wrc9LiveSession : IDisposable
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private readonly KtLivePipeSession session;
    public TaskCompletionSource Ready => session.Ready;
    public bool Connected => session.Connected;
    public object? ConnectionId => session.ConnectionId;
    public string? Error => session.Error;
    public KtVoiceFailure Failure => session.Failure;

    public Wrc9LiveSession(int pid, WrcGenerationsPacenoteCatalog catalog, IReadOnlySet<string> vocabulary,
        Action<LivePacenoteEvent> publish)
    {
        session = new("WRC9", pid, () =>
        {
            var decoder = new Wrc9LivePacenoteDecoder(catalog, vocabulary);
            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return (tick, resource) =>
            {
                if (decoder.TryDecode(pid, tick, resource, out var pacenote)) publish(pacenote!);
                else if (reported.Add(resource)) Log.Warn("Unresolved WRC9 voice: {0}; preserving game audio", resource);
            };
        }, publish);
    }

    internal static Task<string?> ReadLineAsync(StreamReader reader, CancellationToken token) => KtLivePipeSession.ReadLineAsync(reader, token);
    public void Dispose() => session.Dispose();
}
