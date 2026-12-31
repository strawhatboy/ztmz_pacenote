using NAudio.Extras;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base
{
    public class ZTMZAudioPlaybackEngine : IAudioPlaybackEngine
    {
        private readonly IAudioOutputBackend outputDevice;
        private readonly MixingSampleProvider mixer;
        private readonly VolumeSampleProvider voiceVolume;
        private readonly VolumeSampleProvider outputVolume;
        private ISampleProvider previewInput;
        private readonly SequentialSampleProvider sequential;
        private readonly SequentialSampleProvider systemSounds;
        private readonly HashSet<StageInput> pending = new();
        private volatile object stage = new();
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
            // Apply the slider after all voice processing so even buffered tempo tails
            // and queued calls follow changes. Keep the device signal at its own level.
            voiceVolume = new VolumeSampleProvider(mixer);
            var output = new MixingSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };
            output.AddMixerInput(voiceVolume);
            output.AddMixerInput(new AudioKeepAliveSampleProvider(ieeeFloatWaveFormat));
            outputVolume = new VolumeSampleProvider(output);
            sequential = new SequentialSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };
            systemSounds = new SequentialSampleProvider(ieeeFloatWaveFormat) { ReadFully = true };

            // Keep one device alive and mix independent logical lanes into it. This avoids
            // separate WaveOut streams competing for the same device during a new callout.
            mixer.AddMixerInput(sequential);
            mixer.AddMixerInput(systemSounds);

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

        public void SetPlaybackGainDb(double decibels)
        {
            var gain = PlaybackGain.ToLinear(decibels);
            if (gain != 0f) voiceVolume.Volume = gain;
            SetMuted(gain == 0f);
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

        public void PlayStageSound(AutoResampledCachedSound sound, bool isSequential, bool isSystem,
            Func<AutoResampledCachedSound> renderForCurrentVoice) =>
            Enqueue(sound, isSequential, isSystem, preview: false, stageSound: true, renderForCurrentVoice);

        public void PlayPreview(AutoResampledCachedSound sound) =>
            Enqueue(sound, isSequential: false, isSystem: false, preview: true);

        public void StopPreview()
        {
            var previous = Interlocked.Exchange(ref previewInput, null);
            if (previous != null) mixer.RemoveMixerInput(previous);
        }

        public void StopSystemSounds()
        {
            systemSounds.Clear();
            lock (pending) pending.RemoveWhere(input => input.OnSystemQueue);
        }

        public void StopStageSounds()
        {
            // Also invalidate overlapping calls which bypass both sequential queues.
            stage = new object();
            sequential.Clear();
            systemSounds.Clear();
            lock (pending) pending.Clear();
        }

        public void RefreshPendingVoice()
        {
            lock (pending)
                foreach (var input in pending) input.Refresh();
        }

        // Only pending calls retain a renderer. The first mixer read commits to
        // one voice for the entire call, including its modifiers and tempo tail.
        private sealed class StageInput(ZTMZAudioPlaybackEngine owner, ISampleProvider source,
            bool onSystemQueue, Func<ISampleProvider> render) : ISampleProvider
        {
            private readonly object belongsTo = owner.stage;
            private Task<ISampleProvider> replacement;
            public bool OnSystemQueue => onSystemQueue;
            public WaveFormat WaveFormat => owner.mixer.WaveFormat;

            public void Refresh() => replacement = Task.Run(render);

            public int Read(Span<float> buffer)
            {
                if (owner.stage != belongsTo) return 0;
                if (render != null)
                {
                    lock (owner.pending)
                    {
                        if (replacement is { IsCompleted: false })
                        {
                            // Keep this position in the queue without blocking the audio callback.
                            buffer.Clear();
                            return buffer.Length;
                        }
                        owner.pending.Remove(this);
                        render = null;
                        if (replacement != null)
                        {
                            source = replacement.IsCompletedSuccessfully ? replacement.Result : null;
                            replacement = null;
                        }
                    }
                }
                return source == null ? 0 : source.Read(buffer);
            }
        }

        private ISampleProvider CreateInput(AutoResampledCachedSound sound, float rate, int effect)
        {
            ISampleProvider input = new AutoResampledCachedSoundSampleProvider(sound);
            if (float.IsFinite(rate) && rate > 0 && rate != 1f)
                input = new VariSpeedSampleProvider(input, 50, rate);
            if (effect > 0) input = new InterComEffectSampleProvider(input, effect);
            return ConvertToRightChannelCount(input);
        }

        private void Enqueue(AutoResampledCachedSound sound, bool isSequential, bool isSystem, bool preview,
            bool stageSound = false, Func<AutoResampledCachedSound> renderForCurrentVoice = null)
        {
            StageInput queued = null;
            try
            {
                var rate = PlaybackRate;
                var effect = Config.Instance.IntercomEffect;
                var input = CreateInput(sound, rate, effect);
                if (stageSound)
                {
                    ISampleProvider Render()
                    {
                        try
                        {
                            var next = renderForCurrentVoice();
                            if (next == null || next.IsEmpty) return null;
                            next.Gain = sound.Gain;
                            next.Tension = sound.Tension;
                            next.PlaySpeed = rate;
                            return CreateInput(next, rate, effect);
                        }
                        catch (Exception error)
                        {
                            RecordError(error);
                            return null;
                        }
                    }
                    queued = new StageInput(this, input, isSequential && isSystem,
                        renderForCurrentVoice == null ? null : Render);
                    if (renderForCurrentVoice != null)
                        lock (pending) pending.Add(queued);
                    input = queued;
                }
                if (preview)
                {
                    // Replace only the audition. Stage calls and system audio keep playing.
                    StopPreview();
                    previewInput = input;
                    mixer.AddMixerInput(previewInput);
                }
                else AddMixerInput(input, isSequential, isSystem);
                Interlocked.Increment(ref queuedSoundCount);
                Interlocked.Exchange(ref lastSoundQueuedUtcTicks, DateTime.UtcNow.Ticks);
            }
            catch (Exception exception)
            {
                if (queued != null)
                    lock (pending) pending.Remove(queued);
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
                    systemSounds.AddSequentialInput(input);
                }
                else
                {
                    sequential.AddSequentialInput(input);
                }
            }
            else
            {
                mixer.AddMixerInput(input);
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
