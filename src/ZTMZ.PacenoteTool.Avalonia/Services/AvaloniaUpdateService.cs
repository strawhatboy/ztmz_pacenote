using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal sealed record AvaloniaUpdate(Version Version, Uri Package, long Size, string Sha256, Uri Changelog);

internal sealed class AvaloniaUpdateService(HttpClient http)
{
    private const string Repository = "https://gitee.com/ztmz/avalonia_release/";
    private const string Raw = Repository + "raw/master/";

    public async Task<AvaloniaUpdate?> CheckAsync(Version installed, bool beta, string platform, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var uri = new Uri(Raw + (beta ? "autoupdate_beta.json" : "autoupdate.json"));
        var bytes = await RepositoryHttpReader.GetBytesAsync(http, uri, 65536, timeout.Token);
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
            root.GetProperty("channel").GetString() != (beta ? "beta" : "stable"))
            throw new InvalidDataException("Unexpected Avalonia release feed.");
        if (!root.GetProperty("platforms").TryGetProperty(platform, out var asset))
            return null;
        var version = Version.Parse(root.GetProperty("version").GetString()!);
        if (version <= installed) return null;
        var tag = root.GetProperty("tag").GetString();
        var package = new Uri(asset.GetProperty("url").GetString()!);
        var suffix = platform == "win-x64" ? "-win-x64-setup.exe" : "-linux-x64.AppImage";
        var expected = new Uri($"{Repository}releases/download/{Uri.EscapeDataString(tag!)}/ZTMZ-PacenoteTool-Avalonia-{version}{suffix}");
        var hash = asset.GetProperty("sha256").GetString();
        var size = asset.GetProperty("sizeBytes").GetInt64();
        if (package != expected || size <= 0 || hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid Avalonia release package.");
        return new(version, package, size, hash, new Uri(Raw + (beta ? "更新记录beta.txt" : "更新记录.txt")));
    }

    public async Task<string> ReadNotesAsync(AvaloniaUpdate update, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        return System.Text.Encoding.UTF8.GetString(await RepositoryHttpReader.GetBytesAsync(http, update.Changelog, 512 * 1024, timeout.Token));
    }

    // Stage beside the destination so Linux can replace a running AppImage with one rename.
    public async Task<string> DownloadAsync(AvaloniaUpdate update, string directory, string extension,
        IProgress<double> progress, CancellationToken token)
    {
        var path = Path.Combine(directory, $"ztmz-update-{Guid.NewGuid():N}{extension}");
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true);
            EntityTagHeaderValue? entityTag = null;
            var buffer = new byte[81920];
            void PrepareRequest(HttpRequestMessage request)
            {
                request.Headers.AcceptEncoding.ParseAdd("identity");
                if (output.Position == 0 || output.Position == update.Size) return;
                request.Headers.Range = new RangeHeaderValue(output.Position, null);
                if (entityTag is { IsWeak: false }) request.Headers.IfRange = new RangeConditionHeaderValue(entityTag);
            }

            await RepositoryHttpReader.GetResponseAsync(http, update.Package.AbsoluteUri, PrepareRequest, async (response, ct) =>
            {
                var content = response.Content;
                var end = update.Size;
                if (response.StatusCode == HttpStatusCode.PartialContent)
                {
                    var range = content.Headers.ContentRange;
                    if (output.Position == 0 || range?.From != output.Position || range.To is not long last ||
                        !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                        (range.Length.HasValue && range.Length != update.Size) || last >= update.Size ||
                        (entityTag is { IsWeak: false } && response.Headers.ETag is { } received && !entityTag.Equals(received)))
                        throw new InvalidDataException("Invalid update package byte range.");
                    end = last + 1;
                }
                else if (response.StatusCode == HttpStatusCode.OK)
                {
                    // A server may ignore Range or return the whole file when If-Range no longer matches.
                    if (output.Position > 0) progress.Report(0);
                    output.SetLength(0);
                    entityTag = response.Headers.ETag;
                }
                else throw new InvalidDataException("Unexpected update package response.");

                if (content.Headers.ContentLength is long length && length != end - output.Position)
                    throw new InvalidDataException("Unexpected update package size.");
                using var input = await content.ReadAsStreamAsync(ct);
                long reported = -1;
                int count;
                while ((count = await input.ReadAsync(buffer, ct)) > 0)
                {
                    if (count > end - output.Position) throw new InvalidDataException("Unexpected update package size.");
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                    var percent = (long)(100d * output.Position / update.Size);
                    if (percent != reported) { progress.Report(percent); reported = percent; }
                }
                if (output.Position < update.Size)
                    throw new HttpIOException(HttpRequestError.ResponseEnded, "Update download ended before the package was complete.");
                return true;
            }, token);
            output.Position = 0;
            var digest = await SHA256.HashDataAsync(output, token);
            if (!Convert.ToHexString(digest).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update package verification failed.");
            return path;
        }
        catch
        {
            ZTMZ.PacenoteTool.Core.TemporaryFileDownloadService.TryDelete(path);
            throw;
        }
    }

    public static void ReplaceAppImage(string stagedPath, string installedPath)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        var mode = File.Exists(installedPath) ? File.GetUnixFileMode(installedPath) : UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(stagedPath, (mode & (UnixFileMode)0x1ff) | UnixFileMode.UserExecute);
        File.Move(stagedPath, installedPath, overwrite: true);
    }
}
