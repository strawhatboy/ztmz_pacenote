using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Tests.Base;

public class SequentialSampleProviderTest
{
    [Fact]
    public void CachedSoundsKeepTheirLastFrameAndStartTheNextCallInTheSameRead()
    {
        var first = new AutoResampledCachedSound([.1f, -.1f, .2f, -.2f]);
        var second = new AutoResampledCachedSound([.3f, -.3f]);
        var lane = new SequentialSampleProvider(first.WaveFormat) { ReadFully = true };
        lane.AddSequentialInput(new AutoResampledCachedSoundSampleProvider(first));
        lane.AddSequentialInput(new AutoResampledCachedSoundSampleProvider(second));
        var output = new float[8];
        Array.Fill(output, 2f);

        Assert.Equal(output.Length, lane.Read(output));
        Assert.Equal(new[] { .1f, -.1f, .2f, -.2f, .3f, -.3f, 0f, 0f }, output);
    }

    [Theory]
    [InlineData(.8f)]
    [InlineData(1.25f)]
    public void ChangingSpeedFlushesTheAudibleTailWithoutPaddingToTheReadSize(float rate)
    {
        // A 300 ms clip with audio only in the last 100 ms, read in 500 ms blocks.
        var samples = new float[13230 * 2];
        Array.Fill(samples, .5f, 8820 * 2, 4410 * 2);
        var sound = new AutoResampledCachedSound(samples);
        var input = new VariSpeedSampleProvider(new AutoResampledCachedSoundSampleProvider(sound), 500, rate);
        var output = new float[44100 * 2];
        var count = input.Read(output);
        Assert.InRange(count, (int)(samples.Length / rate) - 882, (int)(samples.Length / rate) + 882);
        Assert.Contains(output.Take(count), sample => Math.Abs(sample) > .1f);
        Assert.Equal(0, input.Read(output));
    }

    [Theory]
    [InlineData(120, 1.2f, 50)]
    [InlineData(550, 1.2f, 50)]
    [InlineData(250, 1.5f, 5)]
    public void AcceleratedCallsKeepShortEndingsWithoutAddingSilentBlocks(int durationMs, float rate, int blockMs)
    {
        const int sampleRate = 44100;
        var samples = new float[durationMs * sampleRate / 1000 * 2];
        // A distinct sound in the last 10 ms, with no trailing silence in the recording.
        for (var i = 0; i < samples.Length; i += 2)
        {
            var ending = i >= samples.Length - 2 * sampleRate / 100;
            var tone = Math.Sin(2 * Math.PI * (i / 2) * (ending ? 690 : 220) / sampleRate);
            samples[i] = samples[i + 1] = (float)tone * (ending ? .6f : .1f);
        }

        var source = new AutoResampledCachedSoundSampleProvider(new AutoResampledCachedSound(samples));
        var provider = new VariSpeedSampleProvider(source, blockMs, rate);
        var output = new float[samples.Length * 2];
        var count = provider.Read(output);
        Assert.True(output.Take(count).Count(value => Math.Abs(value) > .4f) > 100);
        Assert.Contains(output[(count - 88)..count], value => Math.Abs(value) > .1f);
        Assert.Equal(0, provider.Read(output));
    }

    [Theory]
    [InlineData(.8f)]
    [InlineData(1.2f)]
    [InlineData(1.5f)]
    public void ChangingSpeechSpeedChangesDurationAndKeepsPitch(float speed)
    {
        const int sampleRate = 44100;
        const int frequency = 220;
        var samples = new float[sampleRate * 2];
        for (var frame = 0; frame < sampleRate; frame++)
        {
            var value = (float)Math.Sin(2 * Math.PI * frequency * frame / sampleRate);
            samples[2 * frame] = samples[2 * frame + 1] = value;
        }

        var source = new AutoResampledCachedSoundSampleProvider(new AutoResampledCachedSound(samples));
        var input = new VariSpeedSampleProvider(source, 50, speed);
        var output = new float[samples.Length * 2];
        var count = input.Read(output);
        Assert.InRange(Math.Abs(count / (2d * sampleRate) - 1d / speed), 0, .01);

        // Count rising zero crossings in half a second, away from the start and flush.
        var cycles = 0;
        for (var frame = sampleRate / 10; frame < sampleRate * 6 / 10; frame++)
            if (output[2 * frame - 2] <= 0 && output[2 * frame] > 0) cycles++;
        Assert.InRange(cycles * 2, frequency - 2, frequency + 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public void IntercomKeepsChannelsSeparateAcrossPartialReadsAndBypassesWhenOff(int level)
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        float[] samples = [.5f, 0, .25f, 0, -.5f, 0, -.25f, 0];
        var provider = new InterComEffectSampleProvider(new ChunkedSampleProvider(format, samples, 3), level);
        var output = new float[samples.Length];
        for (var position = 0; position < output.Length;)
        {
            var count = provider.Read(output.AsSpan(position));
            Assert.True(count > 0);
            position += count;
        }
        if (level == 0) Assert.Equal(samples, output);
        Assert.NotEqual(0f, output[0]);
        for (int i = 1; i < output.Length; i += 2) Assert.Equal(0f, output[i]);
    }

    [Fact]
    public void Read_CombinesPartialInputsWithoutDroppingSamples()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);
        var provider = new SequentialSampleProvider(format);
        provider.AddSequentialInput(new ChunkedSampleProvider(format, new[] { 1f, 2f, 3f }, 2));
        provider.AddSequentialInput(new ChunkedSampleProvider(format, new[] { 4f, 5f }, 1));
        var buffer = new float[5];

        var samplesRead = provider.Read(buffer);

        Assert.Equal(5, samplesRead);
        Assert.Equal(new[] { 1f, 2f, 3f, 4f, 5f }, buffer);
    }

    [Fact]
    public void ReadFully_KeepsTheQueueAvailableForFutureInputs()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);
        var provider = new SequentialSampleProvider(format) { ReadFully = true };
        var buffer = new float[4];

        Assert.Equal(4, provider.Read(buffer));
        Assert.Equal(new[] { 0f, 0f, 0f, 0f }, buffer);

        provider.AddSequentialInput(new ChunkedSampleProvider(format, new[] { 1f, 2f }, 1));
        Assert.Equal(4, provider.Read(buffer));
        Assert.Equal(new[] { 1f, 2f, 0f, 0f }, buffer);
    }

    [Fact]
    public void Read_EmitsAudioFromTheSequentialMixerPipeline()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        var soundData = new float[format.SampleRate * format.Channels];
        for (var i = 0; i < soundData.Length; i += format.Channels)
        {
            var sample = MathF.Sin(2 * MathF.PI * 440 * (i / format.Channels) / format.SampleRate);
            soundData[i] = sample;
            soundData[i + 1] = sample;
        }

        var sequential = new SequentialSampleProvider(format) { ReadFully = true };
        sequential.AddSequentialInput(
            new InterComEffectSampleProvider(
                new VariSpeedSampleProvider(
                    new AutoResampledCachedSoundSampleProvider(new AutoResampledCachedSound(soundData)),
                    500,
                    playbackRate: 1f),
                level: 0));
        var mixer = new MixingSampleProvider(format) { ReadFully = true };
        mixer.AddMixerInput(sequential);

        var buffer = new float[4096];
        var maxSample = 0f;
        for (var i = 0; i < 30; i++)
        {
            mixer.Read(buffer);
            maxSample = Math.Max(maxSample, buffer.Max(MathF.Abs));
        }

        Assert.True(maxSample > 0.01f);
    }

    [Fact]
    public void Read_TempoProviderPreservesTheInitialSourceSegment()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        var soundData = new float[format.SampleRate * format.Channels * 2];
        var openingFrames = format.SampleRate / 4;
        for (var frame = 0; frame < soundData.Length / format.Channels; frame++)
        {
            var sample = frame < openingFrames ? 0.75f : -0.75f;
            soundData[frame * format.Channels] = sample;
            soundData[frame * format.Channels + 1] = sample;
        }

        var provider = new VariSpeedSampleProvider(
            new AutoResampledCachedSoundSampleProvider(new AutoResampledCachedSound(soundData)),
            500,
            playbackRate: 1f);
        var buffer = new float[4096];
        var firstAudibleSample = 0f;

        for (var i = 0; i < 100 && firstAudibleSample == 0f; i++)
        {
            var samplesRead = provider.Read(buffer);
            for (var sample = 0; sample < samplesRead; sample++)
            {
                if (MathF.Abs(buffer[sample]) > 0.1f)
                {
                    firstAudibleSample = buffer[sample];
                    break;
                }
            }
        }

        Assert.True(firstAudibleSample > 0.1f);
    }

    [Fact]
    public void Read_KeepAliveProviderNeverReturnsDigitalSilence()
    {
        var provider = new AudioKeepAliveSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2));
        var buffer = new float[4096];

        Assert.Equal(buffer.Length, provider.Read(buffer));
        Assert.Contains(buffer, sample => MathF.Abs(sample) > 0f);
    }

    private sealed class ChunkedSampleProvider : ISampleProvider
    {
        private readonly float[] samples;
        private readonly int maxSamplesPerRead;
        private int position;

        public ChunkedSampleProvider(WaveFormat waveFormat, float[] samples, int maxSamplesPerRead)
        {
            WaveFormat = waveFormat;
            this.samples = samples;
            this.maxSamplesPerRead = maxSamplesPerRead;
        }

        public WaveFormat WaveFormat { get; }

        public int Read(Span<float> buffer)
        {
            var samplesToRead = Math.Min(Math.Min(maxSamplesPerRead, buffer.Length), samples.Length - position);
            samples.AsSpan(position, samplesToRead).CopyTo(buffer);
            position += samplesToRead;
            return samplesToRead;
        }
    }
}
