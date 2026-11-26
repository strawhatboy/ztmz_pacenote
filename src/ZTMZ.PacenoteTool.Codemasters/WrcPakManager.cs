using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net.Http;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class WrcPakManager : IGameModManager, IGameModSetup
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(15) };
    private readonly Func<string?> _findPaks;
    private readonly Func<string> _cache;
    private readonly HttpClient _http;
    public WrcPakManager() : this(WrcSteamSetup.FindPaks, () =>
        AppLevelVariables.Instance.GetPath(Path.Combine("cache", "eawrc-volumes")), Client) { }

    internal WrcPakManager(Func<string?> findPaks, Func<string> cache, HttpClient http) =>
        (_findPaks, _cache, _http) = (findPaks, cache, http);

    public string CheckSetup() => WrcSteamSetup.Check();
    public string SetupActionKey => "game.wrc.mods.addOption";
    public bool CanConfigure(string statusKey) => statusKey == "game.wrc.mods.missingOption";
    public void Configure() => WrcSteamSetup.Configure();

    private static GameModStatus Status(GameModInstallState state, string key, params GameModActionKind[] actions) =>
        new(state, key, [], actions.Append(GameModActionKind.OpenReleasePage).ToHashSet());

    private static async Task<(GameModStatus Status, string? InstalledPath)> InspectAsync(
        string? directory, GameModDefinition mod, bool running, CancellationToken token)
    {
        if (directory is null || mod.Pak is not { } pak)
            return (Status(GameModInstallState.Unavailable, "game.wrc.mods.pathMissing"), null);
        var names = pak.PreviousFiles.Select(p => p.FileName).Concat(pak.LegacyNames).Prepend(pak.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        string? installed = null;
        bool current = false;
        foreach (var name in names)
        {
            string path = Path.Combine(directory, name);
            var file = new FileInfo(path);
            if (file.LinkTarget != null || Directory.Exists(path))
                return (Status(GameModInstallState.Conflict, "gameMods.status.modified"), null);
            if (!file.Exists) continue;
            if (installed != null)
                return (Status(GameModInstallState.Conflict, "gameMods.status.conflict"), null);
            current = name.Equals(pak.FileName, StringComparison.OrdinalIgnoreCase) && file.Length == pak.SizeBytes
                && await WrcPakDownload.HasHashAsync(path, mod.Sha256, token);
            if (!current)
            {
                var known = false;
                foreach (var old in pak.PreviousFiles.Where(p => p.FileName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    if (await WrcPakDownload.HasHashAsync(path, old.Sha256, token)) { known = true; break; }
                if (!known) return (Status(GameModInstallState.Conflict, "gameMods.status.modified"), null);
            }
            installed = path;
        }
        var state = installed == null ? GameModInstallState.NotInstalled :
            current ? GameModInstallState.Installed : GameModInstallState.UpdateAvailable;
        if (running) return (Status(state, "game.wrc.mods.closeGame"), installed);
        return state switch
        {
            GameModInstallState.Installed => (Status(state, "game.wrc.mods.installed", GameModActionKind.Uninstall), installed),
            GameModInstallState.UpdateAvailable => (Status(state, "gameMods.status.updateAvailable",
                GameModActionKind.Update, GameModActionKind.Uninstall), installed),
            _ => (Status(state, "gameMods.status.notInstalled", GameModActionKind.Install), null)
        };
    }

    private static bool Running(IGame game)
    {
        if (game.IsRunning) return true;
        foreach (var name in new[] { "WRC", "WRC.exe" })
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) return true;
        }
        return false;
    }

    public Task<GameModStatus> GetStatusAsync(GameModDefinition mod, IReadOnlyList<GameModDefinition> catalog,
        IGame game, CancellationToken token) => Task.Run(async () =>
            (await InspectAsync(_findPaks(), mod, Running(game), token)).Status, token);

    public async Task<GameModOperationResult> ExecuteActionAsync(GameModDefinition mod, IReadOnlyList<GameModDefinition> catalog,
        GameModActionKind action, IGame game, IProgress<GameModOperationProgress>? progress, CancellationToken token)
    {
        try
        {
            return await Task.Run(async () =>
            {
                var dir = _findPaks();
                if (dir == null) return new GameModOperationResult(false, "game.wrc.mods.pathMissing");
                using var gate = new FileStream(Path.Combine(dir, ".ztmz-paks.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                var state = await InspectAsync(dir, mod, Running(game), token);
                if (action == GameModActionKind.OpenReleasePage || state.Status.EnabledActions?.Contains(action) != true || Running(game))
                    return new GameModOperationResult(false, "gameMods.result.actionUnavailable");
                if (action == GameModActionKind.Uninstall)
                {
                    token.ThrowIfCancellationRequested();
                    File.Delete(state.InstalledPath!);
                    return new GameModOperationResult(true, "game.wrc.mods.removed");
                }
                var temp = Path.Combine(dir, ".ztmz-" + Guid.NewGuid().ToString("N") + ".installing");
                var destination = Path.Combine(dir, mod.Pak!.FileName);
                try
                {
                    await WrcPakDownload.ExtractAsync(_http, _cache(), mod, temp, progress, token);
                    state = await InspectAsync(dir, mod, Running(game), token);
                    if (state.Status.EnabledActions?.Contains(action) != true || Running(game))
                        return new GameModOperationResult(false, "gameMods.result.actionUnavailable");
                    token.ThrowIfCancellationRequested();
                    bool same = string.Equals(destination, state.InstalledPath, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                    File.Move(temp, destination, overwrite: same);
                    if (!same && state.InstalledPath != null)
                    {
                        try { File.Delete(state.InstalledPath); }
                        catch { File.Delete(destination); throw; }
                    }
                    return new GameModOperationResult(true, action == GameModActionKind.Update ?
                        "gameMods.result.updated" : "gameMods.result.installed");
                }
                finally { File.Delete(temp); }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(false, "gameMods.result.cancelled"); }
        catch (Exception e) { return new(false, e.Message, false); }
    }
}
