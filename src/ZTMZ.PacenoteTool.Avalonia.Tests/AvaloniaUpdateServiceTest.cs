using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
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

    [Theory]
    [InlineData("resume")]
    [InlineData("full-response")]
    [InlineData("range-rejected")]
    [InlineData("wrong-offset")]
    [InlineData("corrupt-tail")]
    public async Task InterruptedDownloadUsesSavedOffsetAndVerifiesWholeFile(string scenario)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/update");
        var update = new AvaloniaUpdate(new Version(2, 0), uri, Bytes.Length, Hash, uri);
        var directory = Directory.CreateTempSubdirectory();
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        try
        {
            var transfer = new AvaloniaUpdateService(http).DownloadAsync(update, directory.FullName, ".test", new Progress<double>(), token);
            async Task ReplyAsync(bool resume, string headers, byte[] body)
            {
                using var socket = await listener.AcceptTcpClientAsync(token);
                var stream = socket.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                Assert.Equal("GET /update HTTP/1.1", await reader.ReadLineAsync(token));
                var received = new List<string>();
                while (await reader.ReadLineAsync(token) is { Length: > 0 } line) received.Add(line);
                Assert.Equal(resume, received.Contains("Range: bytes=2-"));
                Assert.Equal(resume, received.Contains("If-Range: \"release\""));
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {headers}\r\nConnection: close\r\n\r\n"), token);
                await stream.WriteAsync(body, token);
            }

            // Advertise all four bytes but close the socket after two.
            await ReplyAsync(false, "200 OK\r\nContent-Length: 4\r\nETag: \"release\"", Bytes[..2]);
            if (scenario == "range-rejected")
                await ReplyAsync(true, "416 Range Not Satisfiable\r\nContent-Length: 0\r\nContent-Range: bytes */4", []);
            if (scenario is "range-rejected" or "full-response")
                await ReplyAsync(scenario == "full-response", "200 OK\r\nContent-Length: 4", Bytes);
            else if (scenario == "wrong-offset")
                await ReplyAsync(true, "206 Partial Content\r\nContent-Length: 3\r\nContent-Range: bytes 1-3/4", Bytes[1..]);
            else
                await ReplyAsync(true, "206 Partial Content\r\nContent-Length: 2\r\nContent-Range: bytes 2-3/4",
                    scenario == "corrupt-tail" ? [3, 9] : Bytes[2..]);
            if (scenario is "wrong-offset" or "corrupt-tail")
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => transfer);
                Assert.Empty(directory.GetFiles());
            }
            else
                Assert.Equal(Bytes, await File.ReadAllBytesAsync(await transfer, token));
        }
        finally { await timeout.CancelAsync(); directory.Delete(true); }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpContent> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = reply(request) });
    }
}
