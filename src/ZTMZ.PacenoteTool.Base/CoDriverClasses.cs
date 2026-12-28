using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using SharpSevenZip;

namespace ZTMZ.PacenoteTool.Base
{

    public class AudioFile
    {
        //public string Extension { set; get; }
        //public string FileName { set; get; }
        //public string FilePath { set; get; }
        public int Distance { set; get; }

        // Script-mode entries retain their source record so playback consumers can
        // expose actual pacenote tokens instead of only a pre-mixed sound.
        public PacenoteRecord PacenoteRecord { set; get; }

        //public AudioFileReader AudioFileReader { set; get; }
        //public byte[] Content { set; get; }
        public AutoResampledCachedSound Sound { set; get; } = null;
    }

    public class CoDriverPackageInfo
    {
        public string id { set; get; }  // uuid
        public string name { set; get; }
        public string description { set; get; }
        public string gender { set; get; }
        public string language { set; get; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string author { set; get; }
        public string homepage { set; get; }
        public string version { set; get; }
        // integrity check, the percentage of the sounds that cover the pacenote tokens.
        // for example, there are 100 "simple" tokens available, and 90 of them have corresponding sounds. 
        // then the integrity_simple is 90%.
        public float integrity_simple { set; get; }
        // for example, there are 50 "normal" and 100 "simple" tokens available, and 90 of "simple", 25 of "normal" have corresponding sounds. 
        // then the integrity_normal is (90+25)/(50+100) = 76.7%
        public float integrity_normal { set; get; }
        // integrity_complex = (n_simple_available + n_normal_available + n_complex_available) / n_total
        public float integrity_complex { set; get; }

        [JsonIgnore, System.Text.Json.Serialization.JsonIgnore]
        public VoiceCoverage Coverage => new(integrity_simple, integrity_normal, integrity_complex);

        [JsonIgnore, System.Text.Json.Serialization.JsonIgnore] public string Path { set; get; }

        [JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayText =>
            string.Format("[{0}][{1}] {2}", language, GenderStr, name);

        internal void UpdateCoverage(IEnumerable<int> available)
        {
            var resource = Script.ScriptResource.Instance;
            var counts = new int[3];
            foreach (var id in available)
            {
                var level = resource.PacenoteDict[id].complexity;
                if (level is >= 0 and <= 2) counts[level]++;
            }
            static float Ratio(int count, int total) => total == 0 ? 0 : (float)count / total;
            int simple = resource.SimpleTokensCount, normal = simple + resource.NormalTokensCount;
            integrity_simple = Ratio(counts[0], simple);
            integrity_normal = Ratio(counts[0] + counts[1], normal);
            integrity_complex = Ratio(counts.Sum(), normal + resource.ComplexTokensCount);
        }

        public override string ToString()
        {
            return DisplayText;
        }

        [JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public string GenderStr
        {
            get
            {
                switch (gender)
                {
                    case "M":
                    {
                        return I18NLoader.Instance["misc.gender_male"];
                    }
                    case "F":
                    {
                        return I18NLoader.Instance["misc.gender_female"];
                    }
                }

                return I18NLoader.Instance["misc.gender_unknown"];
            }
        }
    }

    public class CoDriverPackage
    {
        private static readonly NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();

        public CoDriverPackageInfo Info { set; get; }
        public ConcurrentDictionary<int, ConcurrentBag<string>> id2tokensPath { private set; get; } = new();
        public ConcurrentDictionary<int, ConcurrentBag<AutoResampledCachedSound>> id2tokens { private set; get; } = new();
        public ConcurrentDictionary<string, ConcurrentBag<string>> tokensPath { private set; get; } = new();

        public ConcurrentDictionary<string, ConcurrentBag<AutoResampledCachedSound>> tokens { private set; get; } = new();

        public async static Task<CoDriverPackage> Load(string codriverPath) {
            CoDriverPackage package = new CoDriverPackage();
            _logger.Debug("loading codriver sounds from {0}", codriverPath);

            var infoPath = Path.Combine(codriverPath, Constants.CODRIVER_PACKAGE_INFO_FILENAME);
            package.Info = File.Exists(infoPath)
                ? await ReadMetadataAsync(infoPath)
                : new CoDriverPackageInfo { name = codriverPath, version = "0.0.0" };
            package.Info.Path = codriverPath;

            var ids = Script.ScriptResource.Instance.FilenameToIdDict;
            var preload = Config.Instance.PreloadSounds;
            var unreadable = 0;
            foreach (var file in VoiceProjects.AudioFiles(codriverPath))
            {
                // Publish a preloaded take to both indexes only after it decodes successfully.
                var sound = preload ? DecodeRecording(file) : null;
                if (preload && sound.IsEmpty)
                {
                    unreadable++;
                    continue;
                }
                var token = VoiceProjects.AudioToken(codriverPath, file);
                var known = ids.TryGetValue(token, out var id);
                package.tokensPath.GetOrAdd(token, _ => new()).Add(file);
                if (known) package.id2tokensPath.GetOrAdd(id, _ => new()).Add(file);
                if (!preload) continue;
                package.tokens.GetOrAdd(token, _ => new()).Add(sound);
                if (known) package.id2tokens.GetOrAdd(id, _ => new()).Add(sound);
            }
            if (unreadable > 0)
            {
                if (package.tokensPath.IsEmpty)
                    throw new InvalidDataException("The voice package contains no readable audio.");
                _logger.Warn("Skipped {0} unreadable recording(s) while preloading voice package {1}.",
                    unreadable, Path.GetFileName(codriverPath));
            }
            package.Info.UpdateCoverage(package.id2tokensPath.Keys);
            return package;
        }

        private static async Task<CoDriverPackageInfo> ReadMetadataAsync(string path)
        {
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize(
                    await File.ReadAllTextAsync(path), PackageJsonContext.Default.CoDriverPackageInfo)
                    ?? throw new InvalidDataException(path);
            }
            catch (System.Text.Json.JsonException ex) { throw new InvalidDataException(path, ex); }
        }

#region Import&Export

        public async Task Export(string zipPath)
        {
            var source = Info.Path;
            if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
            var relative = Path.GetRelativePath(source, zipPath);
            if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IOException(I18NLoader.Instance["studio.outside"]);
            // Check the files being archived, even if the loaded package still has sounds cached.
            if (!await Task.Run(() => HasRecording(source)))
                throw new InvalidDataException(I18NLoader.Instance["studio.recordingRequired"]);
            var archive = zipPath + "." + Guid.NewGuid().ToString("N") + ".zpak";
            try
            {
                var compressor = new SharpSevenZipCompressor
                    { CompressionLevel = SharpSevenZip.CompressionLevel.Ultra, PreserveDirectoryRoot = true };
                await compressor.CompressDirectoryAsync(source, archive);
                File.Move(archive, zipPath, true);
            }
            finally { File.Delete(archive); }
        }

        public static string ProbePkgFolderName(string pkgPath)
        {
            using var extractor = new SharpSevenZipExtractor(pkgPath);
            return PackageRoot(extractor);
        }

        private static string PackageRoot(SharpSevenZipExtractor extractor)
        {
            string root = null;
            foreach (var entry in extractor.ArchiveFileNames)
            {
                var parts = entry.Replace('\\', '/').TrimEnd('/').Split('/');
                if (parts.Any(p => string.IsNullOrWhiteSpace(p) || p.EndsWith('.') ||
                    p.EndsWith(' ') || p.Contains(':')) || (root != null && root != parts[0]))
                    throw new InvalidDataException(entry);
                root = parts[0];
            }
            return root ?? throw new InvalidDataException("Empty voice package.");
        }

        public static Task<CoDriverPackage> Import(string path) =>
            Import(path, AppLevelVariables.Instance.GetPath(Constants.PATH_CODRIVERS));

        public static async Task<CoDriverPackage> Import(string path, string coDriversRoot,
            string expectedId = null, Version minimumVersion = null, string installedFolder = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(coDriversRoot);
            using var extractor = new SharpSevenZipExtractor(path) { PreserveDirectoryStructure = true };
            var name = PackageRoot(extractor);
            var destination = VoiceProjects.Child(coDriversRoot, installedFolder ?? name);
            // Stage beside the catalog so discovery cannot pick up an incomplete package.
            var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(coDriversRoot))!.FullName;
            var stage = Path.Combine(parent, ".import-" + Guid.NewGuid().ToString("N"));
            var backup = stage + ".old";
            var stagedPackage = Path.Combine(stage, name);
            Directory.CreateDirectory(stage);
            try
            {
                await extractor.ExtractArchiveAsync(stage);
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(stagedPackage)) throw new InvalidDataException(name);
                var metadata = VoiceProjects.Child(stagedPackage, Constants.CODRIVER_PACKAGE_INFO_FILENAME);
                var info = File.Exists(metadata) ? await ReadMetadataAsync(metadata) : null;
                if (expectedId != null)
                {
                    if (!string.Equals(info?.id, expectedId, StringComparison.OrdinalIgnoreCase) ||
                        !Version.TryParse(info.version, out var incoming) || incoming < minimumVersion)
                        throw new InvalidDataException("The archive does not match the requested voice package.");

                    // Online downloads never get the explicit overwrite confirmation used by manual imports.
                    if (Directory.Exists(destination))
                    {
                        var currentFile = VoiceProjects.Child(destination, Constants.CODRIVER_PACKAGE_INFO_FILENAME);
                        var current = File.Exists(currentFile) ? await ReadMetadataAsync(currentFile) : null;
                        if (!string.Equals(current?.id, expectedId, StringComparison.OrdinalIgnoreCase) ||
                            (Version.TryParse(current.version, out var installed) && installed > incoming))
                            throw new InvalidDataException("This folder contains another or newer voice package.");
                    }
                }
                // A draft may contain metadata but no recordings. Never replace a working pack with it.
                if (!await Task.Run(() => HasRecording(stagedPackage, cancellationToken), cancellationToken))
                    throw new InvalidDataException("The archive contains no readable audio.");
                // Once the swap begins, finish it or roll back without observing cancellation midway.
                cancellationToken.ThrowIfCancellationRequested();
                if (Directory.Exists(destination)) Directory.Move(destination, backup);
                CoDriverPackage package;
                try
                {
                    Directory.Move(stagedPackage, destination);
                    package = await Load(destination);
                }
                catch
                {
                    if (!Directory.Exists(stagedPackage)) Directory.Move(destination, stagedPackage);
                    if (Directory.Exists(backup)) Directory.Move(backup, destination);
                    throw;
                }
                if (Directory.Exists(backup)) CleanUpDirectory(backup);
                return package;
            }
            finally { CleanUpDirectory(stage); }
        }

        private static bool HasRecording(string directory, CancellationToken token = default)
        {
            // Even with preload disabled, check that the pack has at least one usable recording.
            foreach (var file in VoiceProjects.AudioFiles(directory))
            {
                token.ThrowIfCancellationRequested();
                if (!DecodeRecording(file).IsEmpty) return true;
            }
            return false;
        }

        public static AutoResampledCachedSound DecodeRecording(string file)
        {
            try
            {
                return new AutoResampledCachedSound(file);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                _logger.Debug("Skipping unreadable recording {0} ({1}).", Path.GetFileName(file), ex.GetType().Name);
                return new AutoResampledCachedSound();
            }
        }

        private static void CleanUpDirectory(string path)
        {
            try { Directory.Delete(path, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(ex, "Could not clean up voice package folder {0}", path);
            }
        }
    }
#endregion
}
