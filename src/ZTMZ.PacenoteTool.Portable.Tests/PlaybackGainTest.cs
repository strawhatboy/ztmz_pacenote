using System.Reflection;
using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class PlaybackGainTest
{
    [Theory]
    [InlineData(-60, 0)]
    [InlineData(-59, .00112201845)]
    [InlineData(-6.020599913, .5)]
    [InlineData(0, 1)]
    [InlineData(6.020599913, 2)]
    [InlineData(24, 15.848931925)]
    public void DecibelsMapToSignalAmplitude(double db, double linear) =>
        Assert.InRange(Math.Abs(PlaybackGain.ToLinear(db) - linear), 0, 0.000002);

    [Theory]
    [InlineData(-100, -60)]
    [InlineData(100, 24)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(double.NegativeInfinity, 0)]
    public void InvalidOrOutOfRangeGainIsNormalized(double input, double expected) =>
        Assert.Equal(expected, PlaybackGain.NormalizeDb(input));

    [Theory]
    [InlineData(-999.9)]
    [InlineData(-999)]
    [InlineData(-500)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    public void MigrationPreservesOldPlaybackAmplitudeAndPersistsUnroundedGain(double legacy)
    {
        var config = ReadConfig(JsonSerializer.Serialize(new { UI_PlaybackVolume = legacy }));
        Assert.Equal(PlaybackGain.LegacyToLinear(legacy), PlaybackGain.ToLinear(config.UI_PlaybackGainDb));
        Assert.False(PlaybackGain.IsMuted(config.UI_PlaybackGainDb));

        var json = (string)typeof(Config).GetMethod("SerializeUserConfigSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(config, null)!;
        Assert.Contains("UI_PlaybackGainDb", json);
        var reloaded = ReadConfig(json);
        Assert.Equal(config.UI_PlaybackGainDb, reloaded.UI_PlaybackGainDb);
        Assert.DoesNotContain("UI_Mute", json);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OldZeroVolumeStaysSilentRegardlessOfOldMuteSetting(bool muted)
    {
        var config = ReadConfig(JsonSerializer.Serialize(new { UI_PlaybackVolume = -1000, UI_Mute = muted }));
        Assert.Equal(PlaybackGain.MinimumDb, config.UI_PlaybackGainDb);
        Assert.Equal(0f, PlaybackGain.ToLinear(config.UI_PlaybackGainDb));
    }

    [Fact]
    public void DecibelSettingTakesPrecedenceOverLegacyValueInEitherJsonOrder()
    {
        foreach (var json in new[]
        {
            "{\"UI_PlaybackVolume\":-1000,\"UI_PlaybackGainDb\":-6,\"UI_Mute\":false}",
            "{\"UI_PlaybackGainDb\":-6,\"UI_Mute\":false,\"UI_PlaybackVolume\":-1000}"
        })
        {
            var config = ReadConfig(json);
            Assert.Equal(-6, config.UI_PlaybackGainDb);
            Assert.False(PlaybackGain.IsMuted(config.UI_PlaybackGainDb));
        }
    }

    [Theory]
    [InlineData("{\"UI_Mute\":true}", 0)]
    [InlineData("{\"UI_PlaybackGainDb\":-6,\"UI_Mute\":true}", -6)]
    [InlineData("{\"UI_PlaybackGainDb\":-60,\"UI_Mute\":false}", -60)]
    public void OnlySliderPositionControlsSilence(string settings, double expectedDb)
    {
        var config = ReadConfig(settings);
        Assert.Equal(expectedDb, config.UI_PlaybackGainDb);
        Assert.Equal(expectedDb == PlaybackGain.MinimumDb, PlaybackGain.IsMuted(config.UI_PlaybackGainDb));
        config.UI_PlaybackGainDb = 0;
        Assert.Equal(1f, PlaybackGain.ToLinear(config.UI_PlaybackGainDb));
    }

    [Theory]
    [InlineData(-1, 175)]
    [InlineData(0, 175)]
    [InlineData(20, 20)]
    [InlineData(1000, 1000)]
    [InlineData(int.MaxValue, 175)]
    public void ReadingLatencyPreservesOtherAudioSettings(int latency, int expected)
    {
        var config = ReadConfig($$"""{"PlaybackDeviceDesiredLatency":{{latency}},"UI_PlaybackGainDb":-6}""");
        Assert.Equal(expected, config.PlaybackDeviceDesiredLatency);
        Assert.Equal(-6, config.UI_PlaybackGainDb);
    }

    private static Config ReadConfig(string json)
    {
        var config = (Config)Activator.CreateInstance(typeof(Config), nonPublic: true)!;
        config.MergeFromUserConfig(JsonSerializer.Deserialize<Dictionary<string, dynamic>>(json)!);
        return config;
    }
}
