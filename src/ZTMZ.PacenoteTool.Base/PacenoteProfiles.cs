#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ZTMZ.PacenoteTool.Base;

// A profile is a sparse set of stage scripts, shared with the VS Code extension.
// Selecting one does not change legacy indices for recordings or co-driver audio.
public sealed partial class PacenoteProfiles(IApplicationPaths paths)
{
    public const string Personal = "personal";
    public const string ManagedMarker = ".ztmz-profile";
    private const string SelectionFile = "active-profile.json";
    private readonly string _root = Path.GetFullPath(paths.GetPath(Constants.PATH_PROFILES));
    private static StringComparison Comparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public string? Selected
    {
        get
        {
            var file = Path.Combine(_root, SelectionFile);
            try
            {
                if (!File.Exists(file)) return null;
                CheckProfilePath(file);
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > 4096) return null;
                using var json = JsonDocument.Parse(stream);
                if (json.RootElement.ValueKind != JsonValueKind.Object ||
                    !json.RootElement.TryGetProperty("name", out var value) ||
                    value.ValueKind != JsonValueKind.String) return null;
                var name = value.GetString();
                if (!ValidName(name)) return null;
                // Personal is created lazily. Other folders can disappear while
                // another editor is still running with the previous selection.
                return name == Personal || Directory.Exists(Folder(name!)) ? name : null;
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    public string Active => Selected ?? Personal;

    public string Folder(string name)
    {
        if (!ValidName(name)) throw ProfileError("invalid");
        var folder = Path.Combine(_root, name);
        CheckProfilePath(folder);
        return folder;
    }

    public IReadOnlyList<string> Names()
    {
        var names = new List<string> { Personal };
        CheckLink(_root);
        if (!Directory.Exists(_root)) return names;
        names.AddRange(Directory.EnumerateDirectories(_root)
            .Where(dir => !File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
            .Select(dir => Path.GetFileName(dir))
            .Where(name => ValidName(name) && !name.Equals(Personal, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        return names;
    }

    public void Select(string name) => WriteSelection(name, overwrite: true);

    // Resolve the older integer selection once on desktop startup. Other hosts
    // cannot reconstruct the native directory order reliably. Never replace a
    // choice another application has made, even during a simultaneous launch.
    public void RestoreLegacySelection(string name)
    {
        if (!ValidName(name) || name == Personal || File.Exists(Path.Combine(_root, SelectionFile))) return;
        try
        {
            var folder = Folder(name);
            if (Directory.Exists(folder) && !File.Exists(Path.Combine(folder, ManagedMarker)))
                WriteSelection(name, overwrite: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(error,
                "Could not migrate script profile selection. Playback will still use the configured profile.");
        }
    }

    private void WriteSelection(string name, bool overwrite)
    {
        var folder = Folder(name);
        if (!Directory.Exists(folder) && name != Personal) throw ProfileError("invalid");
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, SelectionFile);
        CheckProfilePath(file);
        var temporary = Path.Combine(_root, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var json = new Utf8JsonWriter(stream))
            {
                json.WriteStartObject();
                json.WriteString("name", name);
                json.WriteEndObject();
            }
            File.Move(temporary, file, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public void Create(string name)
    {
        EnsureNew(name);
        var folder = Folder(name);
        Directory.CreateDirectory(folder);
        MarkManaged(folder);
    }

    private void EnsureNew(string name)
    {
        if (!ValidName(name)) throw ProfileError("invalid");
        CheckLink(_root);
        if (name.Equals(Personal, StringComparison.OrdinalIgnoreCase) ||
            (Directory.Exists(_root) && Directory.EnumerateFileSystemEntries(_root)
                .Any(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase))))
            throw ProfileError("conflict");
    }

    private void MarkManaged(string directory)
    {
        CheckProfilePath(directory);
        using var marker = new FileStream(Path.Combine(directory, ManagedMarker), FileMode.CreateNew, FileAccess.Write);
    }

    public static bool ValidName(string? name) =>
        name is { Length: <= 64 } && ValidPart(name) &&
        !name.Equals(Constants.DEFAULT_PROFILE, StringComparison.OrdinalIgnoreCase) &&
        !name.Equals(SelectionFile, StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith(".ztmz-", StringComparison.OrdinalIgnoreCase) &&
        (name == Personal || !name.Equals(Personal, StringComparison.OrdinalIgnoreCase));

    internal static bool ValidPart(string part)
    {
        if (string.IsNullOrWhiteSpace(part) || part.Length > 255 || part != part.Trim() || part.EndsWith('.') ||
            part.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 || part.Any(char.IsControl))
            return false;
        var device = part.Split('.')[0].TrimEnd().ToUpperInvariant();
        return device is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(device.Length == 4 && device[..3] is "COM" or "LPT" && "123456789¹²³".Contains(device[3]));
    }

    private static IOException ProfileError(string suffix) =>
        new(I18NLoader.Instance["scriptEditor.profiles." + suffix]);

    private static bool Under(string path, string directory) =>
        path.StartsWith(directory + Path.DirectorySeparatorChar, Comparison);

    private void CheckProfilePath(string path)
    {
        path = Path.GetFullPath(path);
        if (!Under(path, _root)) throw UnsafePath();
        var current = _root;
        CheckLink(current);
        foreach (var part in Path.GetRelativePath(_root, path).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            CheckLink(current);
        }
    }

    private static void CheckLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw UnsafePath();
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static IOException UnsafePath() => new(I18NLoader.Instance["scriptEditor.unsafeProfilePath"]);
}
