#nullable enable
using System;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Core;

public sealed record OverlayAttachment(IGame Game, int ProcessId, long Generation);

/// <summary>Shared attachment identity and stage lifecycle. Platform hosts own rendering and windows.</summary>
public sealed class OverlaySessionCoordinator : IDisposable
{
    private readonly object gate = new();
    private readonly ZTMZPacenoteTool tool;
    private OverlayAttachment? attachment;
    private long generation;
    private bool active, disposed;
    public OverlaySessionCoordinator(ZTMZPacenoteTool tool)
    {
        this.tool = tool;
        tool.onRaceBegin += OnRaceBegin;
        tool.onRaceEnd += OnRaceEnd;
        tool.onGameEnded += OnGameEnded;
        tool.onGameUninitialized += OnRaceEnd;
        tool.onGameStateChanged += OnState;
    }
    public event Action? Changed;
    public event Action? Detached;
    public OverlayAttachment? Attachment { get { lock (gate) return attachment; } }
    public bool IsStageActive { get { lock (gate) return active; } }

    public OverlayAttachment? Attach(IGame game, int pid, bool synchronizeStage = true, bool force = false)
    {
        if (pid <= 0) throw new ArgumentOutOfRangeException(nameof(pid));
        OverlayAttachment next;
        lock (gate)
        {
            if (disposed || (!force && attachment is { } current && ReferenceEquals(current.Game, game) && current.ProcessId == pid)) return null;
            attachment = next = new(game, pid, ++generation);
            active = synchronizeStage && GameStateStageActivity.IsActive(game.GameDataReader.GameState);
        }
        Changed?.Invoke();
        return next;
    }
    public bool IsCurrent(IGame game, int pid, long version)
    {
        lock (gate) return !disposed && attachment is { } current && ReferenceEquals(current.Game, game)
            && current.ProcessId == pid && current.Generation == version;
    }
    public void Synchronize(IGame game) => SetStage(game, GameStateStageActivity.IsActive(game.GameDataReader.GameState));
    public void Detach(IGame? expected = null)
    {
        lock (gate)
        {
            if (attachment is null || (expected is not null && !ReferenceEquals(attachment.Game, expected))) return;
            attachment = null;
            active = false;
            generation++;
        }
        Changed?.Invoke();
        Detached?.Invoke();
    }
    public void HandleActivityChanged(GameActivitySessionChange change, Action<IGame, int> attach)
    {
        if (change.SessionActivated)
        {
            var target = change.Kind == GameActivityChangeKind.Started ? change.Activity : change.CurrentActivity;
            if (target is not null && ReferenceEquals(change.CurrentGame, target.Game))
            {
                attach(target.Game, target.ProcessId);
                return;
            }
        }
        if (change.Kind == GameActivityChangeKind.Stopped && change.CurrentGame is null) Detach();
    }
    private void OnRaceBegin(IGame game) => SetStage(game, true);
    private void OnRaceEnd(IGame game) => SetStage(game, false);
    private void OnState(IGame game, GameStateChangeEvent state) => SetStage(game, GameStateStageActivity.IsActive(state.NewGameState));
    private void OnGameEnded(IGame game) => Detach(game);
    private void SetStage(IGame game, bool value)
    {
        lock (gate)
        {
            if (disposed || !ReferenceEquals(attachment?.Game, game) || active == value) return;
            active = value;
        }
        Changed?.Invoke();
    }
    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; }
        tool.onRaceBegin -= OnRaceBegin;
        tool.onRaceEnd -= OnRaceEnd;
        tool.onGameEnded -= OnGameEnded;
        tool.onGameUninitialized -= OnRaceEnd;
        tool.onGameStateChanged -= OnState;
        Detach();
    }
}
