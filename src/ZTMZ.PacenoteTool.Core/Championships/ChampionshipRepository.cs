using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Core.Championships;

/// <summary>Read-only, revision-pinned Gitee reader. Only validated documents enter the cache.</summary>
public sealed class ChampionshipRepository
{
    public const string RepositoryUrl = "https://gitee.com/ztmz/ztmz_championship";
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly HttpClient _http;
    public string CacheDirectory { get; }
    public string Revision { get; private set; } = "";
    public bool IsOffline { get; private set; }
    public DateTimeOffset? LastChecked { get; private set; }

    public ChampionshipRepository(string cacheDirectory = null, HttpClient http = null)
    {
        CacheDirectory = cacheDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZTMZClub", "championships");
        _http = http ?? SharedHttp;
    }

    public async Task<JsonObject> OpenAsync(CancellationToken token)
    {
        var previous = Revision;
        try
        {
            Revision = await LatestRevisionAsync(token);
            IsOffline = false;
            var catalog = await ReadAsync("index.json", "catalog", token);
            LastChecked = DateTimeOffset.UtcNow;
            return catalog;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException or TaskCanceledException)
        {
            Revision = previous;
            return await OpenCachedAsync(token);
        }
    }

    internal async Task<string> LatestRevisionAsync(CancellationToken token)
    {
        var bytes = await DownloadAsync(new Uri("https://gitee.com/api/v5/repos/ztmz/ztmz_championship/commits/master"), 1024 * 1024, token);
        var commit = JsonNode.Parse(bytes);
        var sha = commit?["sha"]?.GetValue<string>();
        if (sha == null || !Regex.IsMatch(sha, "^[a-fA-F0-9]{40}$")) throw new InvalidDataException("Invalid repository revision.");
        return sha;
    }

    internal async Task<Dictionary<string, string>> ChampionshipVersionsAsync(string revision, CancellationToken token)
    {
        if (!Regex.IsMatch(revision, "^[a-fA-F0-9]{40}$")) throw new InvalidDataException("Invalid revision.");
        var snapshot = new ChampionshipRepository(CacheDirectory, _http) { Revision = revision };
        var catalog = await snapshot.ReadAsync("index.json", "catalog", token);
        var uri = new Uri($"https://gitee.com/api/v5/repos/ztmz/ztmz_championship/git/trees/{revision}?recursive=1");
        var tree = JsonNode.Parse(await DownloadAsync(uri, 8 * 1024 * 1024, token));
        if (tree?["tree"] is not JsonArray entries || tree["truncated"]?.GetValue<bool>() == true)
            throw new InvalidDataException("Incomplete championship tree.");
        var folders = entries.Where(e => (string)e?["type"] == "tree")
            .ToDictionary(e => (string)e["path"], e => (string)e["sha"]);
        var versions = new Dictionary<string, string>();
        foreach (var item in catalog["championships"].AsArray())
        {
            var path = (string)item["path"];
            ValidatePath(path);
            var separator = path.LastIndexOf('/');
            if (separator < 0 || !folders.TryGetValue(path[..separator], out var hash))
                throw new InvalidDataException("Missing championship directory.");
            versions[(string)item["id"]] = hash + item.ToJsonString();
        }
        return versions;
    }

    // Promote a revision only after the selected edition/results have loaded successfully.
    public Task ConfirmSnapshotAsync(CancellationToken token) => IsOffline ? Task.CompletedTask :
        SaveAsync(Path.Combine(CacheDirectory, "latest.json"), JsonSerializer.SerializeToUtf8Bytes(new { revision = Revision, checkedAt = LastChecked }), token);

    public async Task<JsonObject> OpenCachedAsync(CancellationToken token)
    {
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(CacheDirectory, "latest.json"), token));
        var sha = saved?["revision"]?.GetValue<string>();
        if (sha == null || !Regex.IsMatch(sha, "^[a-fA-F0-9]{40}$")) throw new InvalidDataException("No valid offline snapshot.");
        Revision = sha;
        LastChecked = saved["checkedAt"]?.GetValue<DateTimeOffset>();
        IsOffline = true;
        return await ReadAsync("index.json", "catalog", token);
    }

    public Uri GetUri(string path)
    {
        ValidatePath(path);
        if (!Regex.IsMatch(Revision, "^[a-fA-F0-9]{40}$")) throw new InvalidOperationException("Open the repository first.");
        return new Uri(RepositoryUrl + "/raw/" + Revision + "/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)));
    }

    internal static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':') || path.Contains('%') || path.Contains('?') || path.Contains('#') || path.Any(char.IsControl) || path.Split('/').Any(x => x is "" or "." or ".."))
            throw new InvalidDataException("Unsafe repository path.");
    }

    public async Task<JsonObject> ReadAsync(string path, string kind, CancellationToken token)
    {
        var uri = GetUri(path);
        var file = CacheFile(path);
        if (File.Exists(file))
        {
            try { return Validate(await File.ReadAllBytesAsync(file, token), kind); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException) { if (IsOffline) throw; }
        }
        if (IsOffline) throw new IOException("This page has not been cached.");
        var data = await DownloadAsync(uri, 8 * 1024 * 1024, token);
        var document = Validate(data, kind);
        await SaveAsync(file, data, token);
        return document;
    }

    internal static JsonObject Validate(byte[] bytes, string kind)
    {
        var d = JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("Expected a JSON object.");
        if (d["schemaVersion"]?.GetValue<int>() != 1 || d["kind"]?.GetValue<string>() != kind) throw new InvalidDataException("Unsupported championship document.");
        string array = kind switch { "catalog" => "championships", "championship" => "editions", "edition" => "phases", "round" or "standings" => "divisions", "references" => "items", _ => null };
        if (array != null && d[array] is not JsonArray) throw new InvalidDataException("Missing " + array);
        if (kind is "round" or "standings")
        {
            foreach (var division in d["divisions"].AsArray())
            {
                var rows = division?[kind == "round" ? "results" : "entries"] as JsonArray ?? throw new InvalidDataException("Missing result rows.");
                foreach (var row in rows)
                {
                    if (string.IsNullOrWhiteSpace(row?["driverId"]?.GetValue<string>())) throw new InvalidDataException("Missing driver ID.");
                    foreach (var key in new[] { "rank", "points", "completedStages", "totalTimeMs", "gapMs", "totalPoints" })
                        if (row[key] != null && row[key].GetValue<long>() < 0) throw new InvalidDataException("Negative result value.");
                    if (kind == "round" && (row["stageTimesMs"] is not JsonArray times || division["stageIds"] is not JsonArray stages || times.Count != stages.Count))
                        throw new InvalidDataException("Invalid stage times.");
                    if (kind == "standings" && row["roundPoints"] is not JsonArray) throw new InvalidDataException("Missing round points.");
                    foreach (var value in (row[kind == "round" ? "stageTimesMs" : "roundPoints"] as JsonArray) ?? new JsonArray())
                        if (value != null && value.GetValue<long>() < 0) throw new InvalidDataException("Negative time or points.");
                }
            }
        }
        return d;
    }

    public async Task<byte[]> ReadAssetAsync(string path, string sha256, CancellationToken token)
    {
        var uri = GetUri(path);
        if (!Regex.IsMatch(sha256 ?? "", "^[a-fA-F0-9]{64}$")) throw new InvalidDataException("Missing asset checksum.");
        var file = CacheFile(path);
        byte[] data = File.Exists(file) ? await File.ReadAllBytesAsync(file, token) : null;
        bool Valid(byte[] b) => b != null && Convert.ToHexString(SHA256.HashData(b)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
        if (Valid(data)) return data;
        if (IsOffline) throw new IOException("Artwork is not cached.");
        data = await DownloadAsync(uri, 12 * 1024 * 1024, token);
        if (!Valid(data)) throw new InvalidDataException("Asset checksum mismatch.");
        await SaveAsync(file, data, token);
        return data;
    }

    private string CacheFile(string path) => Path.Combine(CacheDirectory, Revision, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))));
    private async Task<byte[]> DownloadAsync(Uri uri, int maximum, CancellationToken token)
    {
        // ResponseHeadersRead ends HttpClient's timeout when the headers arrive.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_http.Timeout);
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maximum) throw new InvalidDataException("Document is too large.");
        using var input = await response.Content.ReadAsStreamAsync(deadline.Token);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await input.ReadAsync(buffer, deadline.Token)) > 0)
        {
            if (output.Length + read > maximum) throw new InvalidDataException("Document is too large.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
    private static async Task SaveAsync(string path, byte[] data, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { await File.WriteAllBytesAsync(temp, data, token); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
