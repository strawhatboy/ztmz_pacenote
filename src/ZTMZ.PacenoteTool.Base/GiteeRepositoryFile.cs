#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ZTMZ.PacenoteTool.Base;

/// <summary>Maps an official raw file to the same path and revision on Gitee's contents API.</summary>
internal sealed record GiteeRepositoryFile(Uri ContentsUri, string Path)
{
    internal static GiteeRepositoryFile? FromRawUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            uri.Host != "gitee.com" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return null;

        var parts = uri.AbsolutePath.Split('/');
        if (parts.Length < 6 || parts[1] != "ztmz" || parts[3] != "raw") return null;
        var repo = parts[2];
        var revision = parts[4];
        if (revision != "master" && !(repo == "ztmz_championship" &&
            revision.Length == 40 && revision.All(Uri.IsHexDigit))) return null;

        var segments = parts.Skip(5).Select(Uri.UnescapeDataString).ToArray();
        if (segments.Any(s => s is "" or "." or ".." || s.IndexOfAny(['/', '\\', '%', '?', '#']) >= 0 || s.Any(char.IsControl)))
            return null;
        var path = string.Join('/', segments);
        var allowed = repo switch
        {
            "ztmz_audio_pkgs" or "game-mods" or "fonts" => path == "repo.json",
            "ztmz_pacenote" => path is "autoupdate.json" or "autoupdate_beta.json" ||
                (path.StartsWith("src/ZTMZ.PacenoteTool.WpfGUI/更新记录", StringComparison.Ordinal) &&
                 path.EndsWith(".txt", StringComparison.Ordinal)),
            "avalonia_release" or "ztmz_championship" => true,
            _ => false
        };
        if (!allowed) return null;
        var escaped = string.Join('/', segments.Select(Uri.EscapeDataString));
        return new(new Uri($"https://gitee.com/api/v5/repos/ztmz/{repo}/contents/{escaped}?ref={revision}"), path);
    }

    internal byte[] Decode(byte[] response, int maximum)
    {
        using var document = JsonDocument.Parse(response);
        var file = document.RootElement;
        if (file.ValueKind != JsonValueKind.Object ||
            !file.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String || !path.ValueEquals(Path) ||
            !file.TryGetProperty("encoding", out var encoding) || encoding.ValueKind != JsonValueKind.String || !encoding.ValueEquals("base64") ||
            !file.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String ||
            !content.TryGetBytesFromBase64(out var bytes) || bytes.Length > maximum)
            throw new InvalidDataException("Invalid Gitee repository file response.");
        return bytes;
    }
}
