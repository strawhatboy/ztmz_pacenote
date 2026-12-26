using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Tests.Base;

[CollectionDefinition("PlaybackGainRuntime", DisableParallelization = true)]
public sealed class PlaybackGainRuntimeCollection;

[Collection("PlaybackGainRuntime")]
public sealed class PlaybackGainRuntimeTest : IDisposable, IConfigurationLocation
{
    private readonly FieldInfo pathsField = typeof(AppLevelVariables).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? previousPaths;
    public string GetConfiguredDataRoot() => root;
    public void SetConfiguredDataRoot(string path) => throw new NotSupportedException();

    private readonly FieldInfo configField = typeof(Config).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? previousConfig;
    private readonly string previousConfigPath;
    private readonly string root = Path.Combine(Path.GetTempPath(), "ztmz-gain-" + Guid.NewGuid());

    public PlaybackGainRuntimeTest()
    {
        previousConfig = configField.GetValue(null);
        previousConfigPath = Config.USER_CONFIG_FILE;
        configField.SetValue(null, Activator.CreateInstance(typeof(Config), nonPublic: true));
        Directory.CreateDirectory(root);
        previousPaths = pathsField.GetValue(null);
        pathsField.SetValue(null, new AppLevelVariables(this));
        Config.USER_CONFIG_FILE = Path.Combine(root, "userconfig.json");
        Config.Instance.UseDynamicVolume = false;
    }

    [Theory]
    [InlineData(0.5f, 2f, 10f, 20f, 1f)]
    [InlineData(0.5f, 2f, 10f, 10f, 1.2f)]
    [InlineData(1.1f, 1f, 10f, 20f, 1.1f)]
    [InlineData(0.8f, 2f, 0f, 10f, 0.8f)]
    [InlineData(0.8f, 2f, 10f, 0f, 0.8f)]
    public void DynamicSpeedCapsTheFinalRateOnce(float manual, float duration, float speed, float distance, float expected)
    {
        Config.Instance.UseDynamicPlaybackSpeed = true;
        Config.Instance.DynamicPlaybackMaxSpeed = 1.2f;
        var profile = new ProfileManager(UnavailableAudioPlaybackEngineFactory.Instance);
        profile.CurrentPlaySpeed = ZTMZPacenoteTool.RequiredCallSpeed(manual, duration, speed, distance);
        Assert.Equal(expected, profile.CurrentPlaySpeed, 5);
    }

    [Fact]
    public void MixingKeepsCompleteStereoFramesAndAllAudibleSamples()
    {
        Config.Instance.AudioProcessType = (int)AudioProcessType.MixTailAndHead;
        Config.Instance.FactorToRemoveSpaceFromAudioFiles = .01f;
        var clip = new AutoResampledCachedSound([.1f, .2f]);
        Assert.Equal(.2f, clip.Max);
        clip.Append(new float[] { .3f, .4f });
        Assert.Equal(new float[] { .1f, .2f, .3f, .4f }, clip.AudioData);
        Assert.Equal(.4f, clip.Max);

        var padded = new AutoResampledCachedSound([.1f, 0, 0, 0]);
        padded.Append(new float[] { 0, 0, 0, .4f });
        Assert.Equal(new float[] { .1f, 0, 0, .4f }, padded.AudioData);
    }

    [Fact]
    public void TrimmingKeepsBothChannelsAtAsymmetricClipEdges()
    {
        var clip = new AutoResampledCachedSound([0, 0, 0, .4f, .2f, 0, 0, 0]);
        float[] expected = [0, .4f, .2f, 0];
        Assert.Equal(expected, clip.CutHeadAndTail(.1f));
        clip.CutHeadAndTail(.1d);
        Assert.Equal(expected, clip.AudioData);
        var empty = new AutoResampledCachedSound();
        empty.CutHeadAndTail(.1d);
        Assert.Empty(empty.CutHeadAndTail(.1f));
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(-6)]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(24)]
    public void AudioSamplesUseTheDecibelGain(double db)
    {
        var sound = new AutoResampledCachedSound([.05f, -.05f]) { Gain = PlaybackGain.ToLinear(db) };
        Assert.Equal(.05f * PlaybackGain.ToLinear(db), sound[0]);
        Assert.Equal(-.05f * PlaybackGain.ToLinear(db), sound[1]);
        sound.Amplification = -1000;
        Assert.Equal(0f, sound[0]);
        sound.Amplification = 500;
        Assert.Equal(.3f, sound[0], 6);
    }

    [Fact]
    public void RuntimePersistsSliderGainAndRollsBackFailedSave()
    {
        using var tool = new ZTMZPacenoteTool();
        var profile = new ProfileManager(UnavailableAudioPlaybackEngineFactory.Instance);
        tool.InitializeAudioDevices(profile, []);
        var controls = new SharedRuntimeControlsService(tool, new NoDashboard());
        Assert.True(controls.SetPlaybackGainDb(PlaybackGain.MinimumDb));
        Assert.True(PlaybackGain.IsMuted(profile.CurrentPlaybackGainDb));
        Assert.True(controls.SetPlaybackGainDb(-6));
        Assert.Equal(-6, profile.CurrentPlaybackGainDb);
        using (var saved = JsonDocument.Parse(File.ReadAllText(Config.USER_CONFIG_FILE)))
        {
            Assert.Equal(-6, saved.RootElement.GetProperty("UI_PlaybackGainDb").GetDouble());
            Assert.False(saved.RootElement.TryGetProperty("UI_Mute", out _));
        }
        Assert.True(controls.SetPlaybackGainDb(0));
        Assert.Equal(0, profile.CurrentPlaybackGainDb);
        Assert.False(PlaybackGain.IsMuted(profile.CurrentPlaybackGainDb));
        Config.USER_CONFIG_FILE = root; // A directory cannot be overwritten as a settings file.
        Assert.False(controls.SetPlaybackGainDb(12));
        Assert.Equal(0, Config.Instance.UI_PlaybackGainDb);
        Assert.Equal(0, profile.CurrentPlaybackGainDb);
    }

    [Theory]
    [InlineData(-6, -60)]
    [InlineData(-60, 0)]
    public void FailedSaveRestoresBoundSliderAsWellAsRuntime(double previous, double requested)
    {
        Config.Instance.UI_PlaybackGainDb = previous;
        Config.USER_CONFIG_FILE = root;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var tool = new ZTMZPacenoteTool();
                var profile = new ProfileManager(UnavailableAudioPlaybackEngineFactory.Instance);
                tool.InitializeAudioDevices(profile, []);
                var controls = new ZTMZ.PacenoteTool.WpfGUI.Services.RuntimeControlsService(
                    new SharedRuntimeControlsService(tool, new NoDashboard()), null!);
                var home = (ZTMZ.PacenoteTool.WpfGUI.ViewModels.HomePageVM)RuntimeHelpers.GetUninitializedObject(typeof(ZTMZ.PacenoteTool.WpfGUI.ViewModels.HomePageVM));
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                home.GetType().GetField("_runtimeControls", flags)!.SetValue(home, controls);
                home.CodriverPackageInfos = new List<CoDriverPackageInfo>();
                home.OutputDevices = new List<AudioOutputDeviceInfo>();
                home.GetType().GetMethod("ApplyRuntimeControls", flags, Type.EmptyTypes)!.Invoke(home, null);
                var slider = new System.Windows.Controls.Slider
                {
                    Minimum = PlaybackGain.MinimumDb,
                    Maximum = PlaybackGain.MaximumDb,
                    DataContext = home
                };
                slider.SetBinding(System.Windows.Controls.Slider.ValueProperty,
                    new System.Windows.Data.Binding(nameof(home.PlaybackGainDb)) { Mode = System.Windows.Data.BindingMode.TwoWay });
                Assert.Equal(previous, slider.Value);
                slider.SetCurrentValue(System.Windows.Controls.Slider.ValueProperty, requested);
                slider.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Assert.Equal(previous, profile.CurrentPlaybackGainDb);
                Assert.Equal(previous, home.PlaybackGainDb);
                Assert.Equal(previous, slider.Value);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public void Dispose()
    {
        Config.USER_CONFIG_FILE = previousConfigPath;
        configField.SetValue(null, previousConfig);
        pathsField.SetValue(null, previousPaths);
        Directory.Delete(root, true);
    }

    private sealed class NoDashboard : IRuntimeDashboardController
    {
        public event EventHandler? StatusChanged { add { } remove { } }
        public RuntimeDashboardStatus Status => new("Stopped", 0, "", "", false);
        public RuntimeDashboardDiagnostics Diagnostics => new(Status, 0, 0, 0, null);
        public void Configure(bool enabled, int port, int targetFrameRate) { }
    }
}
