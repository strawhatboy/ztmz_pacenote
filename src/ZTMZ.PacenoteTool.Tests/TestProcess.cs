using System.Diagnostics;

namespace ZTMZ.PacenoteTool.Tests;

internal static class TestProcess
{
    internal static Process StartPing(string processPath)
    {
        return Process.Start(new ProcessStartInfo
        {
            FileName = processPath,
            Arguments = "-t 127.0.0.1",
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
    }

    internal static async Task DeleteTestExecutableAsync(string path)
    {
        // Windows can briefly retain the image after the process has exited.
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException &&
                                       elapsed.Elapsed < TimeSpan.FromSeconds(2))
            {
                await Task.Delay(25);
            }
        }
    }

    internal static async Task StopProcessAsync(Process? process)
    {
        if (process == null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync();
        }
        finally
        {
            process.Dispose();
        }
    }
}
