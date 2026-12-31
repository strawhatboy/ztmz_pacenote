using System;
using NAudio.Wave;
using SoundTouch;

namespace ZTMZ.PacenoteTool.Base
{

    public class VariSpeedSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider sourceProvider;
        private readonly float[] sourceReadBuffer;
        private readonly int channelCount;
        private float playbackRate = 1.0f;
        private readonly SoundTouchProcessor currentSoundTouchProcessor;
        private bool repositionRequested;
        private bool sourceEnded;

        public VariSpeedSampleProvider(ISampleProvider sourceProvider, int readDurationMilliseconds,
            float playbackRate = 1.0f)
        {
            currentSoundTouchProcessor = new SoundTouchProcessor();

            this.sourceProvider = sourceProvider;
            currentSoundTouchProcessor.SampleRate = WaveFormat.SampleRate;
            channelCount = WaveFormat.Channels;
            currentSoundTouchProcessor.Channels = channelCount;
            var frames = Math.Max(1, WaveFormat.SampleRate * (long)readDurationMilliseconds / 1000);
            sourceReadBuffer = new float[frames * channelCount];
            this.PlaybackRate = playbackRate;
        }

        public int Read(Span<float> buffer)
        {
            if (playbackRate == 0) // play silence
            {
                buffer.Clear();
                return buffer.Length;
            }

            if (repositionRequested)
            {
                currentSoundTouchProcessor.Clear();
                currentSoundTouchProcessor.SetSetting(SettingId.SequenceDurationMs, 0);
                repositionRequested = false;
                sourceEnded = false;
            }

            int samplesRead = 0;
            while (samplesRead < buffer.Length)
            {
                var desiredSampleFrames = (buffer.Length - samplesRead) / channelCount;
                if (desiredSampleFrames == 0)
                {
                    break;
                }

                var received = currentSoundTouchProcessor.ReceiveSamples(buffer[samplesRead..], desiredSampleFrames) *
                               channelCount;
                if (received > 0)
                {
                    samplesRead += received;
                    continue;
                }

                if (sourceEnded)
                {
                    break;
                }

                var readFromSource = sourceProvider.Read(sourceReadBuffer);
                if (readFromSource > 0)
                {
                    currentSoundTouchProcessor.PutSamples(sourceReadBuffer, readFromSource / channelCount);
                }
                else
                {
                    sourceEnded = true;
                    FlushEnding();
                }
            }

            return samplesRead;
        }

        private void FlushEnding()
        {
            // SoundTouch trims Flush() to the nominal duration. Its last overlap
            // can extend past that point when a recording ends on a syllable.
            var processor = currentSoundTouchProcessor;
            if (playbackRate <= 1f)
            {
                processor.Flush();
                return;
            }

            // Use shorter sequences only for the final buffered audio. Two
            // overlaps and one middle section keep short endings in the mix.
            int overlapMs = processor.GetSetting(SettingId.OverlapDurationMs);
            processor.SetSetting(SettingId.SequenceDurationMs, 3 * overlapMs);
            int guardFrames = processor.GetSetting(SettingId.NominalInputSequence);
            int blockFrames = Math.Min(guardFrames, sourceReadBuffer.Length / channelCount);
            sourceReadBuffer.AsSpan(0, blockFrames * channelCount).Clear();
            for (int left = guardFrames; left > 0; left -= blockFrames)
                processor.PutSamples(sourceReadBuffer, Math.Min(left, blockFrames));
            processor.Flush();

            // Remove only the extra silent frames, preserving intentional pauses
            // in the source and keeping stereo frames together.
            int frames = processor.AvailableSamples;
            int extra = (int)Math.Ceiling(guardFrames * processor.GetInputOutputSampleRatio());
            int last = processor.PtrBegin()[..(frames * channelCount)].LastIndexOfAnyExcept(0f);
            int end = last < 0 ? 0 : last / channelCount + 1;
            processor.AdjustAmountOfSamples(Math.Max(frames - extra, end));
        }

        public WaveFormat WaveFormat => sourceProvider.WaveFormat;

        public float PlaybackRate
        {
            get { return playbackRate; }
            set
            {
                if (playbackRate == value) return;
                // Tempo changes the duration while preserving the co-driver's pitch.
                if (value != 0) currentSoundTouchProcessor.Tempo = value;
                playbackRate = value;
            }
        }

        public void Reposition()
        {
            repositionRequested = true;
        }

    }
}
