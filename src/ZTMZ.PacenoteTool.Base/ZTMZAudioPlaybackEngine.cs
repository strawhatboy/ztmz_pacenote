using NAudio.Extras;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Runtime.Versioning;
using System.Threading;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Base
{
    public class ZTMZAudioPlaybackEngine : IAudioPlaybackEngine
    {
        private readonly IAudioOutputBackend outputDevice;
        private readonly MixingSampleProvider mixer;
        private readonly VolumeSampleProvider outputVolume;
        private ISampleProvider previewInput;
        private readonly SequentialSampleProvider sequential;
        private readonly SequentialSampleProvider systemSounds;
        private readonly object diagnosticsLock = new();
        private readonly int deviceId;
        private readonly int desiredLatency;
        private string lastError = string.Empty;
        private long queuedSoundCount;
        private long lastSoundQueuedUtcTicks;
        private long lastErrorUtcTicks;
        private int isDisposed;


        [SupportedOSPlatform("windows")]
        public ZTMZAudioPlaybackEngine(string deviceEndpointId = "", int deviceID = 0,
            bool isSequential = true, int desiredLatency = 50,
            int sampleRate = 44100, int channelCount = 2)
            : this(
                new WasapiAudioOutputBackend(deviceEndpointId, desiredLatency),
                deviceID,
                isSequential,
                desiredLatency,
                sampleRate,
                channelCount)
        {
        }

        public ZTMZAudioPlaybackEngine(
            IAudioOutputBackend outputDevice,
            int deviceID = 0,
            bool isSequential = true,
            int desiredLatency = 50,
            int sampleRate = 44100,
            int channelCount = 2)
        {
            ArgumentNullException.ThrowIfNull(outputDevice);

            this.deviceId = deviceID;
            this.desiredLatency = desiredLatency;
            this.outputDevice = outputDevice;

            var ieeeFloatWaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channelCount);
            mixer = new MixingSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };
            mixer.MixerInputEnded += (_, args) => Interlocked.CompareExchange(ref previewInput, null, args.SampleProvider);
            outputVolume = new VolumeSampleProvider(mixer);
            sequential = new SequentialSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };
            systemSounds = new SequentialSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };

            // Keep one device alive and mix independent logical lanes into it. This avoids
            // separate WaveOut streams competing for the same device during a new callout.
            mixer.AddMixerInput(sequential);
            mixer.AddMixerInput(systemSounds);
            mixer.AddMixerInput(new AudioKeepAliveSampleProvider(ieeeFloatWaveFormat));

            SetMuted(PlaybackGain.IsMuted(Config.Instance.UI_PlaybackGainDb));
            try
            {
                outputDevice.Start(outputVolume);
            }
            catch
            {
                // The caller never receives this engine when device initialization fails.
                outputDevice.Dispose();
                throw;
            }
        }

        public bool IsMuted { get; private set; }

        public void SetMuted(bool muted)
        {
            IsMuted = muted;
            outputVolume.Volume = muted ? 0f : 1f;
        }

        public AudioPlaybackStatus Status
        {
            get
            {
                lock (diagnosticsLock)
                {
                    var backendErrorUtc = outputDevice.LastErrorUtc;
                    var engineErrorUtc = ToUtcDateTimeOffset(
                        Interlocked.Read(ref lastErrorUtcTicks));
                    var useBackendError = backendErrorUtc.HasValue &&
                                          (!engineErrorUtc.HasValue ||
                                           backendErrorUtc > engineErrorUtc);
                    return new AudioPlaybackStatus(
                        Volatile.Read(ref isDisposed) == 0 && outputDevice.IsActive,
                        deviceId,
                        desiredLatency,
                        Interlocked.Read(ref queuedSoundCount),
                        ToUtcDateTimeOffset(Interlocked.Read(ref lastSoundQueuedUtcTicks)),
                        useBackendError ? backendErrorUtc : engineErrorUtc,
                        useBackendError ? outputDevice.LastError : lastError);
                }
            }
        }

        public void PlaySound(string fileName, bool isSequential = true, bool isSystem = false)
        {
            // var input = new AudioFileReader(fileName);
            // AddMixerInput(new AutoDisposeFileReader(input), isSequential);
            this.PlaySound(new AutoResampledCachedSound(fileName), isSequential, isSystem);
        }

        private ISampleProvider ConvertToRightChannelCount(ISampleProvider input)
        {
            if (input.WaveFormat.Channels == mixer.WaveFormat.Channels)
            {
                return input;
            }

            if (input.WaveFormat.Channels == 1 && mixer.WaveFormat.Channels == 2)
            {
                return new MonoToStereoSampleProvider(input);
            }

            throw new NotImplementedException("Not yet implemented this channel count conversion");
        }

        public void PlaySound(AutoResampledCachedSound sound, bool isSequential = true, bool isSystem = false) =>
            Enqueue(sound, isSequential, isSystem, preview: false);

        public void PlayPreview(AutoResampledCachedSound sound) =>
            Enqueue(sound, isSequential: false, isSystem: false, preview: true);

        public void StopPreview()
        {
            var previous = Interlocked.Exchange(ref previewInput, null);
            if (previous != null) mixer.RemoveMixerInput(previous);
        }

        public void StopSystemSounds() => systemSounds.Clear();

        private void Enqueue(AutoResampledCachedSound sound, bool isSequential, bool isSystem, bool preview)
        {
            try
            {
                ISampleProvider input = new AutoResampledCachedSoundSampleProvider(sound);
                var rate = PlaybackRate;
                if (float.IsFinite(rate) && rate > 0 && rate != 1f)
                    input = new VariSpeedSampleProvider(input, 50, rate);
                var effect = Config.Instance.IntercomEffect;
                if (effect > 0) input = new InterComEffectSampleProvider(input, effect);
                if (preview)
                {
                    // Replace only the audition. Stage calls and system audio keep playing.
                    StopPreview();
                    previewInput = ConvertToRightChannelCount(input);
                    mixer.AddMixerInput(previewInput);
                }
                else AddMixerInput(input, isSequential, isSystem);
                Interlocked.Increment(ref queuedSoundCount);
                Interlocked.Exchange(ref lastSoundQueuedUtcTicks, DateTime.UtcNow.Ticks);
            }
            catch (Exception exception)
            {
                RecordError(exception);
                throw;
            }
        }

        private void AddMixerInput(ISampleProvider input, bool isSequential = true, bool isSystem = false)
        {
            if (isSequential)
            {
                if (isSystem)
                {
                    systemSounds.AddSequentialInput(ConvertToRightChannelCount(input));
                }
                else
                {
                    sequential.AddSequentialInput(ConvertToRightChannelCount(input));
                }
            }
            else
            {
                mixer.AddMixerInput(ConvertToRightChannelCount(input));
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref isDisposed, 1) != 0)
            {
                return;
            }

            try
            {
                outputDevice.Dispose();
            }
            catch (Exception exception)
            {
                RecordError(exception);
                throw;
            }
        }

        private void RecordError(Exception exception)
        {
            lock (diagnosticsLock)
            {
                lastError = $"{exception.GetType().Name}: {exception.Message}";
                Interlocked.Exchange(ref lastErrorUtcTicks, DateTime.UtcNow.Ticks);
            }
        }

        private static DateTimeOffset? ToUtcDateTimeOffset(long ticks)
        {
            return ticks == 0
                ? null
                : new DateTimeOffset(new DateTime(ticks, DateTimeKind.Utc));
        }

        public float PlaybackRate { set; get; } = Config.Instance.UI_PlaybackSpeed;
    }
}
