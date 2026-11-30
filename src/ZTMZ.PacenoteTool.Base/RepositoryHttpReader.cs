#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base;

public static class RepositoryHttpReader
{
    private const int MaxAttempts = 5;
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private static readonly HttpClient Tls12Client = new(new HttpClientHandler
    {
        SslProtocols = SslProtocols.Tls12
    });

    public static Task<T?> GetJsonAsync<T>(HttpClient client, string url, JsonTypeInfo<T> typeInfo, CancellationToken token) =>
        GetAsync(client, url, async (content, ct) =>
        {
            await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync(stream, typeInfo, ct).ConfigureAwait(false);
        }, token);

    public static Task<T> GetAsync<T>(HttpClient client, string url,
        Func<HttpContent, CancellationToken, Task<T>> read, CancellationToken token) =>
        GetAsync(client, url, read, token, Tls12Client);

    internal static Task<T> GetAsync<T>(HttpClient client, string url,
        Func<HttpContent, CancellationToken, Task<T>> read, CancellationToken token, HttpClient tls12Client) =>
        GetResponseAsync(client, url, null, (response, ct) => read(response.Content, ct), token, tls12Client);

    public static Task<T> GetResponseAsync<T>(HttpClient client, string url, Action<HttpRequestMessage> prepareRequest,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken token) =>
        GetResponseAsync(client, url, prepareRequest, read, token, Tls12Client);

    private static async Task<T> GetResponseAsync<T>(HttpClient client, string url, Action<HttpRequestMessage>? prepareRequest,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken token, HttpClient tls12Client)
    {
        var uri = client.BaseAddress == null ? new Uri(url, UriKind.Absolute) : new Uri(client.BaseAddress, url);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(client.Timeout);
        var transport = client;
        bool rangeRejected = false;
        for (var attempt = 1; ; attempt++)
        {
            var delay = TimeSpan.FromMilliseconds(500 * attempt);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri)
                {
                    Version = transport.DefaultRequestVersion,
                    VersionPolicy = transport.DefaultVersionPolicy
                };
                prepareRequest?.Invoke(request);
                if (rangeRejected)
                {
                    request.Headers.Range = null;
                    request.Headers.IfRange = null;
                }
                using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && request.Headers.Range != null && attempt < MaxAttempts)
                {
                    rangeRejected = true;
                    continue;
                }
                var retryAfter = response.Headers.RetryAfter;
                var serverDelay = retryAfter?.Delta ?? (retryAfter?.Date - DateTimeOffset.UtcNow);
                if (serverDelay > delay) delay = serverDelay.Value;
                response.EnsureSuccessStatusCode();
                return await read(response, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (attempt < MaxAttempts && !deadline.IsCancellationRequested &&
                delay <= TimeSpan.FromSeconds(10) && IsTransient(error))
            {
                if (IsHandshakeReset(error) && IsOfficialGiteeRequest(uri))
                    transport = tls12Client;
                Logger.Info("Repository request to {Host} failed ({Reason}). Starting attempt {Attempt}/{MaxAttempts} after {DelayMs} ms.",
                    uri.Host, error.GetBaseException().Message, attempt + 1, MaxAttempts, delay.TotalMilliseconds);
            }
            await Task.Delay(delay, deadline.Token).ConfigureAwait(false);
        }
    }

    public static Task<byte[]> GetBytesAsync(HttpClient client, Uri uri, int maximum, CancellationToken token) =>
        GetAsync(client, uri.AbsoluteUri, (content, ct) => ReadLimitedAsync(content, maximum, ct), token);

    private static async Task<byte[]> ReadLimitedAsync(HttpContent content, int maximum, CancellationToken token)
    {
        if (content.Headers.ContentLength > maximum) throw new InvalidDataException("Document is too large.");
        using var input = await content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + read > maximum) throw new InvalidDataException("Document is too large.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static bool IsHandshakeReset(Exception error) =>
        error is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } &&
        error.GetBaseException() is SocketException { SocketErrorCode: SocketError.ConnectionReset };

    private static bool IsTransient(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } status } => status is HttpStatusCode.RequestTimeout or
            HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
            HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        HttpRequestException e => e.HttpRequestError is HttpRequestError.ConnectionError or
            HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded || IsHandshakeReset(e),
        HttpIOException e => e.HttpRequestError == HttpRequestError.ResponseEnded,
        IOException e => e.GetBaseException() is SocketException,
        OperationCanceledException e => e.InnerException is TimeoutException,
        _ => false
    };

    private static bool IsOfficialGiteeRequest(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.Host == "gitee.com" &&
        (uri.AbsolutePath is "/ztmz/ztmz_audio_pkgs/raw/master/repo.json" or
            "/ztmz/game-mods/raw/master/repo.json" or "/ztmz/fonts/raw/master/repo.json" or
            "/ztmz/ztmz_pacenote/raw/master/autoupdate.json" or "/ztmz/ztmz_pacenote/raw/master/autoupdate_beta.json" ||
         uri.AbsolutePath.StartsWith("/ztmz/eawrc-cn-pak/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/ea_wrc_chinese_codrivers/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/avalonia_release/raw/master/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/avalonia_release/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/ztmz_championship/raw/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/api/v5/repos/ztmz/ztmz_championship/", StringComparison.Ordinal));
}
