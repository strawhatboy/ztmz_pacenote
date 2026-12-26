#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base;

// Keep the save destination fixed while a script is open. A different host
// can change the shared profile selection while this editor has unsaved work.
public sealed class PacenoteScriptFile
{
    internal PacenoteScriptFile(string source, string target, string? profile, byte[]? revision = null)
    {
        SourcePath = source;
        SavePath = target;
        Profile = profile;
        Revision = revision;
    }

    public string SourcePath { get; }
    public string SavePath { get; }
    public string? Profile { get; }
    internal byte[]? Revision { get; }
}

public sealed partial class PacenoteProfiles
{
    // A selected profile replaces the implicit personal layer. Missing stages
    // always fall back to the shipped files, never to another driver's edits.
    internal string? FindStage(string profile, string game, string track, bool useSelection)
    {
        if (useSelection)
            profile = Selected ?? (string.IsNullOrWhiteSpace(profile) ||
                profile.Equals(Constants.DEFAULT_PROFILE, Comparison) ? Personal : profile);
        try
        {
            // Apply the game's normal track-name substitutions without rewriting
            // punctuation in user-created profile names.
            var packaged = Path.Combine(_root, Constants.DEFAULT_PROFILE);
            var original = Path.GetFullPath(paths.GetPath(
                Path.Combine(Constants.PATH_PROFILES, Constants.DEFAULT_PROFILE, game, track + ".pacenote")));
            if (!Under(original, packaged)) return null;
            var path = string.Equals(profile, Constants.DEFAULT_PROFILE, Comparison)
                ? original : Path.Combine(Folder(profile), Path.GetRelativePath(packaged, original));
            if (!File.Exists(path)) return null;
            CheckProfilePath(path);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // An inaccessible override must not take the packaged stage out of play.
            return null;
        }
    }

    public PacenoteScriptFile Open(string path) => Resolve(path, Active, open: true);

    public PacenoteScriptFile? Equivalent(PacenoteScriptFile? current, string profile)
    {
        if (current?.Profile == null) return null;
        var relative = Path.GetRelativePath(Folder(current.Profile), current.SavePath);
        var packaged = Path.Combine(_root, Constants.DEFAULT_PROFILE, relative);
        var file = Resolve(packaged, profile, open: true);
        return File.Exists(file.SourcePath) ? file : null;
    }

    public async Task<PacenoteScriptFile?> ActivateAsync(string name, PacenoteScriptFile? current,
        Func<Task<string>> getContent, Func<string, Task> setContent)
    {
        var replacement = Equivalent(current, name);
        if (replacement == null)
        {
            Select(name);
            return null;
        }

        var content = await File.ReadAllTextAsync(replacement.SourcePath);
        var previous = await getContent();
        try
        {
            await setContent(content);
            Select(name);
        }
        catch
        {
            await setContent(previous);
            throw;
        }
        return replacement;
    }

    public string DisplayName(PacenoteScriptFile file)
    {
        if (file.Profile == null) return Path.GetFileName(file.SourcePath);
        var relative = Path.GetRelativePath(_root, file.SavePath);
        return string.Format(I18NLoader.Instance["scriptEditor.personalCopy"], relative);
    }

    private PacenoteScriptFile Resolve(string path, string profile, bool open)
    {
        path = Path.GetFullPath(path);
        if (!Under(path, _root)) return new(path, path, null);
        CheckProfilePath(path);
        var relative = Path.GetRelativePath(_root, path);
        var parts = relative.Split(Path.DirectorySeparatorChar);
        if (parts.Length < (open ? 2 : 3) || !path.EndsWith(".pacenote", StringComparison.OrdinalIgnoreCase) ||
            !parts.All(ValidPart))
            throw UnsafePath();

        if (!parts[0].Equals(Constants.DEFAULT_PROFILE, Comparison))
            return new(path, path, ValidName(parts[0]) ? parts[0] : null, open ? Revision(path) : null);

        var target = Path.Combine(Folder(profile), relative[(parts[0].Length + 1)..]);
        CheckProfilePath(target);
        return open && File.Exists(target)
            ? new(target, target, profile, Revision(target))
            : new(path, target, profile);
    }

    private static byte[] Revision(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    private static IOException Changed(string path) =>
        new(string.Format(I18NLoader.Instance["scriptEditor.profileChanged"], path));

    // Save As also goes through Resolve. Never reinterpret a request to save a
    // bundled file as permission to replace a profile copy that was not opened.
    public Task<PacenoteScriptFile> SaveAsync(string path, string content) =>
        SaveAsync(Resolve(path, Active, open: false), content);

    public async Task<PacenoteScriptFile> SaveAsync(PacenoteScriptFile file, string content)
    {
        if (!Under(file.SavePath, _root))
        {
            await File.WriteAllTextAsync(file.SavePath, content);
            return file;
        }

        var redirected = !string.Equals(file.SourcePath, file.SavePath, Comparison);
        CheckProfilePath(file.SourcePath);
        if (redirected) CheckProfilePath(file.SavePath);
        var directory = Path.GetDirectoryName(file.SavePath)!;
        if (redirected)
        {
            if (file.Profile != Personal && !Directory.Exists(Folder(file.Profile!))) throw Changed(file.SavePath);
            Directory.CreateDirectory(directory);
        }

        // Publish only complete scripts. A concurrent first save wins without
        // clobbering the other editor's copy, including across application hosts.
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        var bytes = ScriptEncoding.GetBytes(content);
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await stream.WriteAsync(bytes);
            CheckProfilePath(file.SavePath);
            // VS Code and either desktop host may edit the same profile at once.
            // Compare bytes, including for same-size edits with identical timestamps.
            if (file.Revision != null &&
                (!File.Exists(file.SavePath) || !file.Revision.SequenceEqual(Revision(file.SavePath))))
                throw Changed(file.SavePath);
            File.Move(temporary, file.SavePath, overwrite: !redirected);
        }
        catch (IOException error) when (redirected && File.Exists(file.SavePath))
        {
            throw new IOException(string.Format(I18NLoader.Instance["scriptEditor.personalConflict"], file.SavePath), error);
        }
        finally
        {
            File.Delete(temporary);
        }
        return new(file.SavePath, file.SavePath, file.Profile, SHA256.HashData(bytes));
    }
}
