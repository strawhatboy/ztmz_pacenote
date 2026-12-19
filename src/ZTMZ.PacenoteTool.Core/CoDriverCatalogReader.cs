#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Core;

internal static class CoDriverCatalogReader
{
    private const int MaxBytes = 1024 * 1024;
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly Uri ContentsApi = new("https://gitee.com/api/v5/repos/ztmz/ztmz_audio_pkgs/contents/repo.json?ref=master");

    internal static async Task<List<CoDriverPackageUpdateDefinition>> FetchAsync(
        HttpClient client, string cachePath, CancellationToken token)
    {
        byte[] bytes;
        try
        {
            bytes = await RepositoryHttpReader.GetBytesAsync(client, new Uri(Config.DefaultAudioPackageUrl), MaxBytes, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested && RepositoryHttpReader.IsTransient(ex))
        {
            // Gitee redirects raw files to a different host. The contents API serves the same file inline.
            Logger.Info(ex, "Raw voice catalog unavailable. Trying the Gitee contents API.");
            var response = await RepositoryHttpReader.GetBytesAsync(client, ContentsApi, MaxBytes * 2, token);
            using var document = JsonDocument.Parse(response);
            var file = document.RootElement;
            if (file.ValueKind != JsonValueKind.Object ||
                !file.TryGetProperty("path", out var path) || !path.ValueEquals("repo.json") ||
                !file.TryGetProperty("encoding", out var encoding) || !encoding.ValueEquals("base64") ||
                !file.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String ||
                !content.TryGetBytesFromBase64(out var decoded) || decoded.Length > MaxBytes)
                throw new InvalidDataException("Invalid Gitee voice catalog response.");
            bytes = decoded;
        }

        var entries = Parse(bytes);
        token.ThrowIfCancellationRequested();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            var temp = cachePath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, token);
                File.Move(temp, cachePath, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(error, "Could not cache the voice catalog.");
        }
        return entries;
    }

    internal static async Task<List<CoDriverPackageUpdateDefinition>?> ReadCacheAsync(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxBytes) return null;
            return Parse(await File.ReadAllBytesAsync(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Logger.Warn(error, "Ignoring unreadable voice catalog cache.");
            return null;
        }
    }

    private static List<CoDriverPackageUpdateDefinition> Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(System.Text.Encoding.UTF8.Preamble)) bytes = bytes[3..];
        var entries = JsonSerializer.Deserialize(bytes, CoDriverCatalogJsonContext.Default.ListCoDriverPackageUpdateDefinition);
        if (entries is not { Count: > 0 }) throw new InvalidDataException("Empty voice catalog.");
        foreach (var entry in entries)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.id) || !Version.TryParse(entry.version, out _) ||
                !Uri.TryCreate(entry.url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("Invalid voice catalog entry.");
        }
        return entries;
    }
}
