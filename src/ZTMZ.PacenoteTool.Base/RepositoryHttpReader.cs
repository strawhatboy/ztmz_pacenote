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
        GetDocumentAsync(client, url, read, 1024 * 1024, token);

    public static bool IsOfficialRawFile(Uri uri) => GiteeRepositoryFile.FromRawUri(uri) != null;

    // Keep streaming downloads on their original transport. For repository documents, feed
    // the decoded contents to the same parser, with one timeout covering both routes.
    internal static async Task<T> GetDocumentAsync<T>(HttpClient client, string url,
        Func<HttpContent, CancellationToken, Task<T>> read, int maximum, CancellationToken token,
        HttpClient? tls12Client = null)
    {
        tls12Client ??= Tls12Client;
        var uri = client.BaseAddress == null ? new Uri(url, UriKind.Absolute) : new Uri(client.BaseAddress, url);
        var file = GiteeRepositoryFile.FromRawUri(uri);
        if (file == null)
            return await GetAsync(client, url, read, token, tls12Client).ConfigureAwait(false);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(client.Timeout);
        try
        {
            return await GetAsync(client, url, read, deadline.Token, tls12Client).ConfigureAwait(false);
        }
        catch (Exception ex) when (!deadline.IsCancellationRequested && IsTransient(ex))
        {
            Logger.Info(ex, "Raw repository file unavailable. Trying the Gitee contents API for {Path}.", file.Path);
            // Allow for base64 expansion and JSON metadata. The decoded file retains its original limit.
            int envelopeLimit = (int)Math.Min(int.MaxValue, 2L * maximum + 8192);
            // Only the contents URL derived from an accepted raw file inherits its TLS retry policy.
            var response = await GetResponseAsync(client, file.ContentsUri.AbsoluteUri, null,
                (message, ct) => ReadLimitedAsync(message.Content, envelopeLimit, ct),
                deadline.Token, tls12Client, officialContents: true).ConfigureAwait(false);
            using var content = new ByteArrayContent(file.Decode(response, maximum));
            return await read(content, deadline.Token).ConfigureAwait(false);
        }
    }

    internal static Task<T> GetAsync<T>(HttpClient client, string url,
        Func<HttpContent, CancellationToken, Task<T>> read, CancellationToken token, HttpClient tls12Client) =>
        GetResponseAsync(client, url, null, (response, ct) => read(response.Content, ct), token, tls12Client);

    public static Task<T> GetResponseAsync<T>(HttpClient client, string url, Action<HttpRequestMessage> prepareRequest,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken token) =>
        GetResponseAsync(client, url, prepareRequest, read, token, Tls12Client);

    private static async Task<T> GetResponseAsync<T>(HttpClient client, string url, Action<HttpRequestMessage>? prepareRequest,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken token, HttpClient tls12Client,
        bool officialContents = false)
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
                if (IsHandshakeDisconnect(error) && (officialContents || IsOfficialGiteeRequest(uri)))
                    transport = tls12Client;
                Logger.Info("Repository request to {Host} failed ({Reason}). Starting attempt {Attempt}/{MaxAttempts} after {DelayMs} ms.",
                    uri.Host, error.GetBaseException().Message, attempt + 1, MaxAttempts, delay.TotalMilliseconds);
            }
            await Task.Delay(delay, deadline.Token).ConfigureAwait(false);
        }
    }

    public static Task<byte[]> GetBytesAsync(HttpClient client, Uri uri, int maximum, CancellationToken token) =>
        GetDocumentAsync(client, uri.AbsoluteUri, (content, ct) => ReadLimitedAsync(content, maximum, ct), maximum, token);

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

    // SslStream can report a transport failure as EOF, a socket error or a
    // timeout. Never retry a rejected certificate or an explicit cancellation.
    private static bool IsHandshakeDisconnect(Exception error)
    {
        if (error is not HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError })
            return false;
        bool transportFailure = false;
        for (var cause = error.InnerException; cause != null; cause = cause.InnerException)
        {
            if (cause is AuthenticationException or OperationCanceledException) return false;
            if (cause is IOException or SocketException or TimeoutException) transportFailure = true;
        }
        return transportFailure;
    }

    private static bool IsTransient(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } status } => status is HttpStatusCode.RequestTimeout or
            HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
            HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        HttpRequestException e => e.HttpRequestError is HttpRequestError.ConnectionError or
            HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded || IsHandshakeDisconnect(e),
        HttpIOException e => e.HttpRequestError == HttpRequestError.ResponseEnded,
        IOException e => e.GetBaseException() is SocketException,
        OperationCanceledException e => e.InnerException is TimeoutException,
        _ => false
    };

    private static bool IsOfficialGiteeRequest(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.Host == "gitee.com" &&
        (IsOfficialRawFile(uri) ||
         uri.AbsolutePath.StartsWith("/ztmz/eawrc-cn-pak/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/ea_wrc_chinese_codrivers/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/ztmz/avalonia_release/releases/download/", StringComparison.Ordinal) ||
         uri.AbsolutePath.StartsWith("/api/v5/repos/ztmz/ztmz_championship/", StringComparison.Ordinal));
}
