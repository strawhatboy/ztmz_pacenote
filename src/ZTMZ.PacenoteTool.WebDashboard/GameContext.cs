using System;
using System.Collections.Generic;
using System.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.WebDashboard;

public class GameContext
{
    public string TrackName { set; get; } = string.Empty;
    public string AudioPackage { set; get; } = string.Empty;
    public string ScriptAuthor { set; get; } = string.Empty;
    public string PacenoteType { set; get; } = string.Empty;
    public string PacenoteSourceWarning { set; get; } = string.Empty;
    private readonly object _pacenoteGate = new();
    private PacenotePlaybackSnapshot[] _recentPacenotes = [];
    private const int MaximumRecentPacenotes = 32;

    // Each renderer consumes the same immutable window independently. Keeping
    // only the latest call loses earlier dispatches between dashboard frames.
    public IReadOnlyList<PacenotePlaybackSnapshot> RecentPacenotes => Volatile.Read(ref _recentPacenotes);

    internal void DispatchPacenote(PacenotePlaybackSnapshot snapshot, bool removeConnectors,
        IReadOnlyDictionary<string, int>? tokenIds)
    {
        if (!removeConnectors || tokenIds == null || snapshot.Tokens.Count == 0)
        {
            CurrentPacenote = snapshot;
            return;
        }

        bool IsConnector(string token) =>
            tokenIds.TryGetValue(token, out var id) && Constants.IsPacenoteConnector(id);

        // The editor also consumes the original snapshot. Filter only the dashboard copy.
        var visible = new List<PacenotePlaybackToken>(snapshot.Tokens.Count);
        foreach (var note in snapshot.Tokens)
        {
            var modifiers = note.Modifiers;
            if (modifiers.Any(IsConnector))
                modifiers = modifiers.Where(m => !IsConnector(m)).ToArray();

            if (!IsConnector(note.Token))
                visible.Add(modifiers == note.Modifiers ? note : note with { Modifiers = modifiers });
            else if (snapshot.GroupedModifiers)
            {
                // Removing an owner leaves its badges as ordinary calls. A hidden
                // prefix, by contrast, must not break the other prefixes' group.
                if (!note.IsPrefix)
                {
                    for (int i = visible.Count - 1; i >= 0 && visible[i].IsPrefix; i--)
                        visible[i] = visible[i] with { IsPrefix = false };
                }
                foreach (var modifier in modifiers)
                    visible.Add(new(modifier, []) { IsPrefix = note.IsPrefix });
            }
            else if (modifiers.Count > 0)
                visible.Add(new(modifiers[0], modifiers.Skip(1).ToArray()));
        }

        // An empty snapshot clears stage history. A silent call must leave it intact.
        if (visible.Count > 0)
            CurrentPacenote = snapshot with { Tokens = visible.ToArray() };
    }

    public PacenotePlaybackSnapshot CurrentPacenote
    {
        get
        {
            var recent = Volatile.Read(ref _recentPacenotes);
            return recent.Length == 0 ? PacenotePlaybackSnapshot.Empty : recent[^1];
        }
        set
        {
            lock (_pacenoteGate)
            {
                if (value == null || value.Tokens.Count == 0)
                {
                    Volatile.Write(ref _recentPacenotes, []);
                    return;
                }
                var previous = _recentPacenotes;
                if (previous.Length > 0 && previous[^1].DispatchId == value.DispatchId)
                    return;
                var retained = Math.Min(previous.Length, MaximumRecentPacenotes - 1);
                var next = new PacenotePlaybackSnapshot[retained + 1];
                Array.Copy(previous, previous.Length - retained, next, 0, retained);
                next[^1] = value;
                Volatile.Write(ref _recentPacenotes, next);
            }
        }
    }
    public string CarName { set; get; } = string.Empty;
    public string CarClass { set; get; } = string.Empty;
    public bool LocalReplayValid { set; get; }
    public List<ReplayDetailsPerCheckpoint> LocalReplayDetailsPerCheckpoints { set; get; } = [];
    public List<ReplayDetailsPerTime> LocalReplayDetailsPerTimes { set; get; } = [];
    public Dictionary<float, float> LocalReplayDetailsPerTimesDict { set; get; } = [];
    public Replay LocalReplay { set; get; } = new();
    public float LocalReplayFinishTime { set; get; }
    public ReplayComparisonSnapshot LocalReplayComparison { set; get; } = ReplayComparisonSnapshot.Unavailable;
    public Func<float, float> GetDelta { set; get; } = _ => 0;
    public Func<float, float, float> GetDeltaByDistanceAndTime { set; get; } = (_, _) => 0;
    public Func<int, float> GetDeltaByCheckpoint { set; get; } = _ => 0;
    public Func<float, float> GetTimeByDistance { set; get; } = _ => 0;
    public Func<float, float> GetBestTimeByDistance { set; get; } = _ => 0;
    public Func<float, float> GetBestDistanceByTime { set; get; } = _ => 0;
    public int LastGameState { set; get; }
    public int GameState { set; get; }
    public Dictionary<string, object> GameStateChangedParameters { set; get; } = [];
}
