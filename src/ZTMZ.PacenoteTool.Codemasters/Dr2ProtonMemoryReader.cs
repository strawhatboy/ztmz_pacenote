using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed class Dr2ProtonMemoryReader : IDr2SupplementalReader
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly object gate = new();
    private readonly Dr2ProtonSnapshotCache cache;
    private readonly Task worker;
    private float idle, maximum;
    private bool disposed;
    public string? Error { get; private set; }
    public bool Verified => cache.Current?.Verified == true;
    private readonly int pollInterval;
    public Dr2ProtonMemoryReader(int pollInterval = 50)
    {
        this.pollInterval = pollInterval;
        cache = new(pollInterval: pollInterval);
        worker = Task.Run(RunAsync);
    }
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
                    var secret = ProtonRelayTransport.CreateToken();
                    using var process = context.Start(payload.RelayPath, ((IPEndPoint)listener.LocalEndpoint).Port, secret);
                    try
                    {
                        using var client = await ProtonRelayTransport.AcceptUntilExitAsync(
                            deadline => AcceptAuthenticatedAsync(listener, secret, deadline), process, TimeSpan.FromSeconds(45), token);
                        listener.Stop();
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
                            await Task.Delay(pollInterval, token);
                        }
                    }
                    finally
                    {
                        cache.Update(null);
                        await ProtonRelayTransport.WaitForHelperExitAsync(process, TimeSpan.FromSeconds(3));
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
    internal static Task<TcpClient> AcceptAuthenticatedAsync(TcpListener listener, string secret, CancellationToken token) =>
        ProtonRelayTransport.AcceptAuthenticatedAsync(listener, secret, Dr2ProtonProtocol.ReadAsync,
            hello => hello.Kind == "hello", hello => hello.Token, token);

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
