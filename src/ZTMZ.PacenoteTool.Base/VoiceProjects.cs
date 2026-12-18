#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base.Script;

namespace ZTMZ.PacenoteTool.Base;

public sealed record VoiceTake(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

public sealed record VoiceCue(int Id, string Token, string Label, int Level, string[] Aliases)
{
    public List<VoiceTake> Takes { get; } = [];
    public string Complexity => Level is >= 0 and <= 2
        ? I18NLoader.Instance["integrityLevel." + new[] { "simple", "normal", "complex" }[Level]] : "—";
    public string Count => Takes.Count == 0 ? I18NLoader.Instance["studio.drop"] : Takes.Count.ToString();
    public bool Matches(string query, int filter, bool missing) =>
        (filter <= 0 || Level == filter - 1) && (!missing || Takes.Count == 0) &&
        (Label.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
         Aliases.Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase)));
}

public sealed class VoiceProjects(IApplicationPaths paths)
{
    public const string Folder = "codriver_projects";
    private readonly string _root = Path.GetFullPath(paths.GetPath(Folder));
    private static StringComparison Comparison => OperatingSystem.IsWindows() ?
        StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool IsProject(string? path) => !string.IsNullOrWhiteSpace(path) &&
        string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))), Folder, Comparison);

    public IEnumerable<string> Directories() => !Directory.Exists(_root) ? [] :
        Directory.EnumerateDirectories(_root).Where(dir => !IsLink(dir) && File.Exists(Metadata(dir)));

    private static string Metadata(string dir) => Path.Combine(dir, Constants.CODRIVER_PACKAGE_INFO_FILENAME);
    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    private static string Text(string key) => I18NLoader.Instance["studio." + key];

    public static CoDriverPackageInfo Read(string dir)
    {
        var info = JsonSerializer.Deserialize(File.ReadAllText(Metadata(dir)), PackageJsonContext.Default.CoDriverPackageInfo)
            ?? throw new InvalidDataException(Metadata(dir));
        info.Path = dir;
        return info;
    }

    private static void CheckChild(string root, string dir)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(dir)), root, Comparison) ||
            IsLink(root) || IsLink(dir)) throw new InvalidDataException(dir);
    }

    internal static string Child(string dir, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.') ||
            name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 || name.Any(char.IsControl))
            throw new InvalidDataException(Text("invalidName"));
        var path = Path.Combine(dir, name);
        if ((Directory.Exists(path) || File.Exists(path)) && IsLink(path)) throw new InvalidDataException(path);
        return path;
    }

    public static void Validate(CoDriverPackageInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.name) || string.IsNullOrWhiteSpace(info.language))
            throw new InvalidDataException(Text("required"));
        if (!Version.TryParse(info.version, out _)) throw new InvalidDataException(Text("invalidVersion"));
        if (!string.IsNullOrWhiteSpace(info.homepage) &&
            (!Uri.TryCreate(info.homepage, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
            throw new InvalidDataException(Text("invalidUrl"));
    }

    public VoiceProject Create(CoDriverPackageInfo info, string? copyFrom = null)
    {
        Validate(info);
        Directory.CreateDirectory(_root);
        if (IsLink(_root)) throw new InvalidDataException(_root);
        info.id = Guid.NewGuid().ToString();
        var target = Child(_root, info.name);
        if (Directory.Exists(target)) throw new IOException(Text("duplicate"));
        // Publish only a complete project. Staging is outside the discovery directory.
        var stage = paths.GetPath(".voice-" + info.id);
        Directory.CreateDirectory(stage);
        try
        {
            if (copyFrom != null)
            {
                foreach (var source in AudioFiles(copyFrom))
                {
                    var relative = Path.GetRelativePath(copyFrom, source);
                    var destination = Path.Combine(stage, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(source, destination);
                }
            }
            info.Path = stage;
            var project = new VoiceProject(info);
            project.Save(info);
            Directory.Move(stage, target);
            info.Path = target;
            return Open(target);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }

    public VoiceProject ConvertInstalled(string dir)
    {
        CheckChild(Path.GetFullPath(paths.GetPath(Constants.PATH_CODRIVERS)), dir);
        if (string.Equals(Path.GetFileName(dir), "default", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Text("defaultPack"));
        var info = Read(dir);
        if (string.IsNullOrWhiteSpace(info.id)) throw new InvalidDataException(Metadata(dir));
        Directory.CreateDirectory(_root);
        if (IsLink(_root)) throw new InvalidDataException(_root);
        var target = Child(_root, Path.GetFileName(dir));
        if (Directory.Exists(target)) throw new IOException(Text("duplicate"));
        Directory.Move(dir, target);
        try { return Open(target); }
        catch { Directory.Move(target, dir); throw; }
    }

    public VoiceProject Open(string dir)
    {
        CheckChild(_root, dir);
        return new VoiceProject(Read(dir));
    }

    internal static bool Supported(string path) => Constants.SupportedAudioTypes.Any(pattern =>
        string.Equals(Path.GetExtension(pattern), Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    internal static string AudioToken(string root, string file) =>
        Path.GetDirectoryName(file) == Path.TrimEndingDirectorySeparator(root)
            ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(Path.GetDirectoryName(file)!);

    internal static IEnumerable<string> AudioFiles(string root) =>
        Directory.EnumerateDirectories(root).Where(d => !IsLink(d)).Prepend(root)
            .SelectMany(d => Directory.EnumerateFiles(d)).Where(f => Supported(f) && !IsLink(f));
}

public sealed class VoiceProject
{
    public CoDriverPackageInfo Info { get; private set; }
    public IReadOnlyList<VoiceCue> Cues { get; }
    private string Root => Info.Path;
    private static string Text(string key) => I18NLoader.Instance["studio." + key];

    internal VoiceProject(CoDriverPackageInfo info)
    {
        Info = info;
        var data = Script.ScriptResource.Instance;
        Cues = data.Pacenotes.Where(note => data.FilenameDict.TryGetValue(note.id, out var names) && names.Count > 0)
            .Select(note =>
            {
                var names = data.FilenameDict[note.id];
                return new VoiceCue(note.id, names[0],
                    data.ResolvePacenoteDisplayName(names[0], I18NLoader.Instance.CurrentCultureName),
                    note.complexity, names.ToArray());
            }).ToArray();
        Refresh();
    }

    public void Refresh()
    {
        var files = VoiceProjects.AudioFiles(Root).ToLookup(f => VoiceProjects.AudioToken(Root, f));
        foreach (var cue in Cues)
        {
            cue.Takes.Clear();
            cue.Takes.AddRange(cue.Aliases.SelectMany(alias => files[alias]).Distinct().Order().Select(f => new VoiceTake(f)));
        }
        Info.UpdateCoverage(Cues.Where(cue => cue.Takes.Count > 0).Select(cue => cue.Id));
    }

    public void Save(CoDriverPackageInfo edited)
    {
        VoiceProjects.Validate(edited);
        SaveMetadata(edited);
    }

    private void SaveMetadata(CoDriverPackageInfo edited)
    {
        edited.id = Info.id;
        edited.Path = Root;
        edited.integrity_simple = Info.integrity_simple;
        edited.integrity_normal = Info.integrity_normal;
        edited.integrity_complex = Info.integrity_complex;
        var path = VoiceProjects.Child(Root, Constants.CODRIVER_PACKAGE_INFO_FILENAME);
        var json = JsonSerializer.SerializeToNode(edited, PackageJsonContext.Default.CoDriverPackageInfo)!.AsObject();
        if (File.Exists(path))
        {
            var old = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
                { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })!.AsObject();
            var known = json.Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in old)
                if (!known.Contains(pair.Key)) json[pair.Key] = pair.Value?.DeepClone();
        }
        var tmp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, json.ToJsonString(PackageJsonContext.Default.Options));
            File.Move(tmp, path, true);
            Info = edited;
        }
        finally { File.Delete(tmp); }
    }

    public (List<(VoiceCue Cue, string File)> Matches, List<string> Skipped) Match(IEnumerable<string> files)
    {
        var matches = new List<(VoiceCue, string)>();
        var skipped = new List<string>();
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var candidates = Cues.Where(c => c.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                string.Equals(c.Label, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length == 1 && VoiceProjects.Supported(file)) matches.Add((candidates[0], file));
            else skipped.Add(Path.GetFileName(file));
        }
        return (matches, skipped);
    }

    public void Add(IEnumerable<(VoiceCue Cue, string File)> files, VoiceTake? replace = null)
    {
        var inputs = files.ToArray();
        if (replace != null && (inputs.Length != 1 || !inputs[0].Cue.Takes.Contains(replace)))
            throw new InvalidOperationException();
        var created = new List<string>();
        try
        {
            foreach (var (cue, file) in inputs)
            {
                if (!Cues.Contains(cue) || !VoiceProjects.Supported(file) || new AutoResampledCachedSound(file).IsEmpty)
                    throw new InvalidDataException(Text("invalidAudio") + " " + Path.GetFileName(file));
                var dir = VoiceProjects.Child(Root, cue.Token);
                Directory.CreateDirectory(dir);
                var stem = Path.GetFileNameWithoutExtension(file);
                var ext = Path.GetExtension(file).ToLowerInvariant();
                var destination = VoiceProjects.Child(dir, stem + ext);
                for (var index = 2; File.Exists(destination); index++)
                    destination = VoiceProjects.Child(dir, $"{stem} ({index}){ext}");
                using var input = File.OpenRead(file);
                using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                created.Add(destination);
                input.CopyTo(output);
            }
            CommitTakes(replace);
        }
        catch
        {
            foreach (var file in created) File.Delete(file);
            Refresh();
            throw;
        }
    }

    private void CommitTakes(VoiceTake? take)
    {
        if (take == null)
        {
            Sync();
            return;
        }
        if (!Cues.Any(c => c.Takes.Contains(take))) throw new InvalidOperationException();
        var parent = Path.GetDirectoryName(take.Path)!;
        if (parent != Root && VoiceProjects.Child(Root, Path.GetFileName(parent)) != parent)
            throw new InvalidDataException(parent);
        // Keep the old recording recoverable until info.json has been committed.
        var original = VoiceProjects.Child(parent, take.Name);
        var backup = Path.Combine(parent, $".{Guid.NewGuid():N}.bak");
        File.Move(original, backup);
        try { Sync(); }
        catch
        {
            File.Move(backup, original);
            Refresh();
            throw;
        }
        try { File.Delete(backup); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Could not remove old take {0}", backup);
        }
    }

    public void Remove(VoiceTake take) => CommitTakes(take);

    public void Sync()
    {
        Refresh();
        SaveMetadata(Info);
    }

    public async Task ExportAsync(string destination)
    {
        var relative = Path.GetRelativePath(Root, destination);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException(Text("outside"));
        Sync();
        // Export only metadata and supported audio, never unrelated project files.
        var stage = Directory.CreateTempSubdirectory("ztmz-voice-");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(stage.FullName, Path.GetFileName(Root))).FullName;
            foreach (var file in VoiceProjects.AudioFiles(Root).Append(Path.Combine(Root, "info.json")))
            {
                var target = Path.Combine(dir, Path.GetRelativePath(Root, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            await new CoDriverPackage { Info = new CoDriverPackageInfo { Path = dir } }.Export(destination);
        }
        finally
        {
            stage.Delete(true);
        }
    }
}
