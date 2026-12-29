#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Core;

public sealed class CoDriverPackageUpdateDefinition
{
    public string id { get; set; } = string.Empty;
    public string name { get; set; } = string.Empty;
    public string description { get; set; } = string.Empty;
    public string gender { get; set; } = string.Empty;
    public string language { get; set; } = string.Empty;
    public string homepage { get; set; } = string.Empty;
    public string version { get; set; } = string.Empty;
    public string url { get; set; } = string.Empty;
    public bool urlRedirected { get; set; }
    public string changelog { get; set; } = string.Empty;
    public float integrity_simple { get; set; }
    public float integrity_normal { get; set; }
    public float integrity_complex { get; set; }
}

public sealed record CoDriverPackageUpdateStatus(
    CoDriverPackageUpdateDefinition Definition,
    bool NeedsUpdate,
    bool NeedsDownload,
    string ExistingPackagePath,
    string OriginalVersion);

public enum CoDriverPackageUpdatePhase
{
    Downloading,
    Installing
}

public sealed record CoDriverPackageUpdateProgress(
    CoDriverPackageUpdatePhase Phase,
    FileDownloadProgress? Download = null);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<CoDriverPackageUpdateDefinition>))]
internal partial class CoDriverCatalogJsonContext : JsonSerializerContext { }

public sealed class CoDriverInUseException() : InvalidOperationException("Switch co-drivers before uninstalling this voice pack.") { }

public sealed class CoDriverPackageUpdateService
{
    private readonly HttpClient _httpClient;
    private readonly TemporaryFileDownloadService _downloads;
    private readonly CoDriverPackageCatalogService _packages;
    public CoDriverUpdateNotifications Notifications { get; } = new();

    public CoDriverPackageUpdateService(
        HttpClient httpClient,
        TemporaryFileDownloadService downloads,
        CoDriverPackageCatalogService packages)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _downloads = downloads ?? throw new ArgumentNullException(nameof(downloads));
        _packages = packages ?? throw new ArgumentNullException(nameof(packages));
    }

    public bool CanUninstall(string path, string id) => _packages.CanUninstall(path, id);

    public async Task UninstallAsync(string path, string id, ZTMZPacenoteTool tool,
        CancellationToken cancellationToken = default, string? expectedVersion = null)
    {
        await _packages.UninstallAsync(path, id, tool, expectedVersion, cancellationToken);
        Notifications.Uninstalled(id);
    }

    public async Task<IReadOnlyList<CoDriverPackageUpdateStatus>> CheckForUpdatesAsync(
        string catalogUrl,
        IReadOnlyCollection<CoDriverPackageInfo> installedPackages,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogUrl);
        ArgumentNullException.ThrowIfNull(installedPackages);
        var revision = Notifications.Revision;

        var definitions = catalogUrl == Config.DefaultAudioPackageUrl
            ? await CoDriverCatalogReader.FetchAsync(_httpClient, _packages.CatalogCachePath, cancellationToken)
            : await RepositoryHttpReader.GetJsonAsync<List<CoDriverPackageUpdateDefinition>>(
                _httpClient, catalogUrl, CoDriverCatalogJsonContext.Default.ListCoDriverPackageUpdateDefinition, cancellationToken) ?? [];

        var statuses = Classify(definitions, installedPackages);
        Notifications.Replace(statuses, revision);
        return statuses;
    }

    // Cached listings are for browsing only. They must not announce stale updates at startup.
    public async Task<IReadOnlyList<CoDriverPackageUpdateStatus>?> GetCachedCatalogAsync(
        string catalogUrl, IReadOnlyCollection<CoDriverPackageInfo> installedPackages)
    {
        if (catalogUrl != Config.DefaultAudioPackageUrl) return null;
        var cached = await CoDriverCatalogReader.ReadCacheAsync(_packages.CatalogCachePath);
        return cached == null ? null : Classify(cached, installedPackages);
    }

    private static IReadOnlyList<CoDriverPackageUpdateStatus> Classify(
        List<CoDriverPackageUpdateDefinition> definitions, IReadOnlyCollection<CoDriverPackageInfo> installedPackages)
    {
        var protectedIds = installedPackages.Where(p => VoiceProjects.IsProject(p.Path))
            .Select(p => p.id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return definitions.Where(d => !protectedIds.Contains(d.id)).Select(definition =>
        {
            var installed = installedPackages.FirstOrDefault(package =>
                string.Equals(package.id, definition.id, StringComparison.OrdinalIgnoreCase));
            if (installed == null)
            {
                return new CoDriverPackageUpdateStatus(
                    definition,
                    NeedsUpdate: false,
                    NeedsDownload: true,
                    ExistingPackagePath: string.Empty,
                    OriginalVersion: string.Empty);
            }

            var target = ParseVersion(definition.version, "catalog");
            // One damaged local version must not disable the whole online library.
            var needsUpdate = !Version.TryParse(installed.version, out var current) || current < target;
            return new CoDriverPackageUpdateStatus(
                definition,
                needsUpdate,
                NeedsDownload: false,
                installed.Path ?? string.Empty,
                installed.version ?? string.Empty);
        }).ToList();
    }

    public async Task<CoDriverPackage> DownloadAndInstallAsync(
        string url,
        string? existingPackagePath,
        string expectedId,
        string expectedVersion,
        IProgress<CoDriverPackageUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedId);
        var target = ParseVersion(expectedVersion, "catalog");
        IProgress<FileDownloadProgress>? downloadProgress = progress == null
            ? null
            : new ForwardingProgress<FileDownloadProgress>(value => progress.Report(
                new CoDriverPackageUpdateProgress(
                    CoDriverPackageUpdatePhase.Downloading,
                    value)));
        var archivePath = await _downloads.DownloadAsync(
            url,
            "ztmz-codriver",
            ".zpak",
            downloadProgress,
            cancellationToken);
        try
        {
            progress?.Report(new CoDriverPackageUpdateProgress(
                CoDriverPackageUpdatePhase.Installing));
            var package = await _packages.ImportAsync(archivePath, existingPackagePath, expectedId, target, cancellationToken);
            Notifications.Installed(package.Info);
            return package;
        }
        finally
        {
            TemporaryFileDownloadService.TryDelete(archivePath);
        }
    }

    private static Version ParseVersion(string? value, string source)
    {
        if (!Version.TryParse(value, out var version))
        {
            throw new InvalidDataException($"The {source} co-driver package version '{value}' is invalid.");
        }

        return version;
    }

    private sealed class ForwardingProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
