using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class AvaloniaUpdateServiceTest
{
    private const string Release = "https://gitee.com/ztmz/avalonia_release/releases/download/v2.0/";
    private const string Prefix = "ZTMZ-PacenoteTool-Avalonia-2.0-";
    private static readonly byte[] Bytes = [1, 2, 3, 4];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Bytes));

    [Theory]
    [InlineData(true, "win-x64", "win-x64-setup.exe")]
    [InlineData(false, "linux-x64", "linux-x64.AppImage")]
    public async Task UsesRequestedChannelPlatformAndNewerVersion(bool beta, string platform, string suffix)
    {
        var feed = JsonSerializer.Serialize(new
        {
            schemaVersion = 1, channel = beta ? "beta" : "stable", tag = "v2.0", version = "2.0",
            platforms = new Dictionary<string, object>
            {
                ["win-x64"] = Asset("win-x64-setup.exe"),
                ["linux-x64"] = Asset("linux-x64.AppImage")
            }
        });
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.EndsWith(beta ? "/autoupdate_beta.json" : "/autoupdate.json", request.RequestUri!.AbsolutePath);
            return new StringContent(feed);
        }));
        var service = new AvaloniaUpdateService(http);
        var update = await service.CheckAsync(new Version(1, 0), beta, platform, CancellationToken.None);
        Assert.Equal(Release + Prefix + suffix, update!.Package.AbsoluteUri);
        Assert.Null(await service.CheckAsync(new Version(2, 0), beta, platform, CancellationToken.None));
        Assert.Null(await service.CheckAsync(new Version(3, 0), beta, platform, CancellationToken.None));
    }

    private static object Asset(string suffix) => new { url = Release + Prefix + suffix, sizeBytes = Bytes.Length, sha256 = Hash };

    [Fact]
    public async Task EmptyStableChannelCanOmitVersion()
    {
        using var http = new HttpClient(new Handler(_ => new StringContent("""{"schemaVersion":1,"channel":"stable","platforms":{}}""")));
        Assert.Null(await new AvaloniaUpdateService(http).CheckAsync(new Version(1, 0), false, "win-x64", CancellationToken.None));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(3, true)]
    [InlineData(5, true)]
    [InlineData(4, false)]
    public async Task StagesOnlyVerifiedDownloads(int expectedSize, bool goodHash)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var http = new HttpClient(new Handler(_ => new ByteArrayContent(Bytes)));
            var package = new Uri(Release + Prefix + "linux-x64.AppImage");
            var update = new AvaloniaUpdate(new Version(2,0), package, expectedSize, goodHash ? Hash : new string('0',64), package);
            var transfer = new AvaloniaUpdateService(http).DownloadAsync(update, directory.FullName, ".AppImage", new Progress<double>(), CancellationToken.None);
            if (expectedSize == Bytes.Length && goodHash)
            {
                var path = await transfer;
                Assert.Equal(Bytes, await File.ReadAllBytesAsync(path));
                if (OperatingSystem.IsLinux())
                {
                    var target = Path.Combine(directory.FullName, "installed.AppImage");
                    AvaloniaUpdateService.ReplaceAppImage(path, target);
                    Assert.True(File.GetUnixFileMode(target).HasFlag(UnixFileMode.UserExecute));
                    File.WriteAllBytes(path, [5,6]);
                    AvaloniaUpdateService.ReplaceAppImage(path, target);
                    Assert.Equal(new byte[] {5,6}, File.ReadAllBytes(target));
                }
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => transfer);
                Assert.Empty(directory.GetFiles());
            }
        }
        finally { directory.Delete(true); }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpContent> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = reply(request) });
    }
}
