using System.Net;
using System.Security.Authentication;
using System.Text;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class CoDriverCatalogReaderTest : IDisposable
{
    private const string Catalog = """[{"id":"pack","version":"2.0","url":"https://gitee.com/ztmz/ztmz_audio_pkgs/releases/download/v1/pack.zpak"}]""";
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private string Cache => Path.Combine(root, "cache", "voice-packages.json");

    [Fact]
    public async Task ExhaustedRawRetriesUseTheSameRepositoryAndCacheItsContents()
    {
        var calls = 0;
        using var client = new HttpClient(new Handler(uri =>
        {
            calls++;
            if (uri == Config.DefaultAudioPackageUrl)
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            Assert.Equal("https://gitee.com/api/v5/repos/ztmz/ztmz_audio_pkgs/contents/repo.json?ref=master", uri);
            var data = Convert.ToBase64String(Encoding.UTF8.GetBytes(Catalog));
            return Ok($$"""{"path":"repo.json","encoding":"base64","content":"{{data}}"}""");
        }));
        var service = Service(client);
        var result = await service.CheckForUpdatesAsync(Config.DefaultAudioPackageUrl, []);
        Assert.True(Assert.Single(result).NeedsDownload);
        Assert.Equal(6, calls);
        var installed = new CoDriverPackageInfo { id = "pack", version = "2.0", Path = "installed" };
        var cached = await Service(client).GetCachedCatalogAsync(Config.DefaultAudioPackageUrl, [installed]);
        Assert.False(Assert.Single(cached!).NeedsDownload);
        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task BrokenCatalogCannotReplaceGoodCacheAndCorruptCacheIsIgnored()
    {
        using var client = new HttpClient(new Handler(_ => Ok(Catalog)));
        await Service(client).CheckForUpdatesAsync(Config.DefaultAudioPackageUrl, []);
        using var bad = new HttpClient(new Handler(_ => Ok("[{}]")));
        await Assert.ThrowsAsync<InvalidDataException>(() => Service(bad).CheckForUpdatesAsync(Config.DefaultAudioPackageUrl, []));
        Assert.Equal(Catalog, await File.ReadAllTextAsync(Cache));
        await File.WriteAllTextAsync(Cache, "{broken");
        Assert.Null(await Service(bad).GetCachedCatalogAsync(Config.DefaultAudioPackageUrl, []));
    }

    [Fact]
    public async Task CertificateFailureDoesNotTriggerAnotherNetworkRequest()
    {
        var calls = 0;
        using var client = new HttpClient(new Handler(_ =>
        {
            calls++;
            throw new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS", new AuthenticationException());
        }));
        await Assert.ThrowsAsync<HttpRequestException>(() => Service(client).CheckForUpdatesAsync(Config.DefaultAudioPackageUrl, []));
        Assert.Equal(1, calls);
        Assert.False(File.Exists(Cache));
    }

    [Fact]
    public async Task CustomCatalogDoesNotShareTheOfficialCache()
    {
        const string custom = "https://example.org/packages";
        using var client = new HttpClient(new Handler(_ => Ok(Catalog)));
        var service = Service(client);
        await service.CheckForUpdatesAsync(custom, []);
        Assert.False(File.Exists(Cache));
        await service.CheckForUpdatesAsync(Config.DefaultAudioPackageUrl, []);
        Assert.Null(await service.GetCachedCatalogAsync(custom, []));
    }

    private CoDriverPackageUpdateService Service(HttpClient client) =>
        new(client, new TemporaryFileDownloadService(client), new CoDriverPackageCatalogService(new Paths(root)));

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private sealed class Handler(Func<string, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(reply(request.RequestUri!.AbsoluteUri));
    }

    private sealed class Paths(string root) : IApplicationPaths
    {
        public string DataRoot => root;
        public string GetPath(string path) => Path.Combine(root, path);
        public bool IsPortable => false;
        public void SetDataRootForNextLaunch(string folderPath) { }
    }

    public void Dispose() => Directory.Delete(root, true);
}
