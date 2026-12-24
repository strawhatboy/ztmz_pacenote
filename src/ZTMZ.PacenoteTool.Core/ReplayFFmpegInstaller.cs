using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using SharpSevenZip;

namespace ZTMZ.PacenoteTool.Core;

public static class ReplayFFmpegInstaller
{
    private const string Version = "2025-02-06";
    public const string Url = $"https://gitee.com/ztmz/opensource_tools/releases/download/ffmpeg/ffmpeg-{Version}.7z";
    private const string ArchiveHash = "2108CBCA7BE30ECDB0CAA08D8A8DDDACA8D26E47280543E42FE3F96C139D59B3";

    public static bool IsConfigured(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try
        {
            var binary = new FileInfo(Path.Combine(folder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"));
            return binary.Exists && binary.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static string Install(string archive, string toolsFolder, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var file = File.OpenRead(archive);
        if (Convert.ToHexString(SHA256.HashData(file)) != ArchiveHash)
            throw new InvalidDataException("FFmpeg archive checksum mismatch.");

        cancellationToken.ThrowIfCancellationRequested();
        var stage = Path.Combine(toolsFolder, $".ffmpeg-{Guid.NewGuid():N}");
        var target = Path.Combine(toolsFolder, $"ffmpeg-{Version}");
        Directory.CreateDirectory(stage);
        try
        {
            using (var extractor = new SharpSevenZipExtractor(archive) { PreserveDirectoryStructure = true })
                extractor.ExtractArchive(stage);

            var extracted = Path.Combine(stage, "ffmpeg");
            foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe" })
            {
                var binary = new FileInfo(Path.Combine(extracted, "bin", name));
                if (!binary.Exists || binary.Length == 0) throw new InvalidDataException(name);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Keep the previous installation intact until the replacement is ready.
            var backup = stage + ".previous";
            if (Directory.Exists(target)) Directory.Move(target, backup);
            try
            {
                Directory.Move(extracted, target);
            }
            catch
            {
                if (Directory.Exists(backup)) Directory.Move(backup, target);
                throw;
            }
            TryClean(backup);
            return Path.Combine(target, "bin");
        }
        finally
        {
            TryClean(stage);
        }
    }

    private static void TryClean(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
