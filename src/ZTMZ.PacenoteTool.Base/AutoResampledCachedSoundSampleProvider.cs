using NAudio.Wave;
using System;

namespace ZTMZ.PacenoteTool.Base
{
    public class AutoResampledCachedSoundSampleProvider : ISampleProvider
    {
        private readonly AutoResampledCachedSound cachedSound;
        private int samplesRead = 0;

        public AutoResampledCachedSoundSampleProvider(AutoResampledCachedSound cachedSound)
        {
            this.cachedSound = cachedSound;
        }

        public int Read(Span<float> buffer)
        {
            var availableSamples = Math.Max(0, cachedSound.AudioData.Length - samplesRead);
            var samplesToCopy = Math.Min(availableSamples, buffer.Length);

            for (int i = 0; i < samplesToCopy; i++)
            {
                buffer[i] = cachedSound[samplesRead + i];
            }

            samplesRead += samplesToCopy;
            // The tempo processor flushes its tail at EOF. Counting zero padding as
            // source audio delays every following queued call by up to one read.
            return samplesToCopy;
        }


        public WaveFormat WaveFormat => cachedSound.WaveFormat;



    }
}
