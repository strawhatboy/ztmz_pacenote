using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.KT;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class GameSetupTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(8)]
    public void StaleGameSelectionUsesTheFirstAvailableGameOrWaitsForDiscovery(int savedIndex)
    {
        using var tool = new ZTMZPacenoteTool();
        tool.SetGame(savedIndex);
        Assert.Null(tool.CurrentGame);
        var first = new DirtRally2();
        tool.Games.AddRange([first, new DirtRally()]);
        tool.SetGame(savedIndex);
        Assert.Same(first, tool.CurrentGame);
    }

    private static string Text(string key) => key switch
    {
        "dialog.gameSetup.title" => "Set up {0}",
        "dialog.gameSetup.udpRequired" => "Enable {0} at {1}",
        "dialog.gameSetup.portInUse" => "{0}: port {1} is occupied",
        "outgauge" => "Enable OutGauge in BeamNG at {0}",
        _ => key
    };
    private static PrerequisitesCheckResult Required() => new() { Code = PrerequisitesCheckResultCode.PORT_NOT_OPEN, IsOK = false };
    private static PrerequisitesCheckResult Ready() => new() { Code = PrerequisitesCheckResultCode.OK };

    [Fact]
    public void OnlyASuccessfulPrerequisiteCodeCanReportHealthy()
    {
        foreach (var code in Enum.GetValues<PrerequisitesCheckResultCode>())
        {
            var result = new PrerequisitesCheckResult { Code = code };
            Assert.Equal(code == PrerequisitesCheckResultCode.OK, result.IsOK);
        }
        Assert.False(new PrerequisitesCheckResult { Code = PrerequisitesCheckResultCode.OK, IsOK = false }.IsOK);
    }

    [Theory]
    [InlineData(PrerequisitesCheckResultCode.GAME_ACCESS_DENIED, false)]
    [InlineData(PrerequisitesCheckResultCode.GAME_ELEVATED, false)]
    [InlineData(PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED, false)]
    [InlineData(PrerequisitesCheckResultCode.OPTIONAL_GAME_ACCESS_DENIED, true)]
    [InlineData(PrerequisitesCheckResultCode.OPTIONAL_GAME_ELEVATED, true)]
    public async Task SuccessfulManualCheckDoesNotSuppressFirstRuntimeWarning(
        PrerequisitesCheckResultCode code, bool optional)
    {
        var game = new DirtRally2();
        var messages = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(
            _ => game.IsRunning ? new() { Code = code, IsOK = false } : Ready(),
            _ => Assert.Fail("No repair expected"), (_, _) => Task.FromResult(false),
            message => { messages.Add(message); return Task.CompletedTask; }, Text);

        await setup.RequestAsync(game, manual: true);
        Assert.False(Assert.Single(messages).IsFailure);
        game.IsRunning = true;
        await setup.RequestAsync(game);
        await setup.RequestAsync(game);
        Assert.Equal(2, messages.Count);
        Assert.Equal(code, messages[1].ProcessIssue);
        Assert.Equal(optional, GameSetupPrompt.IsOptionalProcessIssue(code.ToString()));
    }

    [Fact]
    public async Task RuntimeFailureIsShownEvenWhenConfigurationIsCorrect()
    {
        var messages = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ => Ready(), _ => Assert.Fail("No repair expected"),
            (_, _) => Task.FromResult(false), message => { messages.Add(message); return Task.CompletedTask; }, Text);
        await setup.RequestAsync(new WRC(), new() { Code = PrerequisitesCheckResultCode.UNKNOWN });
        Assert.Contains("unknown", Assert.Single(messages).Message);
    }

    [Fact]
    public void BindFailureUsesReportedPortInsteadOfTelemetryPort()
    {
        var prompt = GameSetupPrompt.Create(new WRC(), new()
        { Code = PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE, Params = [44445] }, Text);
        Assert.Contains("44445", prompt.Message);
        Assert.DoesNotContain("30002", prompt.Message);
    }

    [Fact]
    public void UdpSetupDialogUsesGameAndEndpointWithoutLegacyMessageArguments()
    {
        var game = new WRC();
        var prompt = GameSetupPrompt.Create(game, Required(), Text);
        Assert.Contains(game.Name, prompt.Title);
        Assert.Contains("127.0.0.1:30002", prompt.Message);
        Assert.NotNull(prompt.ActionLabel);
    }

    [Fact]
    public async Task ApprovedRepairWaitsForNormalExitAndRechecks()
    {
        var game = new WRC { IsRunning = true };
        int repairs = 0, checks = 0, prompts = 0;
        var messages = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ => { checks++; return repairs == 0 ? Required() : Ready(); },
            _ => repairs++, (prompt, _) => { prompts++; Assert.Contains("configureOnExit", prompt.ActionLabel); return Task.FromResult(true); },
            message => { messages.Add(message); return Task.CompletedTask; }, Text);
        await setup.RequestAsync(game);
        await setup.RequestAsync(game);
        Assert.Equal(0, repairs);
        Assert.Equal(1, prompts);
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(1, repairs);
        Assert.Equal(3, checks);
        Assert.Contains("configured", Assert.Single(messages).Message);
    }

    [Fact]
    public async Task BackgroundGameExitCompletesDeferredSetupWithoutEndingCurrentGame()
    {
        using var tool = new ZTMZPacenoteTool();
        var previous = new WRC { IsRunning = true };
        var current = new DirtRally2();
        tool.Games.AddRange([previous, current]);
        var repairs = 0;
        using var setup = new GameSetupCoordinator(_ => repairs == 0 ? Required() : Ready(),
            _ => repairs++, (_, _) => Task.FromResult(true), _ => Task.CompletedTask, Text);
        await setup.RequestAsync(previous);
        Assert.Equal(0, repairs);

        await tool.SetGame(current);
        current.IsRunning = true;
        var ended = new List<IGame>();
        Task cleanup = Task.CompletedTask;
        tool.onGameEnded += ended.Add;
        tool.onGameProcessExited += game => cleanup = setup.GameStoppedAsync(game);
        tool.HandleGameProcessExit(previous.Executable);
        await cleanup;

        Assert.False(previous.IsRunning);
        Assert.Equal(1, repairs);
        Assert.Empty(ended);
        Assert.Same(current, tool.CurrentGame);
        Assert.True(current.IsRunning);
    }

    [Fact]
    public async Task CancelDoesNotWriteAndManualCheckCanRetry()
    {
        var game = new WRC();
        int repairs = 0, prompts = 0;
        using var setup = new GameSetupCoordinator(_ => Required(), _ => repairs++,
            (_, _) => { prompts++; return Task.FromResult(false); }, _ => Task.CompletedTask, Text);
        await setup.RequestAsync(game);
        await setup.RequestAsync(game);
        await setup.RequestAsync(game, manual: true);
        await setup.GameStoppedAsync(game);
        Assert.Equal(2, prompts);
        Assert.Equal(0, repairs);
    }

    [Fact]
    public async Task ShutdownCancelsApprovedPendingRepair()
    {
        var game = new WRC { IsRunning = true };
        int repairs = 0;
        var setup = new GameSetupCoordinator(_ => Required(), _ => repairs++, (_, _) => Task.FromResult(true), _ => Task.CompletedTask, Text);
        await setup.RequestAsync(game);
        setup.Dispose();
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(0, repairs);
    }

    [Fact]
    public async Task IneffectiveRepairIsReportedAsFailureNotSuccess()
    {
        var game = new WRC();
        var messages = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ => Required(), _ => { }, (_, _) => Task.FromResult(true),
            message => { messages.Add(message); return Task.CompletedTask; }, Text);
        await setup.RequestAsync(game);
        Assert.Contains("forceFixError", Assert.Single(messages).Title);
        Assert.Contains("127.0.0.1:30002", messages[0].Message);
    }

    [Fact]
    public async Task StateChangedWhileDialogOpenIsRecheckedBeforeWriting()
    {
        var game = new WRC();
        bool ready = false;
        int repairs = 0;
        using var setup = new GameSetupCoordinator(_ => ready ? Ready() : Required(), _ => repairs++,
            (_, _) => { ready = true; return Task.FromResult(true); }, _ => Task.CompletedTask, Text);
        await setup.RequestAsync(game);
        Assert.Equal(0, repairs);
    }

    [Fact]
    public void BeamNgInstructionsUseConfiguredPortAndMissingFolderDoesNotOfferInstall()
    {
        var game = new WRC();
        var result = new PrerequisitesCheckResult { Code = PrerequisitesCheckResultCode.SETUP_REQUIRED,
            Params = ["missing-user-folder"], RepairAvailable = false, SetupInstructionsKey = "outgauge" };
        var prompt = GameSetupPrompt.Create(game, result, Text);
        Assert.Null(prompt.ActionLabel);
        Assert.Contains("127.0.0.1:30002", prompt.Message);
        Assert.Contains("setupUserFolderRequired", prompt.Message);
    }

    [Fact]
    public void EveryUdpProviderExposesReusableManualSetupAction()
    {
        var provider = Assert.IsAssignableFrom<IGameIntegrationProvider>(BuiltInGameSettingsProviders.Find(new UdpGameConfig()));
        Assert.Contains(provider.Actions, action => action.Id == "setup");
    }

    [Fact]
    public async Task SafePortRepairIsDeferredSharedAndDoesNotOverwriteANewerChoice()
    {
        var game = new WRC { IsRunning = true };
        var udp = (UdpGameConfig)game.GameConfigurations[UdpGameConfig.Name];
        var previous = udp.Port;
        var writes = new List<int>();
        using var setup = new GameSetupCoordinator(_ => Ready(), _ => writes.Add(udp.Port),
            (prompt, _) => { Assert.NotNull(prompt.ActionLabel); return Task.FromResult(true); },
            _ => Task.CompletedTask, Text, (_, old) => old + 1);
        await setup.RequestAsync(game, new() { Code = PrerequisitesCheckResultCode.PORT_ACCESS_DENIED, Params = [previous] });
        Assert.Empty(writes);
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(previous + 1, Assert.Single(writes));
        game.IsRunning = true;
        await setup.RequestAsync(game, new() { Code = PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE, Params = [udp.Port] });
        udp.Port = previous + 5; // User changed the setting after approving the deferred action.
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Single(writes);
        Assert.Equal(previous + 5, udp.Port);
    }

    [Fact]
    public async Task RestartDuringDeferredRecheckWaitsForTheNextExit()
    {
        var game = new WRC { IsRunning = true };
        var repairs = 0;
        var checks = 0;
        var shown = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ =>
        {
            if (++checks == 2) game.IsRunning = true;
            return repairs == 0 ? Required() : Ready();
        }, _ => repairs++, (_, _) => Task.FromResult(true),
            message => { shown.Add(message); return Task.CompletedTask; }, Text);
        await setup.RequestAsync(game);
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(0, repairs);
        Assert.Empty(shown);
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(1, repairs);
        Assert.Contains("configured", Assert.Single(shown).Message);
    }

    [Fact]
    public async Task OldSafePortConsentCannotRepairDifferentSettings()
    {
        var game = new WRC { IsRunning = true };
        var udp = (UdpGameConfig)game.GameConfigurations[UdpGameConfig.Name];
        var repairs = 0;
        var shown = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ => Required(), _ => repairs++,
            (_, _) => Task.FromResult(true), message => { shown.Add(message); return Task.CompletedTask; }, Text);
        await setup.RequestAsync(game, new()
        {
            Code = PrerequisitesCheckResultCode.PORT_ALREADY_IN_USE,
            Params = [udp.Port]
        });
        udp.Port++;
        game.IsRunning = false;
        await setup.GameStoppedAsync(game);
        Assert.Equal(0, repairs);
        Assert.Empty(shown);
    }

    [Fact]
    public async Task CheckFailingAfterGameExitDoesNotDisplayAStaleError()
    {
        var game = new WRC { IsRunning = true };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(_ =>
        {
            started.SetResult();
            proceed.Task.GetAwaiter().GetResult();
            throw new IOException("Game exited");
        }, _ => Assert.Fail("Unexpected repair"), (_, _) => Task.FromResult(false),
            message => { shown.Add(message); return Task.CompletedTask; }, Text);
        var request = setup.RequestAsync(game);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            game.IsRunning = false;
            await setup.GameStoppedAsync(game);
        }
        finally { proceed.SetResult(); }
        await request;
        Assert.Empty(shown);
    }

    [Fact]
    public async Task FailedSafePortWriteRollsBackAndCancellationNeverWrites()
    {
        var game = new WRC();
        var udp = (UdpGameConfig)game.GameConfigurations[UdpGameConfig.Name];
        var previous = udp.Port;
        var writes = new List<int>();
        var messages = new List<GameSetupPrompt>();
        bool approve = false;
        using var setup = new GameSetupCoordinator(_ => Ready(), _ =>
        {
            writes.Add(udp.Port);
            if (udp.Port != previous) throw new IOException("write failed");
        }, (_, _) => Task.FromResult(approve), message => { messages.Add(message); return Task.CompletedTask; }, Text, (_, old) => old + 1);
        var failure = new PrerequisitesCheckResult { Code = PrerequisitesCheckResultCode.PORT_ACCESS_DENIED, Params = [previous] };
        await setup.RequestAsync(game, failure);
        Assert.Empty(writes);
        approve = true;
        await setup.RequestAsync(game, failure, manual: true);
        Assert.Equal(new[] { previous + 1, previous }, writes);
        Assert.Equal(previous, udp.Port);
        Assert.Contains("forceFixError", Assert.Single(messages).Title);
    }

    [Fact]
    public void BindFailureForAnotherPortCannotRewriteTelemetrySettings()
    {
        var game = new WRC();
        Assert.Null(GameSetupPrompt.Create(game, new()
        { Code = PrerequisitesCheckResultCode.PORT_ACCESS_DENIED, Params = [44445] }, Text).ActionLabel);
    }
}
