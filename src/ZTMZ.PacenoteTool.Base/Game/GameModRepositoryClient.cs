#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base.Game;

public sealed record GameModCatalogLoadResult(
    IReadOnlyList<GameModDefinition> Mods,
    bool IsCached,
    string? Error = null);

public sealed partial class GameModRepositoryClient
{
    private const int MaximumCatalogBytes = 1024 * 1024;
    public static Uri DefaultRepositoryUri { get; } = new("https://gitee.com/ztmz/game-mods/raw/master/repo.json");
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(GameModRepositoryDto))]
    [JsonSerializable(typeof(List<GameResourceDto>))]
    private partial class CatalogJsonContext : JsonSerializerContext { }
    private readonly string _cacheRoot;

    public GameModRepositoryClient(string? cacheRoot = null)
    {
        _cacheRoot = cacheRoot ?? AppLevelVariables.Instance.GetPath(Path.Combine("cache", "game-mods"));
    }

    public async Task<GameModCatalogLoadResult> LoadAsync(
        Uri repositoryUri,
        string gameId,
        CancellationToken cancellationToken)
    {
        var (mods, cached, error) = await LoadCatalogAsync(repositoryUri, gameId,
            json => Parse(json, gameId), cancellationToken);
        return new(mods ?? [], cached, error);
    }

    public async Task<IReadOnlyList<GameResourceLink>> LoadResourcesAsync(
        IGameWithResourceLinks game, CancellationToken cancellationToken = default)
    {
        if (game.ResourceCatalogGameId is not { } gameId)
            return game.ResourceLinks;
        var (links, _, _) = await LoadCatalogAsync(DefaultRepositoryUri, gameId,
            json => ParseResources(json, gameId, game.ResourceLinks), cancellationToken);
        return links ?? game.ResourceLinks;
    }

    private async Task<(T? Data, bool Cached, string? Error)> LoadCatalogAsync<T>(
        Uri repositoryUri, string gameId, Func<byte[], T> parse, CancellationToken cancellationToken) where T : class
    {
        ArgumentNullException.ThrowIfNull(repositoryUri);
        ValidateIdentifier(gameId, nameof(gameId));
        var cachePath = Path.Combine(_cacheRoot, gameId + ".json");

        try
        {
            if (!repositoryUri.IsAbsoluteUri || repositoryUri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The Mod repository must use HTTPS.");

            var json = await RepositoryHttpReader.GetBytesAsync(HttpClient, repositoryUri, MaximumCatalogBytes, cancellationToken);
            var data = parse(json);
            try
            {
                Directory.CreateDirectory(_cacheRoot);
                var temporaryCachePath = cachePath + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporaryCachePath, json, cancellationToken);
                    File.Move(temporaryCachePath, cachePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporaryCachePath))
                        File.Delete(temporaryCachePath);
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A valid online catalog remains usable even if the offline cache cannot be updated.
            }
            return (data, false, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            try
            {
                if (File.Exists(cachePath))
                {
                    return (
                        parse(await File.ReadAllBytesAsync(cachePath, cancellationToken)),
                        true,
                        exception.Message);
                }
            }
            catch (Exception cacheException) when (cacheException is not OperationCanceledException)
            {
                return (null, false, $"{exception.Message} {cacheException.Message}");
            }
            return (null, false, exception.Message);
        }
    }

    private static GameDto? FindGame(byte[] json, string gameId)
    {
        var repository = JsonSerializer.Deserialize(json, CatalogJsonContext.Default.GameModRepositoryDto)
                         ?? throw new InvalidDataException("The Mod repository is empty.");
        if (repository.SchemaVersion != 1)
            throw new InvalidDataException($"Unsupported Mod repository schema: {repository.SchemaVersion}.");

        return repository.Games.SingleOrDefault(candidate =>
            string.Equals(candidate.Id, gameId, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<GameResourceLink> ParseResources(byte[] json, string gameId,
        IReadOnlyList<GameResourceLink> defaults)
    {
        var resources = FindGame(json, gameId)?.Resources;
        if (resources is null || resources.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return defaults;

        var links = new List<GameResourceLink>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources.Value.Deserialize(CatalogJsonContext.Default.ListGameResourceDto)!)
        {
            ValidateIdentifier(resource.Id, "Resource id");
            if (!ids.Add(resource.Id) || !Uri.TryCreate(resource.Url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
                throw new InvalidDataException($"Invalid resource link: {resource.Id}.");

            var existing = defaults.FirstOrDefault(link => string.Equals(link.Id, resource.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is null && resource.Names.Count == 0)
                continue; // A newer plug-in may provide a localized label for this ID.
            var link = existing ?? new GameResourceLink(resource.Id, string.Empty, uri);
            var names = resource.Names.Count == 0 ? link.Names :
                new Dictionary<string, string>(resource.Names, StringComparer.OrdinalIgnoreCase);
            links.Add(link with { Uri = uri, Names = names });
        }
        return links;
    }

    public static IReadOnlyList<GameModDefinition> Parse(byte[] json, string gameId)
    {
        var game = FindGame(json, gameId);
        if (game is null)
            return [];

        var duplicate = game.Mods.GroupBy(mod => mod.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidDataException($"Duplicate Mod id: {duplicate.Key}.");

        return game.Mods.Select(ToDefinition).ToList();
    }

    private static GameModDefinition ToDefinition(GameModDto dto)
    {
        ValidateIdentifier(dto.Id, "Mod id");
        if (dto.Names.Count == 0 ||
            !Regex.IsMatch(dto.Version, "^[0-9A-Za-z][0-9A-Za-z._+-]{0,63}$"))
            throw new InvalidDataException($"Mod '{dto.Id}' has incomplete name or version metadata.");
        if (!Uri.TryCreate(dto.DownloadUrl, UriKind.Absolute, out var downloadUri) ||
            downloadUri.Scheme != Uri.UriSchemeHttps ||
            !Uri.TryCreate(dto.ReleasePageUrl, UriKind.Absolute, out var releaseUri) ||
            releaseUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException($"Mod '{dto.Id}' has an invalid HTTPS URL.");
        if (!Regex.IsMatch(dto.Sha256, "^[0-9a-fA-F]{64}$"))
            throw new InvalidDataException($"Mod '{dto.Id}' has an invalid SHA256 value.");

        ValidateArchiveRelativePath(dto.PackageRootDirectory, true);
        if (!string.IsNullOrWhiteSpace(dto.ExternalFolderName))
            ValidateArchiveRelativePath(dto.ExternalFolderName, false);
        foreach (var path in dto.PreserveExistingPaths)
            ValidateArchiveRelativePath(path, false);
        foreach (var credit in dto.Credits)
        {
            if (credit.Roles.Count == 0 ||
                credit.Roles.Values.Any(string.IsNullOrWhiteSpace) ||
                credit.Names.Count == 0 ||
                credit.Names.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"Mod '{dto.Id}' has invalid credit metadata.");
        }

        var pak = ValidatePak(dto.Pak);
        long? volumeBytes = pak?.Volumes.Sum(volume => volume.SizeBytes);
        if (dto.DownloadSizeBytes is <= 0 ||
            (dto.DownloadSizeBytes.HasValue && volumeBytes.HasValue && dto.DownloadSizeBytes != volumeBytes))
            throw new InvalidDataException($"Invalid download size for Mod '{dto.Id}'.");

        return new GameModDefinition(
            dto.Id,
            new Dictionary<string, string>(dto.Names, StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(dto.Descriptions, StringComparer.OrdinalIgnoreCase),
            dto.Author,
            dto.Version,
            downloadUri,
            releaseUri,
            dto.Sha256.ToUpperInvariant(),
            dto.PackageRootDirectory,
            dto.ExternalFolderName,
            dto.ExternalFolderPrefix,
            dto.ConflictGroup,
            dto.ArchiveEntryCodePage,
            dto.PreserveExistingPaths,
            dto.Credits.Select(credit => new GameModCredit(
                new Dictionary<string, string>(credit.Roles, StringComparer.OrdinalIgnoreCase),
                credit.Names.ToList())).ToList(),
            pak) { DownloadSizeBytes = dto.DownloadSizeBytes ?? volumeBytes };
    }

    private static BrotliPakPackage? ValidatePak(BrotliPakPackage? pak)
    {
        if (pak is null) return null;
        static bool SafeName(string name) => Regex.IsMatch(name, @"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,100}_p\.pak\z", RegexOptions.IgnoreCase)
            && !name.StartsWith("pakchunk", StringComparison.OrdinalIgnoreCase);
        static bool Hash(string hash) => Regex.IsMatch(hash, @"^[A-Fa-f0-9]{64}\z");
        if (!SafeName(pak.FileName) || pak.SizeBytes is <= 0 or > 2147483648L ||
            pak.Volumes is not { Count: > 0 and <= 32 } || pak.PreviousFiles is null || pak.LegacyNames is null ||
            pak.Volumes.Any(v => v.SizeBytes is <= 0 or > 83886080 || !Hash(v.Sha256) ||
                !v.Url.IsAbsoluteUri || v.Url.Scheme != Uri.UriSchemeHttps) ||
            pak.PreviousFiles.Any(p => !SafeName(p.FileName) || !Hash(p.Sha256)) ||
            pak.LegacyNames.Any(name => !SafeName(name)))
            throw new InvalidDataException("Invalid Brotli PAK metadata.");
        return pak;
    }

    private static void ValidateIdentifier(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, "^[a-z0-9][a-z0-9._-]*$"))
            throw new InvalidDataException($"Invalid {parameterName}: '{value}'.");
    }

    private static void ValidateArchiveRelativePath(string value, bool allowEmpty)
    {
        var normalized = value.Replace('\\', '/').Trim('/');
        if ((allowEmpty && normalized.Length == 0) ||
            (!Path.IsPathRooted(value) && !value.Contains(':') &&
             normalized.Split('/').All(part => part is not "" and not "." and not "..")))
            return;
        throw new InvalidDataException($"Unsafe Mod package path: '{value}'.");
    }

    private sealed class GameModRepositoryDto
    {
        public int SchemaVersion { get; set; }
        public List<GameDto> Games { get; set; } = [];
    }

    private sealed class GameDto
    {
        public string Id { get; set; } = string.Empty;
        public List<GameModDto> Mods { get; set; } = [];
        public JsonElement Resources { get; set; }
    }

    private sealed class GameResourceDto
    {
        public string Id { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public Dictionary<string, string> Names { get; set; } = [];
    }

    private sealed class GameModDto
    {
        public string Id { get; set; } = string.Empty;
        public Dictionary<string, string> Names { get; set; } = [];
        public Dictionary<string, string> Descriptions { get; set; } = [];
        public string Author { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public long? DownloadSizeBytes { get; set; }
        public string DownloadUrl { get; set; } = string.Empty;
        public string ReleasePageUrl { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public string PackageRootDirectory { get; set; } = string.Empty;
        public string? ExternalFolderName { get; set; }
        public string? ExternalFolderPrefix { get; set; }
        public string? ConflictGroup { get; set; }
        public int? ArchiveEntryCodePage { get; set; }
        public List<string> PreserveExistingPaths { get; set; } = [];
        public List<GameModCreditDto> Credits { get; set; } = [];
        public BrotliPakPackage? Pak { get; set; }
    }

    private sealed class GameModCreditDto
    {
        public Dictionary<string, string> Roles { get; set; } = [];
        public List<string> Names { get; set; } = [];
    }
}
