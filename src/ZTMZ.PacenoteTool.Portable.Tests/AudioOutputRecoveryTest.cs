using NAudio.Wave;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

[CollectionDefinition("Audio output recovery", DisableParallelization = true)]
public sealed class AudioOutputRecoveryCollection { }

[Collection("Audio output recovery")]
public sealed class AudioOutputRecoveryTest : IDisposable
{
    private static readonly AudioOutputDeviceInfo Speakers = new("speakers", "Speakers", true);
    private static readonly AudioOutputDeviceInfo Monitor = new("hdmi", "Display audio", false)
    {
        DeviceFormat = Format(48000, 2)
    };
    private readonly int previousIndex = Config.Instance.UI_SelectedPlaybackDevice;
    private readonly string previousId = Config.Instance.UI_SelectedPlaybackDeviceId;
    private readonly Devices devices = new();
    private readonly ZTMZPacenoteTool tool;

    public AudioOutputRecoveryTest()
    {
        tool = new ZTMZPacenoteTool(devices, devices);
        tool.InitializeAudioDevices(new ProfileManager(devices), devices.Outputs);
        tool.SetOutputDevice(1);
    }

    [Fact]
    public void StartupAppliesSavedTimingAndManualSpeedWithoutTheDynamicLimit()
    {
        var config = Config.Instance;
        var previous = (config.UI_PlaybackSpeed, config.UI_PlaybackAdjustSeconds,
            config.UseDynamicPlaybackSpeed, config.DynamicPlaybackMaxSpeed);
        try
        {
            config.UI_PlaybackSpeed = 1.5f;
            config.UI_PlaybackAdjustSeconds = 1;
            config.UseDynamicPlaybackSpeed = false;
            config.DynamicPlaybackMaxSpeed = 1.2f;
            tool.SetFromConfiguration();
            var profile = tool.ProfileManager;
            Assert.Equal(1.5f, profile.CurrentPlaySpeed);
            profile.AudioFiles = [new AudioFile { Distance = 100, Sound = new AutoResampledCachedSound([.1f, -.1f]) }];

            // A second of delay at 36 km/h moves the 100 m call to 110 m.
            tool.PlayDistancePacenote(105f, 36f);
            Assert.NotNull(profile.CurrentAudioFile);
            tool.PlayDistancePacenote(110f, 36f);
            Assert.Null(profile.CurrentAudioFile);
            Assert.Equal(1.5f, profile.CurrentPlaySpeed);

            config.UseDynamicPlaybackSpeed = true;
            tool.SetPlayBackSpeed(1.5f);
            Assert.Equal(1.2f, profile.CurrentPlaySpeed);
        }
        finally
        {
            (config.UI_PlaybackSpeed, config.UI_PlaybackAdjustSeconds,
                config.UseDynamicPlaybackSpeed, config.DynamicPlaybackMaxSpeed) = previous;
        }
    }

    [Theory]
    [InlineData(true, 1.2f)]
    [InlineData(false, 1f)]
    public void CloseMarkersKeepTheEndOfTheFirstCallWhenTheNextCallIsAlreadyDue(bool dynamicSpeed, float rate)
    {
        var config = Config.Instance;
        var saved = (config.UseDynamicPlaybackSpeed, config.DynamicPlaybackMaxSpeed,
            config.UseSequentialMixerToHandleAudioConflict, config.UseDynamicVolume,
            config.IntercomEffect, config.PacenoteDropoutPercentage);
        try
        {
            config.UseDynamicPlaybackSpeed = dynamicSpeed;
            config.DynamicPlaybackMaxSpeed = 1.2f;
            config.UseSequentialMixerToHandleAudioConflict = true;
            config.UseDynamicVolume = false;
            config.IntercomEffect = 0;
            config.PacenoteDropoutPercentage = 0;
            tool.SetPlaybackGainDb(0);
            tool.SetPlayBackSpeed(1f);
            tool.SetPlaybackAdjustSeconds(0);

            // One second of stereo audio. The final 200 ms represent the corner number.
            const int samplesPerSecond = 44100 * 2;
            var first = Enumerable.Repeat(.1f, samplesPerSecond).ToArray();
            Array.Fill(first, .6f, first.Length * 4 / 5, first.Length / 5);
            var second = Enumerable.Repeat(-.5f, samplesPerSecond / 5).ToArray();
            tool.ProfileManager.AudioFiles =
            [
                new AudioFile { Distance = 100, Sound = new AutoResampledCachedSound(first) },
                new AudioFile { Distance = 110, Sound = new AutoResampledCachedSound(second) }
            ];

            // At 72 km/h the second marker arrives after 500 ms, even before a 1.2x call ends.
            var output = new float[samplesPerSecond * 3 / 2];
            const int block = samplesPerSecond / 100;
            tool.PlayDistancePacenote(100f, 72f);
            Assert.Equal(rate, tool.ProfileManager.CurrentPlaySpeed);
            for (var i = 0; i < output.Length; i += block)
            {
                if (i == samplesPerSecond / 2) tool.PlayDistancePacenote(110f, 72f);
                Assert.Equal(block, devices.Current.Source.Read(output.AsSpan(i, block)));
            }

            var nextStart = Array.FindIndex(output, value => value < -.4f);
            Assert.InRange(nextStart / (double)samplesPerSecond, 1d / rate - .01, 1d / rate + .01);
            Assert.True(output.Take(nextStart).Count(value => value > .4f) > samplesPerSecond / 10);
            Assert.Equal(second.Length, output.Count(value => value < -.4f));
        }
        finally
        {
            (config.UseDynamicPlaybackSpeed, config.DynamicPlaybackMaxSpeed,
                config.UseSequentialMixerToHandleAudioConflict, config.UseDynamicVolume,
                config.IntercomEffect, config.PacenoteDropoutPercentage) = saved;
        }
    }

    [Fact]
    public void DirectClipPreviewsRespectTheSliderAcrossMuteAndDeviceSwitches()
    {
        var profile = tool.ProfileManager;
        var previous = Config.Instance.IntercomEffect;
        try
        {
            Config.Instance.IntercomEffect = 0;
            var clip = new AutoResampledCachedSound(Enumerable.Repeat(.1f, 2048).ToArray());
            tool.SetPlaybackGainDb(-12);
            profile.CurrentPlaySpeed = 1f;
            profile.PlaySound(clip, isSequential: false);
            Assert.Equal(1, profile.Player.Status.QueuedSoundCount);
            Expect(.1f * PlaybackGain.ToLinear(-12));

            tool.SetPlaybackGainDb(PlaybackGain.MinimumDb);
            tool.SetOutputDevice(0);
            profile.PlaySound(clip, isSequential: false);
            Assert.Equal(0, profile.Player.Status.QueuedSoundCount);

            tool.SetPlaybackGainDb(-6);
            tool.SetOutputDevice(1);
            Assert.True(profile.PlayPreview(clip, 1f));
            Assert.Equal(1, profile.Player.Status.QueuedSoundCount);
            Expect(.1f * PlaybackGain.ToLinear(-6));
            tool.SetPlaybackGainDb(0);
            Expect(.1f);
        }
        finally
        {
            Config.Instance.IntercomEffect = previous;
        }
    }

    [Fact]
    public void UnmutingAtLowerVolumeAlsoAttenuatesPlayingAndQueuedCalls()
    {
        var profile = tool.ProfileManager;
        var previous = Config.Instance.IntercomEffect;
        try
        {
            Config.Instance.IntercomEffect = 0;
            profile.CurrentPlaySpeed = 1f;
            tool.SetPlaybackGainDb(12);
            profile.PlaySound(new(Enumerable.Repeat(.1f, 1536).ToArray()), isSequential: true);
            profile.PlaySound(new(Enumerable.Repeat(.2f, 512).ToArray()), isSequential: true);
            Expect(.1f * PlaybackGain.ToLinear(12));
            tool.SetPlaybackGainDb(PlaybackGain.MinimumDb);
            Expect(0);
            tool.SetPlaybackGainDb(-20);
            Expect(.01f); // End of the current call.
            Expect(.02f); // Next call was also queued at +12 dB.
            tool.SetPlaybackGainDb(PlaybackGain.MaximumDb);
            Expect(0); // Keep-alive is never amplified with the narration.
        }
        finally
        {
            Config.Instance.IntercomEffect = previous;
        }
    }

    private void Expect(float value)
    {
        var samples = new float[512];
        Assert.Equal(samples.Length, devices.Current.Source.Read(samples.AsSpan()));
        // The device keep-alive signal has a peak of 0.0005.
        Assert.All(samples, sample => Assert.InRange(sample, value - .0006f, value + .0006f));
    }

    [Fact]
    public void StoppingSystemSoundsCutsTheCurrentAndQueuedCallsAndPreservesOtherAudio()
    {
        var config = Config.Instance;
        var previous = config.IntercomEffect;
        var player = tool.ProfileManager.Player;
        static AutoResampledCachedSound Clip(float value, int samples) => new(Enumerable.Repeat(value, samples).ToArray());
        try
        {
            config.IntercomEffect = 0;
            player.SetMuted(false);
            player.PlaybackRate = 1f;
            player.PlaySound(Clip(.1f, 2048));
            player.PlayPreview(Clip(.2f, 2048));
            player.PlaySound(Clip(.3f, 1024), isSystem: true);
            player.PlaySound(Clip(.4f, 512), isSystem: true);
            Expect(.6f);

            player.StopSystemSounds();
            player.PlaySound(Clip(.05f, 512), isSequential: false);
            Expect(.35f); // Countdown without the tail of the first call.
            Expect(.3f);  // No queued second call.

            player.PlaySound(Clip(.4f, 512), isSystem: true);
            Expect(.7f);  // The next attempt can play its own introduction.
        }
        finally
        {
            config.IntercomEffect = previous;
        }
    }

    [Fact]
    public void ReplacingOrStoppingAPreviewLeavesStageAndSystemAudioPlaying()
    {
        var config = Config.Instance;
        var previous = (config.IntercomEffect, config.UseDynamicVolume);
        var profile = tool.ProfileManager;
        static AutoResampledCachedSound Clip(float value) => new(Enumerable.Repeat(value, 8192).ToArray());
        try
        {
            config.IntercomEffect = 0;
            config.UseDynamicVolume = false;
            tool.SetPlaybackGainDb(0);
            profile.CurrentPlaySpeed = 1f;
            profile.PlaySound(Clip(.12f), isSequential: true);
            profile.PlaySound(Clip(.03f), isSequential: false, isSystem: true);
            Assert.True(profile.PlayPreview(Clip(.2f), 1f));
            Expect(.35f);
            Assert.True(profile.PlayPreview(Clip(-.1f), 1f));
            Expect(.05f);
            profile.CurrentCoDriverSoundPackagePath = "another-voice";
            Expect(.15f);
            Assert.True(profile.PlayPreview(Clip(.2f), 1f));
            tool.SetPlaybackGainDb(PlaybackGain.MinimumDb);
            Expect(0);
            tool.SetPlaybackGainDb(0);
            Expect(.15f);
        }
        finally
        {
            (config.IntercomEffect, config.UseDynamicVolume) = previous;
        }
    }

    [Fact]
    public void LeftEdgeSilencesMixerIncludingKeepAliveAcrossDeviceChanges()
    {
        var samples = new float[512];
        void CheckOutput(bool silent)
        {
            Array.Fill(samples, float.NaN);
            Assert.Equal(samples.Length, devices.Current.Source.Read(samples.AsSpan()));
            Assert.All(samples, sample => Assert.True(float.IsFinite(sample)));
            Assert.Equal(silent, samples.All(sample => sample == 0f));
        }

        tool.SetPlaybackGainDb(0);
        CheckOutput(false);
        tool.SetPlaybackGainDb(PlaybackGain.MinimumDb);
        CheckOutput(true);
        tool.SetOutputDevice(0);
        CheckOutput(true);
        tool.SetPlaybackGainDb(PlaybackGain.MinimumDb + 1);
        CheckOutput(false);
        tool.SetPlaybackGainDb(PlaybackGain.MinimumDb);
        CheckOutput(true);
        tool.SetPlaybackGainDb(0);
        CheckOutput(false);
    }

    private static string Format(int rate, int channels)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        new WaveFormatExtensible(rate, 32, channels).Serialize(writer);
        return Convert.ToBase64String(bytes.ToArray());
    }

    [Theory]
    [InlineData(44100, 2)]
    [InlineData(48000, 1)]
    [InlineData(48000, 6)]
    [InlineData(48000, 8)]
    [InlineData(96000, 8)]
    [InlineData(192000, 2)]
    public void SameEndpointRenegotiatingItsFormatReopensOnlyThatStream(int rate, int channels)
    {
        var before = AudioOutputDeviceFingerprint.Create(devices.Outputs);
        var original = devices.Current;
        devices.Outputs = [Speakers, Monitor with { DeviceFormat = Format(rate, channels) }];
        Assert.NotEqual(before, AudioOutputDeviceFingerprint.Create(devices.Outputs));
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.True(original.Disposed);
        Assert.Equal("hdmi", devices.Current.DeviceId);
        var reopened = devices.Current;
        devices.Outputs = [Speakers with { DeviceFormat = Format(48000, 6) }, devices.Outputs[1]];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Same(reopened, devices.Current);
    }

    [Fact]
    public void TemporaryFallbackAndLossOfAllOutputsDoNotForgetHdmi()
    {
        devices.Outputs = [Speakers];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Equal("speakers", devices.Current.DeviceId);
        Assert.Equal("hdmi", Config.Instance.UI_SelectedPlaybackDeviceId);
        devices.Outputs = [Monitor, Speakers];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Equal("hdmi", devices.Current.DeviceId);
        devices.Outputs = [];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Null(tool.ProfileManager.Player);
        Assert.Equal("hdmi", Config.Instance.UI_SelectedPlaybackDeviceId);
        devices.Outputs = [Speakers, Monitor];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Equal("hdmi", devices.Current.DeviceId);
    }

    [Fact]
    public void DisplayReturningBeforeItsDriverIsReadyKeepsFallbackUntilSuccessfulOpen()
    {
        devices.Outputs = [Speakers];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        var fallback = devices.Current;
        devices.Outputs = [Speakers, Monitor];
        devices.FailOpen = true;
        Assert.False(tool.RefreshAudioOutputDevices(false));
        Assert.False(fallback.Disposed);
        Assert.Equal(2, tool.OutputDevices.Count);
        Assert.Equal("hdmi", Config.Instance.UI_SelectedPlaybackDeviceId);
        devices.FailOpen = false;
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.True(fallback.Disposed);
        Assert.Equal("hdmi", devices.Current.DeviceId);
    }

    [Fact]
    public void UserChoosingAnotherOutputWhileDisplaySleepsOverridesReconnection()
    {
        devices.Outputs = [Speakers, new("usb", "USB headset", false)];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        tool.SetOutputDevice(1);
        devices.Outputs = [Speakers, Monitor, devices.Outputs[1]];
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.Equal("usb", devices.Current.DeviceId);
        Assert.Equal(2, Config.Instance.UI_SelectedPlaybackDevice);
    }

    [Fact]
    public void InitialOpenFailureCanRecoverWithoutADeviceListChange()
    {
        tool.ProfileManager.StopCurrentAudioOutput();
        devices.FailOpen = true;
        tool.SetOutputDevice(1);
        Assert.True(tool.NeedsAudioRecovery());
        devices.FailOpen = false;
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.False(tool.NeedsAudioRecovery());
        Assert.Equal("hdmi", devices.Current.DeviceId);
    }

    [Fact]
    public void FailedSwitchKeepsWorkingOutputAndPreference()
    {
        var previous = devices.Current;
        devices.FailOpen = true;
        Assert.False(tool.TrySelectOutputDevice("speakers"));
        Assert.False(previous.Disposed);
        Assert.Equal("hdmi", Config.Instance.UI_SelectedPlaybackDeviceId);
        Assert.Equal(1, Config.Instance.UI_SelectedPlaybackDevice);
    }

    [Fact]
    public void StoppedStreamRetriesEvenWhenWindowsReportsNoDeviceChanges()
    {
        var stopped = devices.Current;
        stopped.IsActive = false;
        Assert.True(tool.NeedsAudioRecovery());
        devices.FailOpen = true;
        Assert.False(tool.RefreshAudioOutputDevices(false));
        Assert.True(tool.NeedsAudioRecovery());
        devices.FailOpen = false;
        Assert.True(tool.RefreshAudioOutputDevices(false));
        Assert.True(stopped.Disposed);
        Assert.False(tool.NeedsAudioRecovery());
        Assert.Equal("hdmi", devices.Current.DeviceId);
    }

    public void Dispose()
    {
        tool.Dispose();
        Config.Instance.UI_SelectedPlaybackDeviceId = previousId;
        Config.Instance.UI_SelectedPlaybackDevice = previousIndex;
    }

    private sealed class Devices : IAudioOutputDeviceEnumerator, IAudioPlaybackEngineFactory
    {
        public AudioOutputDeviceInfo[] Outputs = [Speakers, Monitor];
        public bool FailOpen;
        public Backend Current = null!;
        public IReadOnlyList<AudioOutputDeviceInfo> EnumerateActiveRenderDevices() => Outputs;

        public IAudioPlaybackEngine Create(AudioPlaybackEngineOptions options)
        {
            if (FailOpen) throw new IOException("Receiver is waking up");
            Current = new Backend(options.DeviceEndpointId);
            return new ZTMZAudioPlaybackEngine(Current, options.DeviceIndex);
        }
    }

    private sealed class Backend(string id) : IAudioOutputBackend
    {
        public string DeviceId => id;
        public string DeviceName => id;
        public int LatencyMilliseconds => 175;
        public bool IsActive { get; set; } = true;
        public bool Disposed { get; private set; }
        public DateTimeOffset? LastErrorUtc => null;
        public string LastError => string.Empty;
        public ISampleProvider Source { get; private set; } = null!;
        public void Start(ISampleProvider source) => Source = source;
        public void Dispose() => Disposed = true;
    }
}
