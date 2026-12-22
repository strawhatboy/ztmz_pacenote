#nullable enable

using System.Net;
using System.Net.Http;
using System.Text;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class TemporaryFileDownloadServiceTest
{
    [Fact]
    public async Task DownloadAsyncWritesResponseToExecutableTemporaryFile()
    {
        const string expected = "installer-content";
        using var client = new HttpClient(new StaticResponseHandler(expected));
        var service = new TemporaryFileDownloadService(client);

        var downloadedFile = await service.DownloadAsync(
            "https://updates/installer",
            "ztmz-update-test",
            ".exe");
        try
        {
            Assert.EndsWith(".exe", downloadedFile, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(expected, await File.ReadAllTextAsync(downloadedFile));
        }
        finally
        {
            File.Delete(downloadedFile);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "", "application/octet-stream", 0)]
    [InlineData(HttpStatusCode.OK, "short", "application/octet-stream", 50)]
    [InlineData(HttpStatusCode.PartialContent, "part", "application/octet-stream", 4)]
    [InlineData(HttpStatusCode.OK, "<html>", "text/html", 6)]
    public async Task RejectsInvalidDownloadAndRemovesPartialFile(HttpStatusCode status, string body,
        string mediaType, int length)
    {
        using var content = new StringContent(body, Encoding.UTF8, mediaType);
        content.Headers.ContentLength = length;
        using var client = new HttpClient(new ResponseHandler(status, content));
        var prefix = "ztmz-download-test-" + Guid.NewGuid().ToString("N");
        await Assert.ThrowsAsync<InvalidDataException>(() => new TemporaryFileDownloadService(client)
            .DownloadAsync("https://updates/package", prefix, ".zpak"));
        Assert.Empty(Directory.EnumerateFiles(Path.GetTempPath(), prefix + "*"));
    }

    [Fact]
    public async Task IdleBodyTimesOutEvenAfterSuccessfulHeaders()
    {
        using var client = new HttpClient(new ResponseHandler(HttpStatusCode.OK, new StreamContent(new IdleStream())))
            { Timeout = TimeSpan.FromMilliseconds(200) };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<TimeoutException>(() => new TemporaryFileDownloadService(client)
            .DownloadAsync("https://updates/package", "ztmz-stalled", ".zpak", cancellationToken: deadline.Token));
    }

    private sealed class IdleStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class ResponseHandler(HttpStatusCode status, HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = content });
    }

    private sealed class StaticResponseHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8)
            });
        }
    }
}
