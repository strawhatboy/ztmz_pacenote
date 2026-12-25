using System.Reflection;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Tests.Base;

[CollectionDefinition("ConfigStartup", DisableParallelization = true)]
public sealed class ConfigStartupCollection;

[Collection("ConfigStartup")]
public sealed class ConfigStartupTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly string _defaults = Config.CONFIG_FILE;
    private readonly string _user = Config.USER_CONFIG_FILE;
    private readonly FieldInfo _singleton = typeof(Config).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? _original;

    public ConfigStartupTest()
    {
        _original = _singleton.GetValue(null);
        _singleton.SetValue(null, null);
        Config.CONFIG_FILE = Path.Combine(_root.FullName, "config.json");
        Config.USER_CONFIG_FILE = Path.Combine(_root.FullName, "userconfig.json");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentFirstLaunchPublishesOneConfiguration(bool shippedDefaults)
    {
        if (shippedDefaults) Config.Load(true);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 32).Select(async _ =>
        {
            await start.Task;
            return Config.Instance;
        }).ToArray();
        start.SetResult();
        var instances = await Task.WhenAll(tasks);
        Assert.All(instances, instance => Assert.Same(instances[0], instance));
        instances[0].UI_PlaybackGainDb = -6;
        instances[0].SaveUserConfig();
        using var file = JsonDocument.Parse(File.ReadAllText(Config.USER_CONFIG_FILE));
        Assert.Equal(-6, file.RootElement.GetProperty("UI_PlaybackGainDb").GetDouble());
        Assert.False(file.RootElement.TryGetProperty("ReplaySave", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"UI_Mute\":")]
    public void UnreadableSettingsArePreservedAndRecreated(string broken)
    {
        File.WriteAllText(Config.USER_CONFIG_FILE, broken);
        var config = Config.Instance;
        Assert.Equal(broken, File.ReadAllText(Assert.Single(_root.GetFiles("userconfig.json.*.invalid")).FullName));
        Assert.Equal("{}", File.ReadAllText(Config.USER_CONFIG_FILE));
        Assert.NotNull(config.SupportedAudioTypes);
    }

    [Fact]
    public void InvalidOverrideDoesNotDiscardOtherPreferencesOrDuplicateDashboardIds()
    {
        File.WriteAllText(Config.USER_CONFIG_FILE, """
            {"UI_Mute":true,"UI_PlaybackGainDb":-6,"ReplaySaveInterval":"invalid","DashboardOutputTargets":{"Pedals":1,"pedals":2}}
            """);
        var config = Config.Instance;
        Assert.Equal(-6, config.UI_PlaybackGainDb);
        Assert.Equal(Config.Load(true).ReplaySaveInterval, config.ReplaySaveInterval);
        Assert.Equal(DashboardOutputTarget.Web, config.GetDashboardOutputTarget("PEDALS", false));
        config.SaveUserConfig();
        using var file = JsonDocument.Parse(File.ReadAllText(Config.USER_CONFIG_FILE));
        Assert.False(file.RootElement.TryGetProperty("UI_Mute", out _));
        Assert.Equal("invalid", file.RootElement.GetProperty("ReplaySaveInterval").GetString());
    }

    public void Dispose()
    {
        Config.CONFIG_FILE = _defaults;
        Config.USER_CONFIG_FILE = _user;
        _singleton.SetValue(null, _original);
        _root.Delete(true);
    }
}
