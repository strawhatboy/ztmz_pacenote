using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Core
{


    public partial class ProfileManager
    {
        private readonly IAudioPlaybackEngineFactory _audioPlaybackEngineFactory;
        public static string DEFAULT_CODRIVER_PACKAGE_ID = "620ffdba-c437-54d4-897e-2bdba265148f";
        internal const string LEGACY_CODRIVER_PACKAGE_ID = "3322c09e-142e-42a1-90fe-2ffc81d03548";
        private NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();

        public string CurrentProfile { set; get; }
        public string CurrentItineraryPath { set; get; }
        public string CurrentCoDriverName { set; get; }

        public string CurrentScriptPath { set; get; }
        public ScriptReader CurrentScriptReader { get; private set; }

        private volatile string _currentCoDriverSoundPackagePath = string.Empty;
        public string CurrentCoDriverSoundPackagePath
        {
            set
            {
                lock (_playbackLock)
                {
                    var path = value ?? string.Empty;
                    var changed = path != _currentCoDriverSoundPackagePath;
                    if (changed) StopPreview();
                    _currentCoDriverSoundPackagePath = path;
                    if (changed) Player?.RefreshPendingVoice();
                }
                RefreshScriptVoice();
            }
            get => _currentCoDriverSoundPackagePath;
        }

        private CoDriverPackage SelectedVoice =>
            CoDriverPackages.TryGetValue(CurrentCoDriverSoundPackagePath, out var package) ? package : null;

        public CoDriverPackageInfo CurrentCoDriverSoundPackageInfo => SelectedVoice?.Info;

        public CoDriverPackage DefaultCoDriverSoundPackage => ResolveDefaultCoDriver(this.CoDriverPackages.Values);

        internal static CoDriverPackage ResolveDefaultCoDriver(IEnumerable<CoDriverPackage> packages) =>
            ResolveBundledVoice(packages, package => package.Info?.id);

        public static CoDriverPackageInfo ResolveDefaultCoDriverInfo(IEnumerable<CoDriverPackageInfo> packages) =>
            ResolveBundledVoice(packages, info => info.id);

        private static T ResolveBundledVoice<T>(IEnumerable<T> packages, Func<T, string> id) where T : class
        {
            // Older installations may still have only the previous bundled voice.
            T legacy = null;
            foreach (var package in packages)
            {
                var packageId = id(package);
                if (string.Equals(packageId, DEFAULT_CODRIVER_PACKAGE_ID, StringComparison.OrdinalIgnoreCase)) return package;
                if (legacy == null && string.Equals(packageId, LEGACY_CODRIVER_PACKAGE_ID, StringComparison.OrdinalIgnoreCase))
                    legacy = package;
            }
            return legacy;
        }

        private volatile int _currentPlayIndex;
        public int CurrentPlayIndex { get => _currentPlayIndex; set => _currentPlayIndex = value; }

        // Keep decoded takes across switches. A replacement package at the same path
        // gets its own cache, even if an earlier decode is still finishing.
        private readonly ConditionalWeakTable<CoDriverPackage, ConcurrentDictionary<string, Lazy<AutoResampledCachedSound>>> _voiceClips = new();
        private readonly ConcurrentDictionary<string, Lazy<AutoResampledCachedSound>> _nativeClips = new();
        private readonly object _playbackLock = new();
        private long _previewRequest;
        private IGamePacenoteAudioProvider _activeGameAudioProvider;
        private readonly ConcurrentDictionary<ExampleAudioCacheKey, Lazy<AutoResampledCachedSound>>
            exampleAudioCache = new();

        public AudioOutputDeviceInfo CurrentPlayDevice { get; private set; }

        public void SetCurrentPlayDevice(AudioOutputDeviceInfo device, int deviceIndex)
        {
            ArgumentNullException.ThrowIfNull(device);

            var nextPlayer = _audioPlaybackEngineFactory.Create(
                new AudioPlaybackEngineOptions(
                    device.Id,
                    deviceIndex,
                    Config.Instance.UseSequentialMixerToHandleAudioConflict,
                    Config.Instance.PlaybackDeviceDesiredLatency));
            IAudioPlaybackEngine previousPlayer;
            lock (_playbackLock)
            {
                nextPlayer.SetPlaybackGainDb(CurrentPlaybackGainDb);
                previousPlayer = Player;
                Player = nextPlayer;
                CurrentPlayDevice = device;
            }
            try
            {
                previousPlayer?.Dispose();
            }
            catch (Exception exception)
            {
                _logger.Warn(exception, "Failed to dispose the previous audio output after switching devices.");
            }
        }

        public void StopCurrentAudioOutput()
        {
            IAudioPlaybackEngine previousPlayer;
            lock (_playbackLock)
            {
                previousPlayer = Player;
                Player = null;
                CurrentPlayDevice = null;
            }
            try
            {
                previousPlayer?.Dispose();
            }
            catch (Exception exception)
            {
                _logger.Warn(exception, "Failed to stop the current audio output.");
            }
        }

        private double playbackGainDb = Config.Instance.UI_PlaybackGainDb;
        public double CurrentPlaybackGainDb
        {
            get => playbackGainDb;
            set
            {
                lock (_playbackLock)
                {
                    playbackGainDb = PlaybackGain.NormalizeDb(value);
                    // Also silence calls that are already playing and the device keep-alive signal.
                    var muted = PlaybackGain.IsMuted(playbackGainDb);
                    if (muted) StopPreview();
                    Player?.SetPlaybackGainDb(playbackGainDb);
                }
            }
        }

        public float _currentPlaySpeed = 1.0f;

        public float CurrentPlaySpeed
        {
            set
            {
                var maximum = Config.Instance.UseDynamicPlaybackSpeed
                    ? Config.Instance.DynamicPlaybackMaxSpeed
                    : 1.5f; // The manual control's full range is available when dynamic speed is off.
                _currentPlaySpeed = float.IsFinite(value) && value > 0
                    ? Math.Min(value, maximum)
                    : 1.0f;
            }
            get
            {
                return _currentPlaySpeed;
            }
        }
        public float CurrentTension { set; get; } = 0f;

        // private WaveOutEvent _exampleWaveOut;

        public int AudioPacenoteCount { private set; get; }
        public int ScriptPacenoteCount { private set; get; }


        public List<AudioFile> AudioFiles { set; get; } = new List<AudioFile>();

        public ConcurrentDictionary<string, CoDriverPackage> CoDriverPackages { set; get; } = new ConcurrentDictionary<string, CoDriverPackage>();


        //public IEnumerable<Mp3FileReader> Players { set; get; }
        //public IList<MediaPlayer> Players { set; get; } = new List<MediaPlayer>();
        //public IList<SoundPlayer> Players { set; get; } = new List<SoundPlayer>();
        //public IList<WaveOutEvent> Players { set; get; } = new List<WaveOutEvent>();

        public IAudioPlaybackEngine Player { set; get; }



        public AudioFile NextAudioFile => AudioFiles != null && CurrentPlayIndex >= 0 && CurrentPlayIndex < AudioFiles.Count - 1
            ? AudioFiles[CurrentPlayIndex + 1] : null;

        //public SoundPlayer CurrentSoundPlayer => this.Players != null && this.CurrentPlayIndex < this.Players.Count()
        //    ? this.Players[this.CurrentPlayIndex]
        //    : null;        
        //public WaveOutEvent CurrentSoundPlayer => this.Players != null && this.CurrentPlayIndex < this.Players.Count()
        //    ? this.Players[this.CurrentPlayIndex]
        //    : null;

        private object obj = new();

        private readonly ProfileCatalogService _profileCatalog;


        public ProfileManager()
            : this(
                AudioPlatformServices.CreateDefaultPlaybackEngineFactory(),
                new ProfileCatalogService(AppLevelVariables.Instance))
        {
        }

        public ProfileManager(IAudioPlaybackEngineFactory audioPlaybackEngineFactory)
            : this(
                audioPlaybackEngineFactory,
                new ProfileCatalogService(AppLevelVariables.Instance))
        {
        }

        public ProfileManager(
            IAudioPlaybackEngineFactory audioPlaybackEngineFactory,
            ProfileCatalogService profileCatalog)
        {
            _audioPlaybackEngineFactory = audioPlaybackEngineFactory ??
                throw new ArgumentNullException(nameof(audioPlaybackEngineFactory));
            _profileCatalog = profileCatalog ??
                throw new ArgumentNullException(nameof(profileCatalog));
            _logger.Debug("initializing profile manager");
            _profileCatalog.GetProfileDirectories();
            _profileCatalog.GetCoDriverDirectories();
            this.CreateNewProfile(Constants.DEFAULT_PROFILE);

            _logger.Debug("initializing codriver sounds");


            //load supported audio types

            // var jsonContent = File.ReadAllText("supported_audio_types.json");
            // this.SupportedAudioTypes = JsonConvert.DeserializeObject<string[]>(jsonContent).ToList();
            // this.SupportedAudioTypes = Config.Instance.SupportedAudioTypes;

            // load all codriver sounds
            this.initCodriverSounds().Wait();
        }

        private AutoResampledCachedSound BuildExampleAudio(ExampleAudioCacheKey cacheKey)
        {
            var stopwatch = Stopwatch.StartNew();
            var exampleAudio = new AutoResampledCachedSound();
            var parts = cacheKey.PacenoteString.Split(
                new char[] { ',', '/' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var sound = this.getSoundByKeyword(part.Trim(), cacheKey.Voice.Package);
                exampleAudio.Append(sound);
            }

            if (stopwatch.ElapsedMilliseconds >= 250)
            {
                _logger.Info(
                    "Prepared codriver example audio with {0} token(s) in {1} ms.",
                    parts.Length,
                    stopwatch.ElapsedMilliseconds);
            }
            else
            {
                _logger.Debug(
                    "Prepared codriver example audio with {0} token(s) in {1} ms.",
                    parts.Length,
                    stopwatch.ElapsedMilliseconds);
            }
            return exampleAudio;
        }

        public void PrepareExampleAudio()
        {
            if (!TryCreateExampleAudioCacheKey(out var cacheKey))
            {
                return;
            }

            var cached = GetOrCreateExampleAudio(cacheKey);
            if (cached.IsValueCreated)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    _ = cached.Value;
                }
                catch (Exception exception)
                {
                    exampleAudioCache.TryRemove(cacheKey, out _);
                    _logger.Warn(exception, "Failed to prepare the codriver example audio.");
                }
            });
        }

        private async Task initCodriverSounds()
        {
            var packages = await _profileCatalog.LoadCoDriversAsync();
            var loaded = new ConcurrentDictionary<string, CoDriverPackage>(packages,
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            lock (_playbackLock)
            {
                if (SelectedVoice != null) StopPreview();
                CoDriverPackages = loaded;
                Player?.RefreshPendingVoice();
            }
        }

        public async Task RefreshCodriverSounds()
        {
            await this.initCodriverSounds();
            this.exampleAudioCache.Clear();
            RefreshScriptVoice();
        }

        public async Task AddCodriverSounds(string path)
        {
            var package = await CoDriverPackage.Import(path);
            if (package != null)
            {
                lock (_playbackLock)
                {
                    CoDriverPackages[package.Info.Path] = package;
                    if (ReferenceEquals(SelectedVoice, package)) Player?.RefreshPendingVoice();
                }
                RefreshScriptVoice();
            }
        }

        private AutoResampledCachedSound getSoundFromCache(string path) =>
            ProcessSound(DecodeOnce(_nativeClips, path));

        private static AutoResampledCachedSound ProcessSound(AutoResampledCachedSound cachedSound)
        {
            if (Config.Instance.AudioProcessType == (int)AudioProcessType.CutHeadAndTail)
                return new AutoResampledCachedSound(cachedSound.CutHeadAndTail(Config.Instance.FactorToRemoveSpaceFromAudioFiles));
            return cachedSound;
        }

        // ConcurrentDictionary alone can run the value factory twice on a cold miss.
        // Share the decode between stage preparation, live calls and previews.
        private static AutoResampledCachedSound DecodeOnce(
            ConcurrentDictionary<string, Lazy<AutoResampledCachedSound>> cache, string path) =>
            cache.GetOrAdd(path, static file => new Lazy<AutoResampledCachedSound>(
                () => CoDriverPackage.DecodeRecording(file))).Value;

        internal static AutoResampledCachedSound SelectVoiceTake<TKey>(
            TKey key,
            bool preload,
            ConcurrentDictionary<TKey, ConcurrentBag<AutoResampledCachedSound>> preloaded,
            ConcurrentDictionary<TKey, ConcurrentBag<string>> paths,
            ConcurrentDictionary<string, Lazy<AutoResampledCachedSound>> cache)
        {
            if (preload && preloaded.TryGetValue(key, out var clips) && !clips.IsEmpty)
                return clips.ElementAt(Random.Shared.Next(clips.Count));

            // Preload may have been turned on after the file index was built.
            if (!paths.TryGetValue(key, out var files) || files.IsEmpty) return null;
            var takes = files.ToArray();
            var start = Random.Shared.Next(takes.Length);
            for (var i = 0; i < takes.Length; i++)
            {
                // Cache failures until the next stage or package refresh. A damaged
                // take must not silence the rest of the call or abort script loading.
                var clip = DecodeOnce(cache, takes[(start + i) % takes.Length]);
                if (!clip.IsEmpty) return clip;
            }
            return null;
        }

        public List<string> GetAllProfiles()
        {
            return _profileCatalog.GetProfileDirectories().ToList();
        }

        public List<string> GetAllCodrivers()
        {
            _logger.Debug("getting all codrivers");
            var dirs = _profileCatalog.GetCoDriverDirectories().ToList();
            _logger.Debug("found {0} codrivers", dirs.Count);
            return dirs;
        }

        internal List<CoDriverPackage> GetSelectableCoDrivers()
        {
            var packages = new List<CoDriverPackage>();
            foreach (var directory in GetAllCodrivers())
            {
                if (CoDriverPackages.TryGetValue(directory, out var package) &&
                    IsSelectable(package, Config.Instance.UseDefaultSoundPackageByDefault))
                    packages.Add(package);
            }
            return packages;
        }

        internal static bool IsSelectable(CoDriverPackage package, bool showLegacyDefault)
        {
            var path = package.Info.Path;
            // Drafts remain editable in My Creations even before the first recording.
            if (VoiceProjects.IsProject(path)) return !package.tokensPath.IsEmpty;
            var legacy = Constants.DEFAULT_CODRIVER.Replace('\\', Path.DirectorySeparatorChar);
            return showLegacyDefault || !(path.Equals(legacy, StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(Path.DirectorySeparatorChar + legacy, StringComparison.OrdinalIgnoreCase));
        }

        public void CreateNewProfile(string profileName)
        {
            Directory.CreateDirectory(
                AppLevelVariables.Instance.GetPath(
                    Path.Combine(Constants.PATH_PROFILES, profileName)));
            this.CurrentProfile = profileName;
        }

        public string StartRecording(IGame game, string itinerary)
        {
            string filesPath = this.GetRecordingsFolder(game, itinerary);
            this.CurrentScriptPath = game.GamePacenoteReader.GetScriptFileForRecording(this.CurrentProfile, game, itinerary);
            this.CurrentItineraryPath = filesPath;
            return filesPath;
        }

        public string GetRecordingsFolder(IGame game, string itinerary)
        {
            string filesPath = AppLevelVariables.Instance.GetPath(
                Path.Combine(Constants.PATH_PROFILES, this.CurrentProfile, game.Name, itinerary));
            Directory.CreateDirectory(filesPath);
            return filesPath;
        }
        public string GetScriptFile(string itinerary)
        {
            return this.GetScriptFile(itinerary, this.CurrentProfile);
        }

        public string GetScriptFile(string itinerary, string profile)
        {
            string filePath = AppLevelVariables.Instance.GetPath(
                Path.Combine(Constants.PATH_PROFILES, profile, $"{itinerary}.pacenote"));
            if (!File.Exists(filePath))
            {
                File.WriteAllText(filePath, "");
            }

            this.CurrentScriptPath = filePath;
            return filePath;
        }

        public void StopRecording(string codriver)
        {
            // save the codriver name to config
            File.WriteAllText(Path.Join(this.CurrentItineraryPath, Constants.CODRIVER_FILENAME), codriver);
        }

        private void RetryFailedLiveRecordings()
        {
            // Live games cannot warm the next stage from a script. Keep successful
            // takes hot, but give files that were unavailable last stage another try.
            if (CoDriverPackages is not { IsEmpty: false }) return;
            foreach (var (_, clips) in _voiceClips)
                foreach (var entry in clips)
                    if (entry.Value.IsValueCreated && entry.Value.Value.IsEmpty)
                        clips.TryRemove(entry);
        }

        public void StartReplaying(IGame game, string itinerary, int playMode = 1)
        {
            _logger.Trace("Start playing pacenotes: {0} {1}", game.Name, itinerary);
            EndScriptAudio();
            SetActiveGameAudioProvider(game);
            if (!GamePacenoteSourcePolicy.AllowsDistancePlayback(game))
            {
                RetryFailedLiveRecordings();
                AudioFiles = [];
                this.AudioPacenoteCount = 0;
                this.ScriptPacenoteCount = 0;
                this.CurrentScriptReader = null;
                this.CurrentScriptPath = string.Empty;
                this.CurrentItineraryPath = string.Empty;
                this.CurrentPlayIndex = 0;
                _logger.Info("Using live pacenotes only for {0}; distance scripts are disabled.", game.Name);
                return;
            }
            _nativeClips.Clear();
            _voiceClips.Clear();
            CurrentItineraryPath = GetRecordingsFolder(game, itinerary);
            CurrentScriptPath = game.GamePacenoteReader.GetScriptFileForReplaying(CurrentProfile, game, itinerary);
            CurrentScriptReader = null;
            var audioFiles = new List<AudioFile>();
            AudioPacenoteCount = 0;
            ScriptPacenoteCount = 0;
            AudioFiles = [];

            if (playMode == 0 || playMode == 2)
            {
                // load codriver name
                var codirverfilepath = Path.Join(this.CurrentItineraryPath, Constants.CODRIVER_FILENAME);
                if (File.Exists(codirverfilepath))
                {
                    var codriver = File.ReadLines(codirverfilepath).FirstOrDefault();
                    this.CurrentCoDriverName = codriver;
                }
                else
                {
                    this.CurrentCoDriverName = "???";
                }

                audioFiles.AddRange(ReadRecordedCalls(CurrentItineraryPath));
                this.AudioPacenoteCount = audioFiles.Count;
            }

            _logger.Trace("Start to get audios when starting playing pacenotes {0} {1} with {2} pacenotes", game.Name, itinerary, this.AudioPacenoteCount);
            if (playMode == 1 || playMode == 2)
            {
                var reader = game.GamePacenoteReader.ReadPacenoteRecord(this.CurrentProfile, game, itinerary);
                this.CurrentScriptReader = reader;
                foreach (var record in reader?.PacenoteRecords ?? [])
                {
                    if (!record.Distance.HasValue) continue;
                    audioFiles.Add(new AudioFile { Distance = (int)record.Distance, PacenoteRecord = record });
                    ScriptPacenoteCount++;
                }
            }

            AudioFiles = audioFiles.OrderBy(call => call.Distance).ToList();
            CurrentPlayIndex = 0;
            if (ScriptPacenoteCount > 0) PrepareScriptAudio();
            var gainDb = CurrentPlaybackGainDb;
            _logger.Info("Pacenotes prepared for {0}: mode={1}, script notes={2}, recorded calls={3}, queued={4}, muted={5}, output active={6}, slider={7} dB.",
                game.Name, playMode, ScriptPacenoteCount, AudioPacenoteCount, AudioFiles.Count,
                PlaybackGain.IsMuted(gainDb), Player?.Status.IsActive == true, gainDb);
        }

        internal static IEnumerable<AudioFile> ReadRecordedCalls(string directory)
        {
            foreach (var filter in Constants.SupportedAudioTypes)
            foreach (var path in Directory.EnumerateFiles(directory, filter))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(path), out var distance)) continue;
                var sound = CoDriverPackage.DecodeRecording(path);
                if (!sound.IsEmpty) yield return new AudioFile { Distance = distance, Sound = sound };
            }
        }

        private List<AutoResampledCachedSound> ResolvePacenoteClips(
            PacenoteRecord record,
            CoDriverPackage package,
            IGamePacenoteAudioProvider gameAudioProvider = null)
        {
            var clips = new List<AutoResampledCachedSound>(record.Pacenotes.Count);
            var spansByStartIndex = gameAudioProvider == null ? null : record.SourceAudioCueSpans
                .Where(span => span.PacenoteCount > 0)
                .GroupBy(span => span.PacenoteStartIndex)
                .ToDictionary(group => group.Key, group => group.First());

            for (var noteIndex = 0; noteIndex < record.Pacenotes.Count; noteIndex++)
            {
                if (gameAudioProvider != null &&
                    spansByStartIndex.TryGetValue(noteIndex, out var span) &&
                    TryAppendNativePacenoteAudio(clips, gameAudioProvider, span.Cue))
                {
                    noteIndex += span.PacenoteCount - 1;
                    continue;
                }

                var note = record.Pacenotes[noteIndex];
                clips.Add(getSoundByKeyword(note.Note, package));
                foreach (var modifier in note.Modifiers)
                {
                    clips.Add(getSoundByKeyword(modifier, package));
                }
            }

            return clips;
        }

        private static AutoResampledCachedSound MixClips(List<AutoResampledCachedSound> clips)
        {
            if (clips.Count == 1) return new AutoResampledCachedSound(clips[0].AudioData);
            var sound = new AutoResampledCachedSound();
            foreach (var clip in clips) sound.Append(clip);
            return sound;
        }

        private bool TryAppendNativePacenoteAudio(
            List<AutoResampledCachedSound> target,
            IGamePacenoteAudioProvider provider,
            GamePacenoteAudioCue cue)
        {
            try
            {
                if (!provider.TryResolvePacenoteAudio(cue, out var resolution) ||
                    resolution.Segments.Count == 0 ||
                    resolution.Segments.Any(segment => segment.AlternativePaths.Count == 0))
                {
                    return false;
                }

                // Fallback replaces the entire cue, including any earlier segments.
                var segments = new List<AutoResampledCachedSound>(resolution.Segments.Count);
                foreach (var segment in resolution.Segments)
                {
                    var path = segment.AlternativePaths[Random.Shared.Next(segment.AlternativePaths.Count)];
                    var clip = getSoundFromCache(path);
                    if (clip.IsEmpty) return false;
                    segments.Add(clip);
                }
                target.AddRange(segments);
                return true;
            }
            catch (Exception exception)
            {
                _logger.Warn(
                    exception,
                    "Failed to resolve native pacenote audio from {0} for type {1}; using the selected ZTMZ co-driver.",
                    cue.ProviderId,
                    cue.PacenoteType);
                return false;
            }
        }
        private AutoResampledCachedSound getSoundByKeyword(string keyword, CoDriverPackage package)
        {
            if (string.IsNullOrEmpty(keyword) || package == null)
            {
                return new AutoResampledCachedSound();
            }
            _logger.Trace("Getting sound by keyword {0} {1}", keyword, package.Info?.Path);
            // keyword is the filename used to find the correct audio file, in new sqlite3 based pacenote structure,
            // we first use this keyword to find the corresponding pacenote id (integer), then random select an audio file
            // related to the pacenote id
            if (Base.Script.ScriptResource.Instance.FilenameToIdDict.TryGetValue(keyword, out var id))
            {
                if (Config.Instance.UseReversePacenote)
                {
                    // try to find the reverse pacenote
                    if (Base.Script.ScriptResource.Instance.ReverseCorners.Any(r => r.id == id))
                    {
                        var reverseId = Base.Script.ScriptResource.Instance.ReverseCorners.First(r => r.id == id).replacement_id;
                        if (reverseId != -1)
                        {
                            id = reverseId;
                        }
                    }
                }
            }
            else
            {
                var take = SelectVoiceTake(keyword, Config.Instance.PreloadSounds, package.tokens, package.tokensPath, _voiceClips.GetOrCreateValue(package));
                return take == null ? new AutoResampledCachedSound() : ProcessSound(take);
            }

            return getSoundById(id, package, new HashSet<int>());
        }

        private AutoResampledCachedSound getSoundById(int id, CoDriverPackage package, HashSet<int> visitedIds, bool isFinal = false)
        {
            if (id == -1)
            {
                return new AutoResampledCachedSound();
            }

            if (Config.Instance.RemoveIntoAndOnto && Constants.IsPacenoteConnector(id))
            {
                return new AutoResampledCachedSound();
            }

            var take = SelectVoiceTake(id, Config.Instance.PreloadSounds, package.id2tokens, package.id2tokensPath, _voiceClips.GetOrCreateValue(package));
            if (take != null) return ProcessSound(take);

            // not found, visited, try fallbacks
            visitedIds.Add(id);
            // not found, try fallback ids or default codriver package
            if (ZTMZ.PacenoteTool.Base.Script.ScriptResource.Instance.FallbackDict.ContainsKey(id))
            {
                var fallbacks = ZTMZ.PacenoteTool.Base.Script.ScriptResource.Instance.FallbackDict[id];
                AutoResampledCachedSound sound = new AutoResampledCachedSound();
                var fallbackSounds = ResolveFallbackSounds(
                    fallbacks,
                    visitedIds,
                    (fallback, branchVisitedIds) => getSoundById(fallback, package, branchVisitedIds, isFinal));
                foreach (var fallbackSound in fallbackSounds)
                {
                    sound.Append(fallbackSound);
                }

                if (fallbackSounds.Count > 0)
                {
                    return sound;
                }
            }

            if (!isFinal && Config.Instance.UseDefaultSoundPackageForFallback &&
                DefaultCoDriverSoundPackage is { } bundled && !ReferenceEquals(bundled, package))
            {
                return getSoundById(id, bundled, visitedIds, true);
            }
            return new AutoResampledCachedSound();
        }

        internal static IReadOnlyList<AutoResampledCachedSound> ResolveFallbackSounds(
            IEnumerable<int> fallbacks,
            IReadOnlySet<int> visitedIds,
            Func<int, HashSet<int>, AutoResampledCachedSound> resolve)
        {
            var sounds = new List<AutoResampledCachedSound>();
            foreach (var fallback in fallbacks)
            {
                if (visitedIds.Contains(fallback))
                {
                    continue;
                }

                var branchVisitedIds = new HashSet<int>(visitedIds);
                var fallbackSound = resolve(fallback, branchVisitedIds);
                if (!fallbackSound.IsEmpty)
                {
                    sounds.Add(fallbackSound);
                }
            }

            return sounds;
        }

        // need to be run in a non-UI thread
        public bool Play() => PlayScriptCall(beforeStart: false, null);

        internal bool PlayScriptCall(bool beforeStart, Func<bool> isCurrent)
        {
            while (true)
            {
                var plan = Volatile.Read(ref _scriptAudio);
                var audioFile = CurrentAudioFile;
                if (audioFile == null) return false;
                var sound = audioFile.Sound;
                if (sound.IsEmpty)
                {
                    CurrentPlayIndex++;
                    if (!beforeStart)
                        _logger.Warn("No playable audio tokens were found for pacenote at {0}m: {1}",
                            audioFile.Distance, audioFile.PacenoteRecord?.RawText);
                    return false;
                }

                lock (_playbackLock)
                {
                    if (isCurrent?.Invoke() == false) return false;
                    if (audioFile.PacenoteRecord != null &&
                        (plan != Volatile.Read(ref _scriptAudio) || plan?.MatchesCurrentSelection != true)) continue;
                    CurrentPlayIndex++;
                    if (!beforeStart && PacenoteDropoutPolicy.ShouldDrop(
                            Config.Instance.PacenoteDropoutPercentage, Random.Shared.Next(100)))
                    {
                        _logger.Debug("Mischief mode skipped pacenote at {0}m", audioFile.Distance);
                        return false;
                    }

                    var provider = Volatile.Read(ref _activeGameAudioProvider);
                    sound.Tension = CurrentTension;
                    Enqueue(sound, beforeStart || Config.Instance.UseSequentialMixerToHandleAudioConflict,
                        beforeStart, CurrentPlaySpeed, preview: false,
                        render: PacenoteRenderer(audioFile.PacenoteRecord, provider));
                    _logger.Trace("Playing {0}", CurrentPlayIndex);
                    return true;
                }
            }
        }

        // Reuse the decoded take cache. A personally recorded route clip has
        // no token record and stays unchanged across co-driver selections.
        private Func<AutoResampledCachedSound> PacenoteRenderer(
            PacenoteRecord record, IGamePacenoteAudioProvider provider = null) =>
            record == null ? null : () => MixClips(ResolvePacenoteClips(record, SelectedVoice, provider));

        // Home and the voice editor share one audition. Reserve its order before
        // scheduling work so a slow decode cannot replace a newer selection.
        internal Func<bool> BeginPreview()
        {
            var request = Interlocked.Increment(ref _previewRequest);
            return () => Volatile.Read(ref _previewRequest) == request;
        }

        private void StopPreview()
        {
            Interlocked.Increment(ref _previewRequest);
            Player?.StopPreview();
        }

        // need to be run in a non-UI thread
        public void PlayExample(float? playbackRate = null, Func<bool> isCurrent = null)
        {
            isCurrent ??= BeginPreview();
            var stopwatch = Stopwatch.StartNew();
            if (!TryCreateExampleAudioCacheKey(out var cacheKey))
            {
                _logger.Warn("Codriver example audio was skipped because no codriver is selected.");
                return;
            }

            var cachedExampleAudio = GetPreparedExampleAudio(cacheKey);
            var preparationMilliseconds = stopwatch.ElapsedMilliseconds;
            var exampleAudio = new AutoResampledCachedSound(cachedExampleAudio.AudioData);
            if (!PlayPreview(exampleAudio, playbackRate, () =>
                isCurrent() && cacheKey.Voice == CurrentVoiceSettings)) return;
            if (stopwatch.ElapsedMilliseconds >= 250)
            {
                _logger.Info(
                    "Queued codriver example audio in {0} ms ({1} ms preparing audio).",
                    stopwatch.ElapsedMilliseconds,
                    preparationMilliseconds);
            }
            else
            {
                _logger.Debug(
                    "Queued codriver example audio in {0} ms ({1} ms preparing audio).",
                    stopwatch.ElapsedMilliseconds,
                    preparationMilliseconds);
            }
        }

        private Lazy<AutoResampledCachedSound> GetOrCreateExampleAudio(
            ExampleAudioCacheKey cacheKey)
        {
            return exampleAudioCache.GetOrAdd(
                cacheKey,
                key => new Lazy<AutoResampledCachedSound>(
                    () => BuildExampleAudio(key),
                    LazyThreadSafetyMode.ExecutionAndPublication));
        }

        private AutoResampledCachedSound GetPreparedExampleAudio(
            ExampleAudioCacheKey cacheKey)
        {
            var cached = GetOrCreateExampleAudio(cacheKey);
            try
            {
                return cached.Value;
            }
            catch
            {
                if (exampleAudioCache.TryGetValue(cacheKey, out var current) &&
                    ReferenceEquals(cached, current))
                {
                    exampleAudioCache.TryRemove(cacheKey, out _);
                }

                throw;
            }
        }

        private bool TryCreateExampleAudioCacheKey(out ExampleAudioCacheKey cacheKey)
        {
            var voice = CurrentVoiceSettings;
            cacheKey = new ExampleAudioCacheKey(voice, Config.Instance.ExamplePacenoteString ?? string.Empty);
            return voice.Package != null;
        }

        private readonly record struct ExampleAudioCacheKey(VoiceSettings Voice, string PacenoteString);

        private VoiceSettings CurrentVoiceSettings => new(
            SelectedVoice,
            Config.Instance.AudioProcessType,
            Config.Instance.FactorToRemoveSpaceFromAudioFiles,
            Config.Instance.UseReversePacenote,
            Config.Instance.RemoveIntoAndOnto,
            Config.Instance.UseDefaultSoundPackageForFallback);

        private readonly record struct VoiceSettings(
            CoDriverPackage Package,
            int AudioProcessType,
            float SilenceRemovalFactor,
            bool UseReversePacenote,
            bool RemoveIntoAndOnto,
            bool UseDefaultSoundPackageForFallback);

        public void PlayMinusScript() => PlayMinusScript(null);

        private bool HasMinusScript =>
            (uint)CurrentPlayIndex < (uint)AudioFiles.Count && AudioFiles[CurrentPlayIndex].Distance < 0;

        internal void PlayMinusScript(Func<bool> isCurrent)
        {
            while (isCurrent?.Invoke() != false && HasMinusScript)
            {
                var index = CurrentPlayIndex;
                if (!PlayScriptCall(beforeStart: true, isCurrent) && CurrentPlayIndex == index) break;
            }
        }

        internal void SkipMinusScript()
        {
            // Skip without decoding a missed introduction, even after a seek behind zero.
            if (HasMinusScript) CurrentPlayIndex = FindNextPacenote(AudioFiles, 0);
        }

        internal void StopSystemSounds()
        {
            // Enqueue checks isCurrent under this same lock after any cold decode.
            lock (_playbackLock) Player?.StopSystemSounds();
        }

        internal void StopStageSounds()
        {
            lock (_playbackLock) Player?.StopStageSounds();
        }

        public void PlaySystem(string sound, bool isSequential = false, bool isSystem = false) =>
            PlaySystem(sound, isSequential, isSystem, null);

        internal void PlaySystem(string sound, bool isSequential, bool isSystem, Func<bool> isCurrent)
        {
            _logger.Trace(string.Format("Playing system sound : {0}", sound));
            AutoResampledCachedSound Render() =>
                new(getSoundByKeyword(sound, SelectedVoice).AudioData);
            var native = TryGetNativeSystemSound(sound, out var nativeAudio);
            while (true)
            {
                var voice = SelectedVoice;
                var playback = native ? new AutoResampledCachedSound(nativeAudio.AudioData) : Render();
                lock (_playbackLock)
                {
                    if (!native && !ReferenceEquals(voice, SelectedVoice)) continue;
                    playback.Tension = CurrentTension;
                    Enqueue(playback, isSequential, isSystem, CurrentPlaySpeed, preview: false, isCurrent,
                        render: native ? null : Render);
                    return;
                }
            }
        }

        public void SetActiveGameAudioProvider(IGame game)
        {
            var provider = game as IGamePacenoteAudioProvider;
            if (provider == null)
            {
                Volatile.Write(ref _activeGameAudioProvider, null);
                return;
            }

            try
            {
                provider.PreparePacenoteAudio();
                Volatile.Write(ref _activeGameAudioProvider, provider);
            }
            catch (Exception exception)
            {
                Volatile.Write(ref _activeGameAudioProvider, null);
                _logger.Warn(exception, "Failed to prepare native audio for {0}.", game.Name);
            }
        }

        public void ClearActiveGameAudioProvider(IGame game)
        {
            if (game is IGamePacenoteAudioProvider provider)
            {
                Interlocked.CompareExchange(ref _activeGameAudioProvider, null, provider);
            }
        }

        private bool TryGetNativeSystemSound(
            string systemSoundToken,
            out AutoResampledCachedSound audio)
        {
            audio = null;
            var provider = Volatile.Read(ref _activeGameAudioProvider);
            if (provider == null)
            {
                return false;
            }

            try
            {
                if (!provider.TryResolveSystemAudio(systemSoundToken, out var segment) ||
                    segment.AlternativePaths.Count == 0)
                {
                    return false;
                }

                var path = segment.AlternativePaths[Random.Shared.Next(segment.AlternativePaths.Count)];
                audio = this.getSoundFromCache(path);
                if (audio.IsEmpty) return false;
                _logger.Debug(
                    "Using native game audio {0} for system sound {1}.",
                    path,
                    systemSoundToken);
                return true;
            }
            catch (Exception exception)
            {
                _logger.Warn(
                    exception,
                    "Failed to resolve native game audio for system sound {0}; using the selected ZTMZ co-driver.",
                    systemSoundToken);
                return false;
            }
        }

        public bool PlayLivePacenote(PacenoteRecord record, Func<bool> isCurrentStage = null)
        {
            if (record is null || record.Pacenotes.Count == 0) return false;

            try
            {
                while (true)
                {
                    var voice = SelectedVoice;
                    if (voice == null) return false;
                    var sound = MixClips(ResolvePacenoteClips(record, voice));
                    if (isCurrentStage?.Invoke() == false) return false;
                    lock (_playbackLock)
                    {
                        // Selection and stage resets can race a cold decode or a device swap.
                        if (isCurrentStage?.Invoke() == false) return false;
                        if (!ReferenceEquals(voice, SelectedVoice)) continue;
                        if (sound.IsEmpty)
                        {
                            _logger.Warn("No playable audio tokens were found for live pacenote: {0}", record.RawText);
                            return false;
                        }
                        if (PacenoteDropoutPolicy.ShouldDrop(
                                Config.Instance.PacenoteDropoutPercentage, Random.Shared.Next(100)))
                        {
                            _logger.Debug("Mischief mode skipped live pacenote: {0}", record.RawText);
                            return false;
                        }
                        sound.Tension = CurrentTension;
                        Enqueue(sound, Config.Instance.UseSequentialMixerToHandleAudioConflict,
                            false, CurrentPlaySpeed, preview: false, render: PacenoteRenderer(record));
                        break;
                    }
                }
                _logger.Trace("Playing live pacenote: {0}", record.RawText);
                return true;
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Failed to play live pacenote: {0}", record.RawText);
                return false;
            }
        }

        public void PlaySound(AutoResampledCachedSound sound, bool isSequential, bool isSystem = false) =>
            Enqueue(sound, isSequential, isSystem, CurrentPlaySpeed, preview: false);

        internal bool PlayPreview(AutoResampledCachedSound sound, float? playbackRate, Func<bool> isCurrent = null) =>
            Enqueue(sound, false, false, playbackRate ?? CurrentPlaySpeed, preview: true, isCurrent);

        private bool Enqueue(AutoResampledCachedSound sound, bool isSequential, bool isSystem,
            float playbackRate, bool preview, Func<bool> isCurrent = null,
            Func<AutoResampledCachedSound> render = null)
        {
            if (sound.IsEmpty) return false;
            // Preview and stage workers enqueue concurrently. Keep the rate with its
            // input and prevent device swaps from disposing an output during enqueue.
            lock (_playbackLock)
            {
                var gainDb = CurrentPlaybackGainDb;
                if (PlaybackGain.IsMuted(gainDb) || isCurrent?.Invoke() == false) return false;
                var player = Player;
                if (player == null)
                {
                    _logger.Warn("Pacenote audio was skipped because no output device is available.");
                    return false;
                }

                sound.PlaySpeed = playbackRate;
                player.PlaybackRate = playbackRate;
                if (preview) player.PlayPreview(sound);
                else player.PlayStageSound(sound, isSequential, isSystem, render);
                return true;
            }
        }

        public void ReIndex(float distance)
        {
            if (!float.IsFinite(distance)) return;
            CurrentPlayIndex = FindNextPacenote(AudioFiles, distance);
            Volatile.Read(ref _scriptAudio)?.WarmFrom(CurrentPlayIndex, background: true);
            _logger.Info("reindex to {0}", this.CurrentPlayIndex);
        }

        internal static int FindNextPacenote(IReadOnlyList<AudioFile> notes, float distance)
        {
            // Lower bound keeps every call at the exact marker, including duplicates.
            int low = 0, high = notes.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (notes[mid].Distance < distance) low = mid + 1;
                else high = mid;
            }
            return low;
        }
    }
}
