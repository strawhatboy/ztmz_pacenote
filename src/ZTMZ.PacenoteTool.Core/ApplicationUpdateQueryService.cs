#nullable enable

using System;
using System.Collections.Generic;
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
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var definition = await RepositoryHttpReader.GetJsonAsync<ApplicationUpdateDefinition>(
            _httpClient, url, ApplicationUpdateJson.Default.ApplicationUpdateDefinition, cancellationToken);
        if (definition == null ||
            !Version.TryParse(definition.version, out var availableVersion) ||
            !Version.TryParse(definition.minVersionSupported, out var minimumVersion))
        {
            return null;
        }

        if (options.SkippedVersion != null && availableVersion == options.SkippedVersion)
        {
            return null;
        }

        return options.CurrentVersion >= minimumVersion &&
               options.CurrentVersion < availableVersion
            ? definition
            : null;
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ApplicationUpdateDefinition))]
internal partial class ApplicationUpdateJson : JsonSerializerContext { }
