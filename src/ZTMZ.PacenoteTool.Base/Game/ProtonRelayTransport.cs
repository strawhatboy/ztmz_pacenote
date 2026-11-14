#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base.Game;

public static class ProtonRelayTransport
{
    public static string CreateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static async Task<TcpClient> AcceptAuthenticatedAsync<T>(TcpListener listener, string secret,
        Func<Stream, CancellationToken, Task<T>> read, Func<T, bool> isHello, Func<T, string?> getToken,
        CancellationToken token)
    {
        var expected = Encoding.UTF8.GetBytes(secret);
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                var hello = await read(client.GetStream(), deadline.Token).ConfigureAwait(false);
                var supplied = getToken(hello);
                if (!isHello(hello) || supplied is null || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(supplied), expected)) throw new InvalidDataException("Proton relay authentication failed.");
                client.NoDelay = true;
                return client;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or OperationCanceledException)
            {
                client.Dispose();
                token.ThrowIfCancellationRequested();
            }
            catch { client.Dispose(); throw; }
        }
    }

    public static async Task<TcpClient> AcceptUntilExitAsync(Func<CancellationToken, Task<TcpClient>> accept,
        Process helper, TimeSpan timeout, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        var connection = accept(deadline.Token);
        var exited = helper.WaitForExitAsync(deadline.Token);
        var transferred = false;
        try
        {
            if (await Task.WhenAny(connection, exited).ConfigureAwait(false) == exited)
            {
                await exited.ConfigureAwait(false);
                throw new IOException($"Proton relay exited before connecting (exit code {helper.ExitCode}).");
            }
            var client = await connection.ConfigureAwait(false);
            transferred = true;
            return client;
        }
        finally
        {
            deadline.Cancel();
            // Observe both tasks, including a client accepted concurrently with helper exit.
            try { await exited.ConfigureAwait(false); } catch (OperationCanceledException) { }
            if (!transferred)
                try { using var unused = await connection.ConfigureAwait(false); } catch (Exception) { }
        }
    }

    /// <summary>Close the socket before waiting. Only the owned helper may be terminated, never the game tree.</summary>
    public static async Task WaitForHelperExitAsync(Process helper, TimeSpan grace, bool terminateOnTimeout = true)
    {
        if (helper.HasExited) return;
        try { await helper.WaitForExitAsync().WaitAsync(grace).ConfigureAwait(false); }
        catch (TimeoutException) when (terminateOnTimeout)
        {
            try { helper.Kill(); } catch (InvalidOperationException) { }
            await helper.WaitForExitAsync().WaitAsync(grace).ConfigureAwait(false);
        }
        catch (TimeoutException) { }
    }
}
