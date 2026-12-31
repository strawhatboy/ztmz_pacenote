using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using ZTMZ.PacenoteTool.Base;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class RepositoryHttpReaderTest
{
    private const string Catalog = "https://gitee.com/ztmz/ztmz_audio_pkgs/raw/master/repo.json";

    [Fact]
    public async Task GeneratedContentsRequestAlsoRecoversFromInterruptedHandshake()
    {
        var primary = new Handler(n => n <= 5 ? new(HttpStatusCode.BadGateway) : throw Reset());
        var fallback = new Handler(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"path":"repo.json","encoding":"base64","content":"W10="}""")
        });
        using var first = new HttpClient(primary);
        using var second = new HttpClient(fallback);
        var text = await RepositoryHttpReader.GetDocumentAsync(first, Catalog,
            (c, ct) => c.ReadAsStringAsync(ct), 1024, default, second);
        Assert.Equal("[]", text);
        Assert.Equal(6, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Theory]
    [InlineData(Catalog)]
    [InlineData("https://gitee.com/ztmz/game-mods/raw/master/repo.json")]
    [InlineData("https://gitee.com/ztmz/fonts/raw/master/repo.json")]
    [InlineData("https://gitee.com/ztmz/eawrc-cn-pak/releases/download/v1.0.4/localization.br.001")]
    [InlineData("https://gitee.com/ztmz/ea_wrc_chinese_codrivers/releases/download/v1/voice.br.002")]
    public async Task ResetThenServiceUnavailableRecoversOnThirdAttempt(string url)
    {
        var primary = new Handler(_ => throw Reset());
        var fallback = new Handler(n => new(n == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            { Content = new StringContent("catalog") });
        using var first = new HttpClient(primary);
        using var second = new HttpClient(fallback);
        var text = await RepositoryHttpReader.GetAsync(first, url, (c, t) => c.ReadAsStringAsync(t), default, second);
        Assert.Equal("catalog", text);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(2, fallback.Calls);
    }

    [Theory]
    [InlineData(Catalog)]
    [InlineData("https://gitee.com/ztmz/game-mods/raw/master/repo.json")]
    [InlineData("https://gitee.com/ztmz/ztmz_pacenote/raw/master/autoupdate_beta.json")]
    public async Task HandshakeEofWithoutSocketErrorRetriesOnTls12(string url)
    {
        var primary = new Handler(_ => throw new HttpRequestException(HttpRequestError.SecureConnectionError,
            "TLS failed", new IOException("Received an unexpected EOF or 0 bytes from the transport stream.")));
        var fallback = new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("fresh") });
        using var first = new HttpClient(primary);
        using var second = new HttpClient(fallback);
        Assert.Equal("fresh", await RepositoryHttpReader.GetAsync(first, url,
            (content, token) => content.ReadAsStringAsync(token), default, second));
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Theory]
    [InlineData(SocketError.ConnectionAborted)]
    [InlineData(SocketError.TimedOut)]
    [InlineData(SocketError.NetworkReset)]
    public async Task InterruptedHandshakeRetriesRegardlessOfSocketResetCode(SocketError code)
    {
        using var first = new HttpClient(new Handler(_ => throw new HttpRequestException(
            HttpRequestError.SecureConnectionError, "TLS", new IOException("Read failed", new SocketException((int)code)))));
        using var second = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("fresh") }));
        Assert.Equal("fresh", await RepositoryHttpReader.GetAsync(first, Catalog,
            (content, token) => content.ReadAsStringAsync(token), default, second));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransportWrapperDoesNotMaskAuthenticationOrCancellation(bool authentication)
    {
        Exception cause = authentication ? new AuthenticationException() : new OperationCanceledException();
        var error = new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS", new IOException("Read failed", cause));
        var handler = new Handler(_ => throw error);
        using var client = new HttpClient(handler);
        Assert.Same(error, await Assert.ThrowsAsync<HttpRequestException>(() =>
            RepositoryHttpReader.GetBytesAsync(client, new Uri(Catalog), 1024, default)));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AvaloniaUpdateCheckAllowsFiveHandshakeAttempts(bool recovers)
    {
        var primary = new Handler(_ => throw Reset());
        var fallback = new Handler(n => n == 4 && recovers
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("update") }
            : throw Reset());
        using var first = new HttpClient(primary);
        using var second = new HttpClient(fallback);
        var read = RepositoryHttpReader.GetAsync(first, "https://gitee.com/ztmz/avalonia_release/raw/master/autoupdate_beta.json",
            (content, token) => content.ReadAsStringAsync(token), default, second);
        if (recovers)
            Assert.Equal("update", await read);
        else
            await Assert.ThrowsAsync<HttpRequestException>(() => read);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(4, fallback.Calls);
    }

    [Fact]
    public async Task CustomEndpointStopsAfterFiveResetsUsingConfiguredClient()
    {
        var handler = new Handler(_ => throw Reset());
        using var client = new HttpClient(handler);
        using var other = new HttpClient(new Handler(_ => throw new InvalidOperationException()));
        await Assert.ThrowsAsync<HttpRequestException>(() => RepositoryHttpReader.GetAsync(client,
            "https://example.org/catalog", (c, t) => c.ReadAsStringAsync(t), default, other));
        Assert.Equal(5, handler.Calls);
    }

    [Fact]
    public async Task CustomEndpointRecoversFromServiceUnavailableOnFifthAttempt()
    {
        var handler = new Handler(n => new(n < 5 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            { Content = new StringContent("catalog") });
        using var client = new HttpClient(handler);
        Assert.Equal("catalog", await RepositoryHttpReader.GetAsync(client, "https://example.org/catalog",
            (content, token) => content.ReadAsStringAsync(token), default));
        Assert.Equal(5, handler.Calls);
    }

    [Fact]
    public async Task CertificateRejectionIsTerminal()
    {
        var error = new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS failed",
            new AuthenticationException("Certificate rejected"));
        var handler = new Handler(_ => throw error);
        using var client = new HttpClient(handler);
        Assert.Same(error, await Assert.ThrowsAsync<HttpRequestException>(() => RepositoryHttpReader.GetAsync(
            client, Catalog, (c, t) => c.ReadAsStringAsync(t), default, client)));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CancellationDuringRetryDelayStopsRequests()
    {
        var handler = new Handler(_ => new(HttpStatusCode.BadGateway));
        using var client = new HttpClient(handler);
        using var cancel = new CancellationTokenSource();
        var result = RepositoryHttpReader.GetAsync(client, Catalog, (c, t) => c.ReadAsStringAsync(t), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        Assert.Equal(1, handler.Calls);
    }

    private static HttpRequestException Reset() => new(HttpRequestError.SecureConnectionError, "TLS failed",
        new IOException("Connection reset", new SocketException((int)SocketError.ConnectionReset)));

    private sealed class Handler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(respond(++Calls));
    }
}
