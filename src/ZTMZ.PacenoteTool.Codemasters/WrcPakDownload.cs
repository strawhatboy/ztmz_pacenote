using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.IO.Compression;
using System.Security.Cryptography;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

/// <summary>A volume is a slice of one Brotli stream, not an independently compressed file.</summary>
internal static class WrcPakDownload
{
    internal static async Task ExtractAsync(HttpClient http, string cache, GameModDefinition mod,
        string destination, IProgress<GameModOperationProgress>? progress, CancellationToken token)
    {
        var pak = mod.Pak!;
        Directory.CreateDirectory(cache);
        long received = 0, total = pak.Volumes.Sum(volume => volume.SizeBytes);
        // Store the joined stream on disk to bound memory even for multi-hundred-MB voice packs.
        string joined = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".br");
        await using var compressed = new FileStream(joined, FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        foreach (var volume in pak.Volumes)
        {
            string path = Path.Combine(cache, volume.Sha256.ToUpperInvariant());
            if (!File.Exists(path) || new FileInfo(path).Length != volume.SizeBytes ||
                !await HasHashAsync(path, volume.Sha256, token))
            {
                var temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    await RepositoryHttpReader.GetAsync(http, volume.Url.AbsoluteUri, async (content, ct) =>
                    {
                        using var input = await content.ReadAsStreamAsync(ct);
                        using var output = File.Create(temp);
                        try
                        {
                            await CopyAsync(input, output, volume.SizeBytes, count =>
                                progress?.Report(new((double)(received + count) / total, "gameMods.progress.downloading")), ct);
                        }
                        catch (EndOfStreamException error)
                        {
                            throw new HttpIOException(HttpRequestError.ResponseEnded, error.Message, error);
                        }
                        return true;
                    }, token);
                    if (!await HasHashAsync(temp, volume.Sha256, token))
                        throw new InvalidDataException("SHA-256 mismatch: " + volume.Url.Segments.Last());
                    File.Move(temp, path, true);
                }
                finally { File.Delete(temp); }
            }
            using var part = File.OpenRead(path);
            await part.CopyToAsync(compressed, token);
            received += volume.SizeBytes;
            progress?.Report(new((double)received / total, "gameMods.progress.downloading"));
        }
        compressed.Position = 0;
        progress?.Report(new(null, "gameMods.progress.verifying"));
        using var decoder = new BrotliStream(compressed, CompressionMode.Decompress, true);
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await CopyAsync(decoder, output, pak.SizeBytes, null, token);
        if (!await HasHashAsync(destination, mod.Sha256, token))
            throw new InvalidDataException("PAK SHA-256 mismatch: " + pak.FileName);
    }

    internal static async Task<bool> HasHashAsync(string path, string hash, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task CopyAsync(Stream input, Stream output, long expected, Action<long>? progress, CancellationToken token)
    {
        byte[] buffer = new byte[131072];
        long total = 0, lastReport = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            total += count;
            if (total > expected) throw new InvalidDataException("Mod exceeds its declared size.");
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            if (total - lastReport >= 524288)
            {
                progress?.Invoke(total);
                lastReport = total;
            }
        }
        if (total != expected) throw new EndOfStreamException("Incomplete Mod download or PAK.");
    }
}
