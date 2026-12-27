using System;
using NAudio.Dsp;
using NAudio.Wave;

public class InterComEffectSampleProvider : ISampleProvider
{
    private readonly ISampleProvider sourceProvider;
    private readonly BiQuadFilter[] lowPassFilters;
    private readonly BiQuadFilter[] highPassFilters;
    private int channel;

    private static readonly float Q = 0.707f;

    private static readonly float LOW_FREQUENCY_MIN = 20f;
    private static readonly float LOW_FREQUENCY_MAX = 400f;
    private static readonly float HIGH_FREQUENCY_MIN = 3000f;
    private static readonly float HIGH_FREQUENCY_MAX = 20000f;

    private readonly float distortionGain;
    private readonly float distortionAmount;
    
    public InterComEffectSampleProvider(ISampleProvider sourceProvider, int level)
    {
        this.sourceProvider = sourceProvider;
        WaveFormat = sourceProvider.WaveFormat;
        level = Math.Clamp(level, 0, 100);
        distortionGain = level * level / 1000f + 1f;
        distortionAmount = MathF.Pow(level / 100f, 3);
        lowPassFilters = new BiQuadFilter[WaveFormat.Channels];
        highPassFilters = new BiQuadFilter[WaveFormat.Channels];
        if (level == 0) return;

        var lowPassFrequency = LOW_FREQUENCY_MAX - (LOW_FREQUENCY_MAX - LOW_FREQUENCY_MIN) * (100-level) / 100f;
        var highPassFrequency = HIGH_FREQUENCY_MIN + (HIGH_FREQUENCY_MAX - HIGH_FREQUENCY_MIN) * (100-level) / 100f;
        // Each filter remembers previous samples. Interleaved channels must not share that state.
        for (int i = 0; i < WaveFormat.Channels; i++)
        {
            highPassFilters[i] = BiQuadFilter.HighPassFilter(WaveFormat.SampleRate, lowPassFrequency, Q);
            lowPassFilters[i] = BiQuadFilter.LowPassFilter(WaveFormat.SampleRate, highPassFrequency, Q);
        }
    }
    
    public WaveFormat WaveFormat { get; }
    
    public int Read(Span<float> buffer)
    {
        // Read from the source
        int samplesRead = sourceProvider.Read(buffer);
        if (samplesRead == 0 || distortionAmount == 0) return samplesRead;

        float meanSample = 0;
        float maxSample = 0;
        
        // Apply the BiQuadFilter to each sample
        for (int i = 0; i < samplesRead; i++)
        {
            maxSample = Math.Max(maxSample, Math.Abs(buffer[i]));
            meanSample += Math.Abs(buffer[i]);
            buffer[i] = highPassFilters[channel].Transform(lowPassFilters[channel].Transform(buffer[i]));
            if (++channel == WaveFormat.Channels) channel = 0;
        }
        meanSample /= samplesRead;

        var threshold = maxSample - (maxSample - meanSample) * distortionAmount;
        for (int i = 0; i < samplesRead; i++)
            buffer[i] = Math.Clamp(buffer[i] * distortionGain, -threshold, threshold);
        
        return samplesRead;
    }
}
