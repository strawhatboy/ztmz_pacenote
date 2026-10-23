using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class Dr2ProtonMemoryReader : IDr2SupplementalReader
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly object gate = new();
    private readonly Dr2ProtonSnapshotCache cache = new();
    private readonly Task worker;
    private float idle, maximum;
    private bool disposed;
    public string? Error { get; private set; }
    public bool Verified => cache.Current?.Verified == true;
    public Dr2ProtonMemoryReader() => worker = Task.Run(RunAsync);
    public Dr2StartLightsSnapshot? ReadStartLights() => cache.Current?.Lights;
    public Dr2RaceStateSnapshot? ReadRaceState() => cache.Current?.Race;
    public Dr2VehicleTelemetry? Read(float idle, float maximum)
    {
        lock (gate) { this.idle = idle; this.maximum = maximum; }
        return cache.Vehicle(idle, maximum);
    }
    private async Task RunAsync()
    {
        var token = lifetime.Token;
        var logger = NLog.LogManager.GetCurrentClassLogger();
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (!File.Exists(Dr2ProtonProtocol.RelayPath)) throw new FileNotFoundException("DR2 Proton helper missing; rebuild with build/build-linux-avalonia.sh.");
                    var context = ProtonGameProcess.Find(game: Dr2ProtonProtocol.Game);
                    if (context is null) { await Task.Delay(1000, token); continue; }
                    // Stage only this self-contained helper, even when its directory
                    // is not visible inside Steam's mount namespace.
                    using var payload = ProtonRelayPayload.Prepare(Dr2ProtonProtocol.RelayPath, context.GameRoot,
                        Path.GetDirectoryName(Dr2ProtonProtocol.RelayPath));
                    using var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    using var process = context.Start(payload.RelayPath, ((IPEndPoint)listener.LocalEndpoint).Port, secret);
                    try
                    {
                        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
                        startup.CancelAfter(TimeSpan.FromSeconds(45));
                        var accept = AcceptAuthenticatedAsync(listener, secret, startup.Token);
                        var exited = process.WaitForExitAsync(startup.Token);
                        if (await Task.WhenAny(accept, exited) == exited && !startup.IsCancellationRequested)
                        {
                            startup.Cancel();
                            try { using var unused = await accept; } catch (OperationCanceledException) { }
                            throw new IOException($"DR2 relay exited before connecting ({process.ExitCode}).");
                        }
                        using var client = await accept;
                        startup.Cancel(); listener.Stop();
                        var stream = client.GetStream();
                        logger.Info("DR2 Proton supplemental reader connected.");
                        var previousError = "";
                        while (!token.IsCancellationRequested)
                        {
                            Dr2ProtonFrame request;
                            lock (gate) request = new("read") { Idle = idle, Maximum = maximum };
                            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                            deadline.CancelAfter(TimeSpan.FromSeconds(5));
                            await Dr2ProtonProtocol.WriteAsync(stream, request, deadline.Token);
                            var response = await Dr2ProtonProtocol.ReadAsync(stream, deadline.Token);
                            if (response.Kind != "snapshot") throw new InvalidDataException("Unexpected DR2 relay response.");
                            Error = response.Error;
                            if (Error is not null && Error != previousError) logger.Warn("DR2 Proton: {0}", Error);
                            previousError = Error;
                            cache.Update(response);
                            await Task.Delay(50, token);
                        }
                    }
                    finally
                    {
                        cache.Update(null);
                        if (!process.HasExited)
                        {
                            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
                            catch (TimeoutException) { try { process.Kill(); } catch (InvalidOperationException) { } }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    Error = error.Message;
                    logger.Warn(error, "DR2 supplemental relay disconnected; UDP remains available.");
                }
                finally { cache.Update(null); }
                await Task.Delay(2000, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { cache.Update(null); }
    }
    internal static async Task<TcpClient> AcceptAuthenticatedAsync(TcpListener listener, string secret, CancellationToken token)
    {
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var hello = await Dr2ProtonProtocol.ReadAsync(client.GetStream(), timeout.Token);
                if (hello.Kind != "hello" || hello.Token is null || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(hello.Token), Encoding.UTF8.GetBytes(secret))) throw new InvalidDataException("DR2 relay authentication failed.");
                client.NoDelay = true;
                return client;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
            { client.Dispose(); token.ThrowIfCancellationRequested(); }
            catch { client.Dispose(); throw; }
        }
    }
    internal Task Completion => worker;
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            _ = worker.ContinueWith(_ => lifetime.Dispose(), TaskScheduler.Default);
        }
    }
}
