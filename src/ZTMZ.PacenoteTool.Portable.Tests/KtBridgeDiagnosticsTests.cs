using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class KtBridgeDiagnosticsTests
{
    [Theory]
    [InlineData("wrc7", "fmodstudio64.dll")]
    [InlineData("wrc9", "fmodstudio.dll")]
    public void StartupDoesNotBlockOneFeatureOnAnUnrelatedModule(string id, string audio)
    {
        var game = KtProtonGame.FromId(id);
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.False(KtGameStartup.CanOpen(game, modules, () => false));
        modules.Add("PhysX64_s.dll");
        Assert.True(KtGameStartup.CanOpen(game, modules, () => false));
        Assert.False(KtGameStartup.CanOpen(game, modules, () => true));
        Assert.False(KtGameStartup.CanOpen(KtProtonGame.Generations, modules, () => false));
        modules.Clear();
        modules.Add(audio);
        Assert.True(KtGameStartup.CanOpen(game, modules, () => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1234)]
    public void PhysicsCanLoadLateAndFinalCompatibilityResultIsCached(int result)
    {
        int calls = 0;
        var source = new KtPhysicsSource(() => ++calls switch
        {
            1 => null,
            2 => throw new IOException("file temporarily unavailable"),
            _ => (ulong)result
        });
        Assert.Equal(0UL, source.Get(0));
        Assert.Equal(0UL, source.Get(100));
        Assert.Equal(1, calls);
        Assert.Equal(0UL, source.Get(5000));
        Assert.Equal((ulong)result, source.Get(10000));
        Assert.Equal((ulong)result, source.Get(20000));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task UnreadablePacenotesDoNotReportAnUnsupportedGameEdition()
    {
        using var live = new WrcGenerationsLiveSession(0, "", _ => { },
            catalogLoader: () => throw new InvalidDataException("Missing game definitions"));
        await Assert.ThrowsAsync<InvalidDataException>(() => live.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(KtVoiceFailure.Definitions, live.Failure);
        Assert.Equal("game.wrcg.voiceDefinitions", KtSessionStatus.FailureKey(KtProtonGame.Generations, live.Failure));
        Assert.Null(live.ConnectionId);
    }

    [Theory]
    [InlineData("wrc7", Wrc7Config.Name)]
    [InlineData("wrc9", Wrc9Config.Name)]
    [InlineData("wrcg", WrcGenerationsConfig.Name)]
    public void DisabledBridgeReportsTheSameStateInSettingsAndDiagnostics(string id, string configName)
    {
        IGame game = id switch
        {
            "wrc7" => new Wrc7(),
            "wrc9" => new Wrc9(),
            _ => new WrcGenerations()
        };
        game.IsRunning = true;
        var provider = Assert.Single(((IGameWithIntegrationProviders)game).IntegrationProviders);
        var settings = provider.GetStatus(game.GameConfigurations[configName], game);
        var diagnostics = ((ILocalGameBridgeControl)game).GetLocalBridgeDiagnostics();
        Assert.Equal($"game.{id}.disabled", settings.MessageKey);
        Assert.Empty(settings.EnabledActionIds!);
        Assert.False(diagnostics.IsEnabled);
        Assert.Equal(I18NLoader.Instance[settings.MessageKey], diagnostics.Detail);
    }
}
