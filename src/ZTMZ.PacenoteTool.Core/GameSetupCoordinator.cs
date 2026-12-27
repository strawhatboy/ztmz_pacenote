#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using System.Net;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Core;

/// <summary>Shared setup consent, deferred repairs and rechecks for both desktop UIs.</summary>
public sealed class GameSetupCoordinator : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<IGame, object> requests = new();
    private readonly Dictionary<IGame, int?> pending = new();
    private readonly Func<IPAddress, int, int> findSafePort;
    private readonly Func<IGame, PrerequisitesCheckResult> check;
    private readonly Action<IGame> repair;
    private readonly Func<GameSetupPrompt, Func<bool>, Task<bool>> confirm;
    private readonly Func<GameSetupPrompt, Task> show;
    private readonly Func<string, string> text;
    private bool disposed;

    public GameSetupCoordinator(Func<IGame, PrerequisitesCheckResult> check, Action<IGame> repair,
        Func<GameSetupPrompt, Func<bool>, Task<bool>> confirm, Func<GameSetupPrompt, Task> show,
        Func<string, string> text, Func<IPAddress, int, int>? findSafePort = null)
    {
        this.findSafePort = findSafePort ?? ((address, previous) => UdpPortFinder.FindAvailablePort(address, previous));
        this.check = check; this.repair = repair; this.confirm = confirm; this.show = show; this.text = text;
        GameRuntimeNotifications.GameSetupRequested += OnManualRequest;
    }
    private void OnManualRequest(IGame game) => _ = RequestAsync(game, manual: true);
    public void Request(IGame game) => _ = RequestAsync(game);

    public async Task RequestAsync(IGame game, PrerequisitesCheckResult? failure = null, bool manual = false)
    {
        var request = new object();
        lock (gate)
        {
            if (disposed || pending.ContainsKey(game) || (!manual && requests.ContainsKey(game))) return;
            requests[game] = request;
        }
        bool Current() { lock (gate) return !disposed && requests.TryGetValue(game, out var value) && value == request; }
        try
        {
            using var lease = await InjectionConfirmationQueue.EnterAsync();
            if (!Current()) return;
            var result = await Task.Run(() => check(game));
            // Binding failures may not be represented by the game's file checker.
            if (failure?.Code is PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE or PrerequisitesCheckResultCode.PORT_ACCESS_DENIED ||
                (result.Code == PrerequisitesCheckResultCode.OK && failure is { Code: not PrerequisitesCheckResultCode.OK } &&
                 !GameSetupPrompt.IsProcessIssue(failure.Code.ToString())))
                result = failure;
            if (result.Code == PrerequisitesCheckResultCode.OK)
            {
                // A clean check before launch must not suppress the first warning once the game starts.
                lock (gate)
                {
                    if (!Current()) return;
                    requests.Remove(game);
                }
                if (manual) await show(GameSetupPrompt.Create(game, result, text));
                return;
            }
            int? blockedPort = GameSetupPrompt.CanSelectSafeUdpPort(game, result)
                ? game.GameConfigurations.Values.OfType<UdpGameConfig>().First().Port : null;
            var prompt = GameSetupPrompt.Create(game, result, text);
            if (!Current()) return;
            if (prompt.ActionLabel is null) { await show(prompt); return; }
            if (!await confirm(prompt, Current) || !Current()) return;
            lock (gate)
            {
                if (disposed) return;
                if (game.IsRunning) { pending[game] = blockedPort; return; }
            }
            await RepairAsync(game, blockedPort);
        }
        catch (Exception error)
        {
            // The game may have exited or been replaced while the check ran on a worker.
            if (Current()) await ReportFailureAsync(game, error);
        }
    }

    public async Task GameStoppedAsync(IGame game)
    {
        bool apply;
        int? blockedPort = null;
        lock (gate)
        {
            requests.Remove(game);
            apply = !disposed && pending.Remove(game, out blockedPort);
        }
        if (!apply) return;
        try
        {
            using var lease = await InjectionConfirmationQueue.EnterAsync();
            lock (gate)
            {
                if (disposed) return;
                if (game.IsRunning) { pending[game] = blockedPort; return; }
            }
            await RepairAsync(game, blockedPort);
        }
        catch (Exception error) { await ReportFailureAsync(game, error); }
    }

    private async Task RepairAsync(IGame game, int? blockedPort)
    {
        var bridgeUpdated = false;
        bool DeferIfRunning()
        {
            lock (gate)
            {
                if (disposed) return true;
                if (!game.IsRunning) return false;
                pending[game] = blockedPort;
                return true;
            }
        }
        var result = await Task.Run(() =>
        {
            // Recheck just before writing: another UI or the game may have changed it.
            if (DeferIfRunning()) return null;
            var before = check(game);
            if (DeferIfRunning()) return null;
            var udp = game.GameConfigurations.Values.OfType<UdpGameConfig>().FirstOrDefault();
            if (blockedPort is { } previous)
            {
                // Consent to replace a blocked port does not authorize a generic setup repair
                // after the player has already picked another port.
                if (udp == null || udp.Port != previous) return null;
                if (before.RepairAvailable == false) throw new InvalidOperationException(GameSetupPrompt.Create(game, before, text).Message);
                var next = findSafePort(IPAddress.Parse(udp.IPAddress), previous);
                if (next is < 1024 or > 65535 || next == previous) throw new InvalidOperationException("No replacement UDP port available.");
                if (udp.Port != previous || DeferIfRunning()) return null;
                udp.Port = next;
                try
                {
                    repair(game);
                    var after = check(game);
                    if (after.Code != PrerequisitesCheckResultCode.OK)
                        throw new InvalidOperationException(GameSetupPrompt.Create(game, after, text).Message);
                    return after;
                }
                catch (Exception error)
                {
                    udp.Port = previous;
                    try { repair(game); }
                    catch (Exception rollback) { throw new AggregateException("UDP port repair and rollback failed.", error, rollback); }
                    throw;
                }
            }
            if (before.Code != PrerequisitesCheckResultCode.OK)
            {
                if (!GameSetupPrompt.CanRepair(before)) throw new InvalidOperationException(GameSetupPrompt.Create(game, before, text).Message);
                repair(game);
                bridgeUpdated = GameSetupPrompt.IsBridgeUpdate(before);
            }
            return check(game);
        });
        if (result == null) return;
        if (result.Code != PrerequisitesCheckResultCode.OK)
            throw new InvalidOperationException(GameSetupPrompt.Create(game, result, text).Message);
        lock (gate) { if (disposed) return; }
        var message = text(bridgeUpdated ? "game.beamng.bridge.updated" : "dialog.gameSetup.configured");
        if (!bridgeUpdated && !string.IsNullOrWhiteSpace(result.SetupInstructionsKey)) message += "\n\n" + GameSetupPrompt.Instructions(game, result, text);
        await show(new(string.Format(text("dialog.gameSetup.title"), game.Name), message));
    }
    private async Task ReportFailureAsync(IGame game, Exception error)
    {
        NLog.LogManager.GetCurrentClassLogger().Error(error, "Game setup failed for {0}", game.Name);
        lock (gate) { if (disposed) return; }
        try { await show(new(text("exception.forceFixError.title"), text("exception.forceFixError.msg") + "\n" + error.Message) { IsFailure = true }); }
        catch (Exception displayError) { NLog.LogManager.GetCurrentClassLogger().Error(displayError, "Could not show game setup failure."); }
    }
    public void Dispose()
    {
        lock (gate) { disposed = true; requests.Clear(); pending.Clear(); }
        GameRuntimeNotifications.GameSetupRequested -= OnManualRequest;
    }
}
