#nullable enable

using System.Net;
using System.Net.Http;
using System.Text;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class ApplicationUpdateQueryServiceTest
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ManualCheckUsesOnlyTheBuildChannelAndIncludesSkippedVersions(bool testBuild, bool beta)
    {
        var build = testBuild ? ZTMZ.PacenoteTool.Base.ToolVersion.TEST : ZTMZ.PacenoteTool.Base.ToolVersion.STANDARD;
        var options = ApplicationUpdateQueryOptions.ForBuild("stable", "beta", new Version(1, 0), build,
            manual: true, optInBeta: true, skipped: new Version(2, 0));
        Assert.Equal(beta ? "beta" : "stable", options.StableDefinitionUrl);
        Assert.False(options.IncludeBetaChannel);
        Assert.Null(options.SkippedVersion);
    }

    [Fact]
    public async Task FindUpdateAsyncPrefersApplicableStableDefinition()
    {
        using var client = CreateClient(new Dictionary<string, string>
        {
            ["https://updates/stable"] = Definition("2.0.0", "1.0.0"),
            ["https://updates/beta"] = Definition("3.0.0", "1.0.0")
        });
        var service = new ApplicationUpdateQueryService(client);

        var result = await service.FindUpdateAsync(new ApplicationUpdateQueryOptions(
            "https://updates/stable",
            "https://updates/beta",
            new Version("1.5.0"),
            null,
            IncludeBetaChannel: true));

        Assert.NotNull(result);
        Assert.Equal("2.0.0", result.version);
    }

    [Fact]
    public async Task FindUpdateAsyncUsesBetaAndLocalizedChangelogFallback()
    {
        using var client = CreateClient(new Dictionary<string, string>
        {
            ["https://updates/stable"] = Definition("1.5.0", "1.0.0"),
            ["https://updates/beta"] = """
                {
                  "version": "2.0.0",
                  "url": "https://updates/installer",
                  "changelog": "https://updates/default",
                  "changelogs": {
                    "en-us": "https://updates/en",
                    "zh-cn": "https://updates/zh"
                  },
                  "minVersionSupported": "1.0.0"
                }
                """
        });
        var service = new ApplicationUpdateQueryService(client);

        var result = await service.FindUpdateAsync(new ApplicationUpdateQueryOptions(
            "https://updates/stable",
            "https://updates/beta",
            new Version("1.5.0"),
            null,
            IncludeBetaChannel: true));

        Assert.NotNull(result);
        Assert.Equal("2.0.0", result.version);
        Assert.Equal("https://updates/zh", result.ResolveChangelogUrl("zh-TW"));
    }

    private static async Task<ApplicationUpdateDefinition?> CheckAsync(string body, Version? skipped = null)
    {
        const string url = "https://updates/stable";
        using var client = CreateClient(new Dictionary<string, string> { [url] = body });
        return await new ApplicationUpdateQueryService(client).FindUpdateAsync(
            new ApplicationUpdateQueryOptions(url, "", new Version("1.5.0"), skipped, false));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"version":"2.0"}""")]
    [InlineData("""{"version":"bad","minVersionSupported":"1.0"}""")]
    [InlineData("""{"version":"2.0","minVersionSupported":"bad"}""")]
    [InlineData("""{"version":"2.0","minVersionSupported":"3.0"}""")]
    [InlineData("""{"version":"2.0","minVersionSupported":"1.0"}""")]
    public async Task IncompleteFeedIsNotReportedAsCurrent(string body) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => CheckAsync(body));

    [Theory]
    [InlineData("")]
    [InlineData("installer.exe")]
    [InlineData("file:///installer.exe")]
    [InlineData("http://updates/installer")]
    [InlineData("https://user@updates/installer")]
    public async Task RejectsInvalidInstallerLocation(string url) =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CheckAsync(Definition("2.0.0", "1.0.0").Replace("https://updates/installer", url)));

    [Fact]
    public async Task BelowMinimumIsDistinctFromCurrentAndSkipped()
    {
        var error = await Assert.ThrowsAsync<UpdateRequiresNewerVersionException>(
            () => CheckAsync(Definition("3.0", "2.0")));
        Assert.Equal(new Version("2.0"), error.MinimumVersion);
        Assert.Null(await CheckAsync(Definition("1.5.0", "1.0")));
        Assert.Null(await CheckAsync(Definition("2.0", "1.0"), new Version("2.0")));
    }

    [Fact]
    public async Task OptionalReleaseNotesCannotBlockInstallation()
    {
        var result = await CheckAsync("""{"version":"2.0","minVersionSupported":"1.0","url":"https://updates/setup"}""");
        Assert.NotNull(result);
        Assert.Null(result.GetChangelogUri("zh-cn"));
        result.changelogs = new() { ["zh-cn"] = "file:///not-a-changelog" };
        result.changelog = "https://updates/default";
        Assert.Equal(result.changelog, result.GetChangelogUri("zh-cn")?.AbsoluteUri);
    }

    private static HttpClient CreateClient(IReadOnlyDictionary<string, string> responses) =>
        new(new StubHttpMessageHandler(responses));

    private static string Definition(string version, string minimumVersion) => $$"""
        {
          "version": "{{version}}",
          "url": "https://updates/installer",
          "changelog": "https://updates/changelog",
          "minVersionSupported": "{{minimumVersion}}"
        }
        """;

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly IReadOnlyDictionary<string, string> _responses;

        public StubHttpMessageHandler(IReadOnlyDictionary<string, string> responses)
        {
            _responses = responses;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            return Task.FromResult(_responses.TryGetValue(url, out var json)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
