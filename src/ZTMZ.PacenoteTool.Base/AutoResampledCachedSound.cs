using NAudio.Extras;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base
{
    public class AutoResampledCachedSound
    {
        private float[] _audioData = new float[] { };
        // Cached linear gain keeps exponentiation out of the per-sample playback path.
        public float Gain { get; set; } = 1f;

        private int _amplification;
        // Compatibility for the standalone audio compressor's legacy control.
        public int Amplification
        {
            get => _amplification;
            set
            {
                _amplification = value;
                Gain = PlaybackGain.LegacyToLinear(value);
            }
        }

        public float PlaySpeed { set; get; } = 1.0f;

        public float[] AudioData
        {
            get
            {
                return this._audioData;
            }
            private set
            {
                this._audioData = value;
                _max = null;
                _mean = null;
            }
        }

        public bool IsEmpty { get => this.AudioData.Length == 0; }

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        
        private float? _mean;
        public float Mean
        {
            get
            {
                if (!_mean.HasValue)
                {
                    _mean = (from p in this.AudioData select Math.Abs(p)).Average();
                }
                return _mean.Value;
            }
        }

        private float? _max;
        public float Max
        {
            get
            {
                if (!_max.HasValue)
                {
                    _max = (from p in this.AudioData select Math.Abs(p)).Max();
                }
                return _max.Value;
            }
        }

        /// <summary>
        /// Tension: 0f-1f, 1f: high tense
        /// </summary>
        public float Tension { set; get; } = 0f;
        
        /// <summary>
        /// Duration: In seconds
        /// </summary>
        public float Duration => (float)this.AudioData.Length / this.WaveFormat.Channels / this.WaveFormat.SampleRate;

        public void CutHeadAndTail(double cutRatio)
        {
            if (IsEmpty) return;
            var max = this.Max;
            // head
            var headIndex = 0;
            for (int i = 0; i < this._audioData.Length; i++)
            {
                if (Math.Abs(this._audioData[i]) >= max * cutRatio)
                {
                    headIndex = FrameStart(i);
                    break;
                }
            }

            var tailIndex = this._audioData.Length - 1;
            for (int i = tailIndex; i >= 0; i--)
            {
                if (Math.Abs(this._audioData[i]) >= max * cutRatio)
                {
                    tailIndex = FrameEnd(i) - 1;
                    break;
                }
            }

            if (headIndex != 0 || tailIndex != _audioData.Length - 1)
                AudioData = _audioData[headIndex..(tailIndex + 1)];
        }

        public AutoResampledCachedSound()
        {
        }
        public AutoResampledCachedSound(float[] audioData)
        {
            this.AudioData = audioData;
        }

        public AutoResampledCachedSound(string audioFileName, bool cutHeadAndTail = false)
        {
            var decoded = AudioDecodingServices.Decoder.Decode(audioFileName, 44100, 2);
            this.WaveFormat = decoded.WaveFormat;
            this.AudioData = decoded.Samples;

            // always remove zeros...
            CutHeadAndTail(1e-5);

            if (cutHeadAndTail)
            {
                CutHeadAndTail(Config.Instance.FactorToRemoveSpaceFromAudioFiles);
            }
        }

        public static int GetTailIndex(float[] audioData, float cutSampleFloatLimit = 1e-3f)
        {
            for (var i = audioData.Length - 1; i >= 0; i--)
            {
                if (MathF.Abs(audioData[i]) > cutSampleFloatLimit)
                {
                    return i;
                }
            }
            return 0;
        }

        public static int GetHeadIndex(float[] audioData, float cutSampleFloatLimit = 1e-3f)
        {
            for (var i = 0; i < audioData.Length; i++)
            {
                if (MathF.Abs(audioData[i]) > cutSampleFloatLimit)
                {
                    return i;
                }
            }
            return 0;
        }

        // Audio is interleaved. Both channels of each frame must stay together even
        // when only one channel crosses the silence threshold.
        private int FrameStart(int sample) => sample - sample % WaveFormat.Channels;
        private int FrameEnd(int sample) => Math.Min(_audioData.Length, FrameStart(sample) + WaveFormat.Channels);

        public float[] CutHeadAndTail(float cutSampleFloatLimit = 1e-3f)
        {
            var threshold = cutSampleFloatLimit * Gain;
            var head = FrameStart(GetHeadIndex(_audioData, threshold));
            var end = FrameEnd(GetTailIndex(_audioData, threshold));
            return _audioData[head..end];
        }

        public void Append(AutoResampledCachedSound sound)
        {
            this.Append(sound.AudioData);
        }

        public void Append(float[] soundData) 
        {
            if (soundData.Length == 0) return;
            if (Config.Instance.AudioProcessType == (int)AudioProcessType.MixTailAndHead)
            {
                var threshold = Config.Instance.FactorToRemoveSpaceFromAudioFiles * Gain;
                var end = FrameEnd(GetTailIndex(_audioData, threshold));
                var head = FrameStart(GetHeadIndex(soundData, threshold));
                // Align the second clip's first audible frame immediately after the first clip's last.
                var leftStart = Math.Max(0, head - end);
                var rightStart = Math.Max(0, end - head);
                var mixed = new float[Math.Max(leftStart + _audioData.Length, rightStart + soundData.Length)];
                Array.Copy(_audioData, 0, mixed, leftStart, _audioData.Length);
                for (var i = 0; i < soundData.Length; i++)
                    mixed[rightStart + i] += soundData[i];
                AudioData = mixed;
            } else {
                AudioData = this._audioData.Concat(soundData).ToArray();
            }
        }
        
        public float this[int index]
        {
            get
            {
                float res;
                
                res = this.AudioData[index] * Gain;

                if (Config.Instance.UseDynamicVolume)
                {
                    res *= (1 + Config.Instance.DynamicVolumePerturbationAmplitude *
                            Tension * MathF.Sin(
                                (float)index /
                                this.WaveFormat.SampleRate /
                                this.WaveFormat.Channels *
                                Config.Instance.DynamicVolumePerturbationFrequency * 2 * MathF.PI
                                / this.PlaySpeed
                            )
                        );
                }

                return res;
            }
        }


    }
}
