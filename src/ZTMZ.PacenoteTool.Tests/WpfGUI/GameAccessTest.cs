using System.ComponentModel;
using System.Diagnostics;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Services;
using Code = ZTMZ.PacenoteTool.Base.Game.PrerequisitesCheckResultCode;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public class GameAccessTest
{
    [Theory]
    [InlineData(true, false, false, Code.GAME_ELEVATED, true)]
    [InlineData(true, false, true, Code.OPTIONAL_GAME_ELEVATED, true)]
    [InlineData(true, true, false, Code.GAME_ACCESS_DENIED, false)]
    [InlineData(true, null, false, Code.GAME_ACCESS_DENIED, false)]
    [InlineData(null, false, false, Code.GAME_ACCESS_DENIED, false)]
    [InlineData(false, false, true, Code.OPTIONAL_GAME_ACCESS_DENIED, false)]
    public void RestartRequiresConfirmedMismatch(bool? game, bool? tool, bool optional, Code expected, bool restart)
    {
        var result = ProcessGamePrerequisites.Classify(42, 5, optional, game, tool)!.Result();
        Assert.Equal(expected, result.Code);
        Assert.False(result.IsOK);
        Assert.False(GameSetupPrompt.CanRepair(result));
        var prompt = GameSetupPrompt.Create(new DirtRally2(), result, key => key);
        Assert.Null(prompt.ActionLabel);
        Assert.Equal(expected, prompt.ProcessIssue);
        Assert.Equal(restart, GameSetupPrompt.CanRestartElevated(prompt.ProcessIssue));
    }

    [Fact]
    public void OtherFailuresDoNotRecommendElevation()
    {
        Assert.Null(ProcessGamePrerequisites.Classify(42, 87, false, true, false));
        Assert.False(GameSetupPrompt.CanRestartElevated(Code.PORT_ACCESS_DENIED));
        var prompt = GameSetupPrompt.Create(new DirtRally2(), new() { Code = Code.GAME_VERSION_UNSUPPORTED }, key => key);
        Assert.Contains("gameAccess.update", prompt.Message);
        Assert.DoesNotContain("gameAccess.normal", prompt.Message);
        Assert.False(GameSetupPrompt.CanRestartElevated(prompt.ProcessIssue));
    }

    [Fact]
    public void WindowsCanReadOwnElevationWithoutChangingIt()
    {
        Assert.NotNull(ProcessGamePrerequisites.ReadElevation(Environment.ProcessId));
    }

    private sealed class TestChecker : ProcessGamePrerequisites
    {
        public bool Denied { get; set; }
        internal override Failure? Probe(IGame game) => Denied ? Classify(42, 5, false, true, false) : null;
    }

    [Fact]
    public async Task DenialAfterGoodCheckShowsOnceAndClearsOnRecoveryOrExit()
    {
        var game = new DirtRally2 { IsRunning = true };
        Assert.IsAssignableFrom<ProcessGamePrerequisites>(game.GamePrerequisiteChecker);
        var checker = new TestChecker();
        var messages = new List<GameSetupPrompt>();
        using var setup = new GameSetupCoordinator(checker.CheckPrerequisites, _ => Assert.Fail("Unexpected repair"),
            (_, _) => throw new InvalidOperationException(), prompt => { messages.Add(prompt); return Task.CompletedTask; }, key => key);
        await setup.RequestAsync(game);
        checker.Denied = true;
        Assert.Equal(Code.GAME_ELEVATED, checker.CheckPrerequisites(game).Code);
        await setup.RequestAsync(game);
        await setup.RequestAsync(game);
        Assert.Equal(Code.GAME_ELEVATED, Assert.Single(messages).ProcessIssue);
        checker.Denied = false;
        Assert.True(checker.CheckPrerequisites(game).IsOK);
        checker.Denied = true;
        Assert.False(checker.CheckPrerequisites(game).IsOK);
        game.IsRunning = false;
        Assert.Null(checker.CheckAccess(game, allowCached: true));
        await setup.GameStoppedAsync(game);
        game.IsRunning = true;
        await setup.RequestAsync(game);
        Assert.Equal(2, messages.Count);
    }

    [Fact]
    public void CancellingWindowsPromptKeepsCurrentInstance()
    {
        Assert.False(GameAccessDialog.StartReplacement("ztmz.exe", _ => throw new Win32Exception(1223)));
        Assert.Throws<Win32Exception>(() => GameAccessDialog.StartReplacement("ztmz.exe", _ => throw new Win32Exception(5)));
        Assert.Throws<InvalidOperationException>(() => GameAccessDialog.StartReplacement("ztmz.exe", _ => null));
    }

    [Fact]
    public void RestartOnlyLaunchesZtmzWithTheHandoffFlag()
    {
        Assert.True(GameAccessDialog.StartReplacement("ztmz.exe", info =>
        {
            Assert.Equal("ztmz.exe", info.FileName);
            Assert.True(info.UseShellExecute);
            Assert.Equal("runas", info.Verb);
            Assert.Equal("--wait-for-ztmz-exit", info.Arguments);
            Assert.Equal(AppContext.BaseDirectory, info.WorkingDirectory);
            return new Process();
        }));
    }
}
