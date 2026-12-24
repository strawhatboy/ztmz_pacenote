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

public class ApplicationUpdateDefinition
{
    public string version { get; set; } = string.Empty;

    public string url { get; set; } = string.Empty;

    public bool urlRedirected { get; set; }

    public string changelog { get; set; } = string.Empty;

    public Dictionary<string, string>? changelogs { get; set; }

    public string minVersionSupported { get; set; } = string.Empty;

    public string ResolveChangelogUrl(string? cultureName)
    {
        if (changelogs == null || changelogs.Count == 0 ||
            string.IsNullOrWhiteSpace(cultureName))
        {
            return changelog;
        }

        var requestedCulture = cultureName.Trim().Replace('_', '-');
        var exact = changelogs.FirstOrDefault(entry =>
            string.Equals(entry.Key, requestedCulture, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(exact.Value))
        {
            return exact.Value;
        }

        var language = GetLanguageCode(requestedCulture);
        var match = changelogs.FirstOrDefault(entry =>
            string.Equals(
                GetLanguageCode(entry.Key),
                language,
                StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(match.Value) ? changelog : match.Value;
    }

    public Uri? GetChangelogUri(string? cultureName)
    {
        foreach (var value in new[] { ResolveChangelogUrl(cultureName), changelog })
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                return uri;
        }
        return null;
    }

    private static string GetLanguageCode(string cultureName)
    {
        var separator = cultureName.IndexOf('-');
        return separator < 0 ? cultureName : cultureName[..separator];
    }
}

public sealed record ApplicationUpdateQueryOptions(
    string StableDefinitionUrl,
    string BetaDefinitionUrl,
    Version CurrentVersion,
    Version? SkippedVersion,
    bool IncludeBetaChannel)
{
    internal static ApplicationUpdateQueryOptions ForBuild(string stableUrl, string betaUrl, Version version,
        ToolVersion build, bool manual, bool optInBeta, Version? skipped)
    {
        var test = build == ToolVersion.TEST;
        return new(test ? betaUrl : stableUrl, betaUrl, version, manual ? null : skipped,
            !test && !manual && optInBeta);
    }
}

public sealed class UpdateRequiresNewerVersionException(Version minimumVersion)
    : Exception($"Updating requires version {minimumVersion} or later.")
{
    public Version MinimumVersion { get; } = minimumVersion;
}

public sealed class ApplicationUpdateQueryService
{

    private readonly HttpClient _httpClient;

    public ApplicationUpdateQueryService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public Task<ApplicationUpdateDefinition?> CheckBuildAsync(Version currentVersion, bool manual,
        CancellationToken token = default)
    {
        var config = Config.Instance;
        Version.TryParse(config.SkippedVersion, out var skipped);
        var options = ApplicationUpdateQueryOptions.ForBuild(config.UpdateDefinitionUrl, config.UpdateDefinitionUrl_Beta,
            currentVersion, ToolUtils.GetToolVersion(), manual, config.OptInBetaPlan, skipped);
        return FindUpdateAsync(options, token);
    }

    public async Task<ApplicationUpdateDefinition?> FindUpdateAsync(
        ApplicationUpdateQueryOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var stable = await CheckDefinitionAsync(
            options.StableDefinitionUrl,
            options,
            cancellationToken);
        if (stable != null || !options.IncludeBetaChannel)
        {
            return stable;
        }

        return await CheckDefinitionAsync(
            options.BetaDefinitionUrl,
            options,
            cancellationToken);
    }

    private async Task<ApplicationUpdateDefinition?> CheckDefinitionAsync(
        string url,
        ApplicationUpdateQueryOptions options,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var feed) ||
            (feed.Scheme != Uri.UriSchemeHttps && feed.Scheme != Uri.UriSchemeHttp))
            throw new InvalidDataException("Invalid update feed URL.");

        var definition = await RepositoryHttpReader.GetJsonAsync<ApplicationUpdateDefinition>(
            _httpClient, url, ApplicationUpdateJson.Default.ApplicationUpdateDefinition, cancellationToken);
        if (definition == null ||
            !Version.TryParse(definition.version, out var availableVersion) ||
            !Version.TryParse(definition.minVersionSupported, out var minimumVersion) ||
            minimumVersion > availableVersion)
        {
            throw new InvalidDataException("Invalid version information in the update feed.");
        }

        if (options.SkippedVersion != null && availableVersion == options.SkippedVersion)
        {
            return null;
        }

        if (options.CurrentVersion >= availableVersion) return null;
        if (options.CurrentVersion < minimumVersion)
            throw new UpdateRequiresNewerVersionException(minimumVersion);
        if (!Uri.TryCreate(definition.url, UriKind.Absolute, out var installer) ||
            installer.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(installer.UserInfo))
            throw new InvalidDataException("Invalid installer URL in the update feed.");
        return definition;
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ApplicationUpdateDefinition))]
internal partial class ApplicationUpdateJson : JsonSerializerContext { }
