using System.Diagnostics;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

public sealed class Wrc7IntegrationProvider : IGameIntegrationProvider
{
    private readonly SemaphoreSlim injectionLock = new(1, 1);
    public Type ConfigurationType => typeof(Wrc7Config);
    public IReadOnlyList<GameSettingField> Fields { get; } = [new("controlsEnabled", "game.wrc7.enable", GameSettingFieldKind.Boolean,
        Confirmation: new("game.wrc7.title", "game.wrc7.warning", "game.wrc7.inject", WhenEnablingOnly: true))];
    public IReadOnlyList<string> InformationKeys => ["game.wrc7.limitations"];
    public IReadOnlyList<GameIntegrationAction> Actions { get; } = [new("inject", "game.wrc7.inject",
        Confirmation: new("game.wrc7.title", "game.wrc7.warning", "game.wrc7.inject"),
        SuccessTitleKey: "game.wrc7.title", FailureTitleKey: "game.wrc7.title", ShowSuccessMessage: true)];
    public TimeSpan StatusRefreshInterval => TimeSpan.FromSeconds(1);
    public object GetFieldValue(IGameConfig configuration, string fieldId) => fieldId == "controlsEnabled"
        ? ((Wrc7Config)configuration).ControlsEnabled : throw new ArgumentOutOfRangeException(nameof(fieldId));
    public void SetFieldValue(IGameConfig configuration, string fieldId, object? value, IGame game)
    {
        if (fieldId != "controlsEnabled") throw new ArgumentOutOfRangeException(nameof(fieldId));
        var config = (Wrc7Config)configuration;
        config.ControlsEnabled = Convert.ToBoolean(value);
        if (config.ControlsEnabled) GameRuntimeNotifications.NotifyLocalBridgeControlsEnabled(game);
    }
    public GameIntegrationStatus GetStatus(IGameConfig configuration, IGame game)
    {
        var info = ((ILocalGameBridgeControl)game).GetLocalBridgeDiagnostics();
        var reader = (Wrc7GameDataReader)game.GameDataReader;
        return new(info.UnavailableReasonKey ?? (!info.IsEnabled ? "game.wrc7.disabled" : reader.StatusKey),
            EnabledActionIds: info.IsEnabled && info.IsAvailable && game.IsRunning && game.IsInitialized && !info.IsInjected
                ? new HashSet<string> { "inject" } : new HashSet<string>());
    }
    public async Task<GameIntegrationActionResult> ExecuteActionAsync(string actionId, IGameConfig configuration, IGame game, CancellationToken cancellationToken)
    {
        if (actionId != "inject") throw new ArgumentOutOfRangeException(nameof(actionId));
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return new(false, "game.wrc7.windowsOnly", MessageIsResourceKey: true);
        await injectionLock.WaitAsync(cancellationToken);
        try
        {
            if (!((Wrc7Config)configuration).ControlsEnabled) return new(false, "game.wrc7.disabled", MessageIsResourceKey: true);
            var reader = (Wrc7GameDataReader)game.GameDataReader;
            if (reader.VoiceUnavailable) return new(false, reader.StatusKey, MessageIsResourceKey: true);
            if (reader.BridgeConnected) return new(true, reader.StatusKey, MessageIsResourceKey: true);
            if (OperatingSystem.IsLinux())
            {
                var result = await reader.InjectProtonAsync(cancellationToken);
                if (result.Succeeded) GameRuntimeNotifications.NotifyLocalBridgeInjected(game);
                return result;
            }
            if (!OperatingSystem.IsWindows()) return new(false, "game.wrc7.windowsOnly", MessageIsResourceKey: true);
            using var process = Process.GetProcessesByName("WRC7").FirstOrDefault();
            if (process is null) return new(false, "game.wrc7.startGame", MessageIsResourceKey: true);
            if (!KtGameImage.Inspect(process, KtProtonGame.Wrc7).LiveAudio)
                return new(false, "game.wrc7.unsupportedVoice", MessageIsResourceKey: true);
            await reader.Listening.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            if (reader.VoiceUnavailable) return new(false, reader.StatusKey, MessageIsResourceKey: true);
            using var injector = new Process { StartInfo = new(Path.Combine(Wrc7.BridgeDirectory, "Wrc7BridgeAbsoluteInject.exe"))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
            injector.StartInfo.ArgumentList.Add(process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            injector.Start();
            var stdout = injector.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = injector.StandardError.ReadToEndAsync(cancellationToken);
            await injector.WaitForExitAsync(cancellationToken);
            var output = await stdout; var error = await stderr;
            if (injector.ExitCode != 0) return new(false, error + output);
            await reader.BridgeReady.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            GameRuntimeNotifications.NotifyLocalBridgeInjected(game);
            return new(true, reader.StatusKey, MessageIsResourceKey: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            NLog.LogManager.GetCurrentClassLogger().Error(error, "WRC7 injection failed");
            return new(false, error.Message);
        }
        finally { injectionLock.Release(); }
    }
}
