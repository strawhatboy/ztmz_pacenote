using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Base.Script;

namespace ZTMZ.PacenoteTool.KT;

internal sealed class WrcGenerationsLiveSession : IDisposable
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();
    private readonly KtLivePipeSession session;
    public TaskCompletionSource Ready => session.Ready;
    public bool Connected => session.Connected;
    public object? ConnectionId => session.ConnectionId;
    public string? Error => session.Error;
    public KtVoiceFailure Failure => session.Failure;

    public WrcGenerationsLiveSession(int pid, string directory, Action<LivePacenoteEvent> publish,
        Func<WrcGenerationsPacenoteCatalog>? catalogLoader = null, IReadOnlySet<string>? tokenVocabulary = null)
    {
        session = new("WRCG", pid, () =>
        {
            var catalog = catalogLoader?.Invoke() ?? WrcGenerationsArchive.Load(directory);
            var vocabulary = tokenVocabulary ?? ZTMZ.PacenoteTool.Base.Script.ScriptResource.Instance.FilenameToIdDict.Keys.ToHashSet(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            Log.Info("WRCG catalog loaded: {0} blocks, {1} atoms", catalog.BlockCount, catalog.AtomCount);
            return (tick, resource) =>
            {
                if (!catalog.TryResolve(resource, out var atoms)) return;
                var tokens = new List<string>();
                var complete = true;
                foreach (var atom in atoms)
                {
                    if (WrcGenerationsTokenMapper.TryMap(atom, vocabulary, out var mapped)) tokens.AddRange(mapped);
                    else
                    {
                        complete = false;
                        if (reported.Add(atom)) Log.Warn("Unmapped WRCG atom: {0}; retaining original game audio", atom);
                    }
                }
                if (!complete || tokens.Count == 0) return;
                publish(new LivePacenoteEvent { Id = $"{pid}:{tick}", DisplayGroupId = $"{pid}:{tick}", SourceResourceName = resource,
                    Record = new PacenoteRecord { RawText = string.Join('/', atoms), Pacenotes = tokens.Select(t => new Pacenote { Note = t }).ToList() } });
            };
        }, publish, rejectMalformed: false);
    }

    internal static bool TryGetCountdownSound(string resource, out string token) => KtLivePipeSession.TryGetCountdownSound(resource, out token);
    public void Dispose() => session.Dispose();
}
