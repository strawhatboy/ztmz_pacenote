#nullable enable

using System.Net;
using System.Net.Http;
using System.Text;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class CoDriverPackageUpdateServiceTest
{
    [Fact]
    public async Task CheckForUpdatesAsyncClassifiesInstalledAndNewPackages()
    {
        const string catalog = """
            [
              { "id": "mine", "name": "Published", "version": "3.0", "url": "https://packages/mine" },
              { "id": "old", "name": "Old", "version": "2.0", "url": "https://packages/old" },
              { "id": "current", "name": "Current", "version": "2.0", "url": "https://packages/current" },
              { "id": "new", "name": "New", "version": "1.0", "url": "https://packages/new" }
            ]
            """;
        using var client = new HttpClient(new StaticResponseHandler(catalog));
        var downloads = new TemporaryFileDownloadService(client);
        var packages = new CoDriverPackageCatalogService(new TestApplicationPaths());
        var service = new CoDriverPackageUpdateService(client, downloads, packages);
        var installed = new List<CoDriverPackageInfo>
        {
            new() { id = "mine", version = "1.0", Path = Path.Combine("root", VoiceProjects.Folder, "my-pack") },
            new() { id = "old", version = "1.0", Path = "old-path" },
            new() { id = "current", version = "2.0", Path = "current-path" }
        };

        var statuses = await service.CheckForUpdatesAsync(
            "https://packages/catalog",
            installed);

        Assert.DoesNotContain(statuses, status => status.Definition.id == "mine");
        var oldPackage = Assert.Single(statuses, status => status.Definition.id == "old");
        Assert.True(oldPackage.NeedsUpdate);
        Assert.False(oldPackage.NeedsDownload);
        Assert.Equal("old-path", oldPackage.ExistingPackagePath);

        var currentPackage = Assert.Single(statuses, status => status.Definition.id == "current");
        Assert.False(currentPackage.NeedsUpdate);
        Assert.False(currentPackage.NeedsDownload);

        var newPackage = Assert.Single(statuses, status => status.Definition.id == "new");
        Assert.False(newPackage.NeedsUpdate);
        Assert.True(newPackage.NeedsDownload);
    }

    [Fact]
    public async Task DamagedLocalVersionDoesNotDisableTheOnlineCatalog()
    {
        using var client = new HttpClient(new StaticResponseHandler("""
            [{"id":"existing","version":"1.1","url":"https://packages/existing"},
             {"id":"other","version":"1.0","url":"https://packages/other"}]
            """));
        var service = new CoDriverPackageUpdateService(client, new TemporaryFileDownloadService(client),
            new CoDriverPackageCatalogService(new TestApplicationPaths()));
        var result = await service.CheckForUpdatesAsync("https://packages/catalog",
            [new CoDriverPackageInfo { id = "EXISTING", version = "unknown", Path = "local" }]);
        Assert.True(result[0].NeedsUpdate);
        Assert.Equal("local", result[0].ExistingPackagePath);
        Assert.True(result[1].NeedsDownload);
        Assert.Equal(1, service.Notifications.Count);
        service.Notifications.Installed(new CoDriverPackageInfo { id = "EXISTING", version = "1.1" });
        Assert.Equal(0, service.Notifications.Count);
    }

    private sealed class StaticResponseHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class TestApplicationPaths : IApplicationPaths
    {
        public string DataRoot => Path.GetTempPath();
        public string GetPath(string path) => Path.Combine(DataRoot, path);
        public bool IsPortable => false;
        public void SetDataRootForNextLaunch(string folderPath) { }
    }
}
