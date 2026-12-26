#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base;

// The same sparse UTF-8 interchange format is used by the VS Code extension.
// A package contains only stage paths and script contents, never machine paths or settings.
public sealed partial class PacenoteProfiles
{
    private const int MaxStages = 2048;
    private const int MaxStageBytes = 4 * 1024 * 1024;
    private const int MaxPackageBytes = 32 * 1024 * 1024;
    private static readonly UTF8Encoding ScriptEncoding = new(false, true);

    public string SuggestImportName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var existing = Names().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!ValidName(name)) return "";
        if (!existing.Contains(name)) return name;
        for (var n = 2; ; n++)
        {
            var candidate = $"{name} ({n})";
            if (candidate.Length > 64) return "";
            if (!existing.Contains(candidate)) return candidate;
        }
    }

    private static void CheckStage(string path, string text, HashSet<string> seen)
    {
        var parts = path.Split('/');
        if (parts.Length < 2 || parts.Length > 32 || parts.Any(part => !ValidPart(part)) ||
            !path.EndsWith(".pacenote", StringComparison.OrdinalIgnoreCase) ||
            !seen.Add(path) || seen.Count > MaxStages || ScriptEncoding.GetByteCount(text) > MaxStageBytes)
            throw ProfileError("invalidFile");
    }

    private static async Task<byte[]> ReadLimitedAsync(string file, int maximum)
    {
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
        if (input.Length > maximum) throw ProfileError("invalidFile");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes);
        return bytes;
    }

    private static IEnumerable<string> FindScripts(string folder, int depth = 0)
    {
        if (depth >= 32) throw ProfileError("invalidFile");
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal))
        {
            CheckLink(entry);
            if (Directory.Exists(entry))
            {
                foreach (var file in FindScripts(entry, depth + 1)) yield return file;
            }
            // A loose legacy file directly under the profile has no game.
            // It cannot be played back or mapped to an imported stage.
            else if (depth > 0 && entry.EndsWith(".pacenote", StringComparison.OrdinalIgnoreCase))
                yield return entry;
        }
    }

    public async Task ExportAsync(string name, string fileName)
    {
        var folder = Folder(name);
        CheckProfilePath(folder);
        if (!Directory.Exists(folder)) throw ProfileError("empty");
        if (!fileName.EndsWith(".ztmzprofile", StringComparison.OrdinalIgnoreCase)) throw ProfileError("invalidFile");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("name", name);
            writer.WriteStartArray("stages");
            foreach (var file in FindScripts(folder))
            {
                var path = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');
                string content;
                try { content = ScriptEncoding.GetString(await ReadLimitedAsync(file, MaxStageBytes)); }
                catch (DecoderFallbackException) { throw ProfileError("invalidFile"); }
                CheckStage(path, content, seen);
                writer.WriteStartObject();
                writer.WriteString("path", path);
                writer.WriteString("content", content);
                writer.WriteEndObject();
                if (writer.BytesCommitted + writer.BytesPending > MaxPackageBytes) throw ProfileError("invalidFile");
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        if (seen.Count == 0) throw ProfileError("empty");
        if (bytes.Length > MaxPackageBytes) throw ProfileError("invalidFile");
        // Only publish a complete package, even when replacing a previously exported one.
        var output = Path.GetFullPath(fileName);
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".ztmz-export-{Guid.NewGuid():N}");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes.ToArray());
            File.Move(temp, output, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static string ReadString(JsonElement item, string field)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(field, out var value) ||
            value.ValueKind != JsonValueKind.String) throw ProfileError("invalidFile");
        return value.GetString()!;
    }

    public async Task<string> ImportAsync(string fileName, string? newName = null)
    {
        var data = await ReadLimitedAsync(fileName, MaxPackageBytes);
        var entries = new List<(string Path, string Content)>();
        string name;
        try
        {
            using var document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            var original = ReadString(root, "name");
            if (!ValidName(original) || !root.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1 ||
                !root.TryGetProperty("stages", out var stages) || stages.ValueKind != JsonValueKind.Array ||
                stages.GetArrayLength() is 0 or > MaxStages) throw ProfileError("invalidFile");
            name = newName ?? original;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var stage in stages.EnumerateArray())
            {
                var path = ReadString(stage, "path");
                var content = ReadString(stage, "content");
                CheckStage(path, content, seen);
                entries.Add((path, content));
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or EncoderFallbackException)
        {
            throw ProfileError("invalidFile");
        }

        EnsureNew(name);
        var destination = Folder(name);
        CheckProfilePath(destination);
        Directory.CreateDirectory(_root);
        var staging = Path.Combine(_root, $".ztmz-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            MarkManaged(staging);
            foreach (var (relative, text) in entries)
            {
                var path = Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
                await stream.WriteAsync(ScriptEncoding.GetBytes(text));
            }
            Directory.Move(staging, destination);
            return name;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }
}
