using Xunit;
using ZTMZ.PacenoteTool.Audio.PortAudio;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class PipeWireOutputFingerprintTest
{
    private const string Status = """
        PipeWire 'pipewire-0' [1.0.5, user@host, cookie:123]
         └─ Clients:
                91. wpctl [pid:1000]
        Audio
         ├─ Devices:
         │      47. alsa_card.usb-DAC [alsa]
         ├─ Sinks:
         │  *   39. alsa_output.usb-DAC [vol: 0.45]
         │      54. alsa_output.hdmi [vol: 0.43]
         ├─ Sink endpoints:
         ├─ Sources:
         │  *   40. alsa_input.microphone [vol: 1.00]
         └─ Streams:
                92. PacenoteTool
                     93. output_FL > DAC:playback_FL [active]
        Video
         ├─ Devices:
         │      80. Camera
        Settings
         └─ Default Configured Node Names:
        """;

    [Fact]
    public void PlaybackAndVolumeChangesDoNotReopenOutput()
    {
        var changed = Status.Replace("pid:1000", "pid:2000")
            .Replace("91. wpctl", "111. wpctl")
            .Replace("[vol: 0.45]", "[vol: 0.80 MUTED]")
            .Replace("92. PacenoteTool", "120. Another player")
            .Replace("[active]", "[paused]")
            .Replace("40. alsa_input.microphone", "41. alsa_input.other")
            .Replace("80. Camera", "81. Other camera");

        Assert.Equal(Fingerprint(Status), Fingerprint(changed));
        Assert.NotNull(Fingerprint(Status));
    }

    [Theory]
    [InlineData("39. alsa_output.usb-DAC", "66. alsa_output.usb-DAC")]
    [InlineData("54. alsa_output.hdmi", "54. alsa_output.headphones")]
    [InlineData("*   39.", "    39.")]
    [InlineData("│      54. alsa_output.hdmi [vol: 0.43]", "│")]
    [InlineData("47. alsa_card.usb-DAC [alsa]", "47. alsa_card.other [alsa]")]
    public void OutputTopologyChangesTriggerRefresh(string before, string after)
    {
        Assert.NotEqual(Fingerprint(Status), Fingerprint(Status.Replace(before, after)));
    }

    [Fact]
    public void SinkOrderingAndSpacingDoNotTriggerRefresh()
    {
        var changed = Status.Replace(
            "│  *   39. alsa_output.usb-DAC [vol: 0.45]\n │      54. alsa_output.hdmi [vol: 0.43]",
            "│ 54. alsa_output.hdmi [vol: 0.43]\n │ * 39. alsa_output.usb-DAC [vol: 0.45]");
        Assert.NotEqual(Status, changed);
        Assert.Equal(Fingerprint(Status), Fingerprint(changed));
    }

    [Fact]
    public void UnrecognizedStatusFallsBackToOtherDeviceDetection()
    {
        Assert.Null(Fingerprint("connection failed"));
        Assert.Equal("pipewire\n", Fingerprint("Audio\n ├─ Sinks:\nVideo"));
    }

    private static string? Fingerprint(string status) =>
        PortAudioAudioOutputDeviceEnumerator.CreatePipeWireOutputFingerprint(status);
}
