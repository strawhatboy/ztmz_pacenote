using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Core;

public partial class ProfileManager
{
    // Keep references to the chosen takes, not a full stage of duplicated PCM.
    // Use the entry itself as the key because consecutive calls can share a distance.
    private sealed class ScriptAudio(
        ProfileManager owner, IReadOnlyList<AudioFile> route, VoiceSettings voice, IGamePacenoteAudioProvider provider)
    {
        private readonly ConcurrentDictionary<AudioFile, Lazy<List<AutoResampledCachedSound>>> _calls = new();

        public bool MatchesCurrentSelection =>
            ReferenceEquals(route, owner.AudioFiles) && voice == owner.CurrentVoiceSettings &&
            ReferenceEquals(provider, Volatile.Read(ref owner._activeGameAudioProvider));

        // Only the stage worker mixes audio. Hold just the next mix for the
        // duration check and playback, releasing it with the plan on a switch.
        private AudioFile _source;
        private AudioFile _rendered;
        public AudioFile Render(AudioFile entry)
        {
            if (ReferenceEquals(entry, _source)) return _rendered;
            _rendered = new AudioFile
            {
                Distance = entry.Distance,
                PacenoteRecord = entry.PacenoteRecord,
                Sound = MixClips(Resolve(entry))
            };
            _source = entry;
            return _rendered;
        }

        private List<AutoResampledCachedSound> Resolve(AudioFile entry) =>
            _calls.GetOrAdd(entry, static (source, plan) =>
                new Lazy<List<AutoResampledCachedSound>>(() => plan.Load(source)), this).Value;

        private List<AutoResampledCachedSound> Load(AudioFile source)
        {
            try
            {
                return owner.ResolvePacenoteClips(source.PacenoteRecord, voice.Package, provider);
            }
            catch (Exception ex)
            {
                owner._logger.Error(ex, "Failed to prepare pacenote at {0}m.", source.Distance);
                return [];
            }
        }

        private int _earliestRequested = route.Count;

        public void WarmFrom(int index, bool background)
        {
            // A rewind can expose calls skipped when the voice was changed.
            // Only schedule the newly exposed portion of the route.
            var start = Math.Max(0, index);
            int end;
            do
            {
                end = Volatile.Read(ref _earliestRequested);
                if (start >= end) return;
            } while (Interlocked.CompareExchange(ref _earliestRequested, start, end) != end);

            void Warm()
            {
                for (var i = start; i < end; i++)
                {
                    if (!ReferenceEquals(this, Volatile.Read(ref owner._scriptAudio))) return;
                    if (route[i].PacenoteRecord != null) Resolve(route[i]);
                }
            }

            if (background) _ = Task.Run(Warm);
            else Warm();
        }
    }

    private ScriptAudio _scriptAudio;

    private ScriptAudio NewScriptAudio() =>
        new(this, AudioFiles, CurrentVoiceSettings, Volatile.Read(ref _activeGameAudioProvider));

    // The stage loader already runs on a worker. Finish the initial disk reads
    // before announcing that the stage is ready for distance-based playback.
    internal void PrepareScriptAudio()
    {
        var plan = NewScriptAudio();
        Volatile.Write(ref _scriptAudio, plan);
        plan.WarmFrom(CurrentPlayIndex, background: false);
    }

    internal void EndScriptAudio() => Volatile.Write(ref _scriptAudio, null);

    // Selection never waits for disk. Start with the upcoming call and let a
    // newer request supersede this pass between calls, even while paused.
    private void RefreshScriptVoice()
    {
        var previous = Volatile.Read(ref _scriptAudio);
        if (previous == null || previous.MatchesCurrentSelection) return;
        var next = NewScriptAudio();
        if (Interlocked.CompareExchange(ref _scriptAudio, next, previous) == previous)
            next.WarmFrom(CurrentPlayIndex, background: true);
    }

    public AudioFile CurrentAudioFile
    {
        get
        {
            var index = CurrentPlayIndex;
            if (AudioFiles == null || (uint)index >= (uint)AudioFiles.Count) return null;
            var source = AudioFiles[index];
            if (source.PacenoteRecord == null) return source;

            // A selection can change during a cold decode. Only dispatch a call
            // that still belongs to the selected voice when that decode completes.
            while (Volatile.Read(ref _scriptAudio) is { } plan)
            {
                if (!plan.MatchesCurrentSelection)
                {
                    RefreshScriptVoice();
                    continue;
                }
                var rendered = plan.Render(source);
                if (plan == Volatile.Read(ref _scriptAudio) && plan.MatchesCurrentSelection)
                    return rendered;
            }
            return null;
        }
    }
}
