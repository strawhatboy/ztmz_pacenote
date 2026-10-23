using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Platform.Linux;

/// <summary>One authenticated control helper in the active game's own Proton runtime.</summary>
public sealed class ProtonOverlaySession : IAsyncDisposable
{
    public static string RelayPath => Path.Combine(AppContext.BaseDirectory, "native-dashboard", "proton", "ZTMZ.Overlay.ProtonRelay.exe");
    public static bool BundleAvailable => File.Exists(RelayPath) && File.Exists(Path.Combine(Path.GetDirectoryName(RelayPath)!, "ztmz_dashboard_overlay.dll"));
    private Process? helper;
    private ProtonRelayPayload? payload;
    private TcpClient? client;
    private bool startSent;
    private int gameProcessId;

    public static OverlayBackendDecision Decide(OverlayDisplayBackend requested, IGame? game)
    {
        var decision = OverlayBackendPolicy.Evaluate(requested, game, isWindows: true, hostIntegrationAvailable: BundleAvailable);
        if (!decision.CanAttachInGame) return decision;
        return game is ISteamGameIdentity identity && ProtonOverlayProtocol.GetGame(identity.SteamApplicationId) is not null
            ? decision : new(requested, OverlayDisplayBackend.SeparateWindow, "overlayBackend.platformUnavailable", false);
    }

    public static bool IsGameReady(IGame game) => game is ISteamGameIdentity steam &&
        ProtonOverlayProtocol.GetGame(steam.SteamApplicationId) is { } identity && ProtonGameProcess.Find(game: identity) != null;

    public async Task<ProtonOverlayMessage> StartAsync(IGame game, int dashboardPort)
    {
        var identity = game is ISteamGameIdentity steam ? ProtonOverlayProtocol.GetGame(steam.SteamApplicationId) : null;
        if (identity is null || !BundleAvailable) throw new NotSupportedException("No Proton overlay bundle/support for this game.");
        var proton = ProtonGameProcess.Find(game: identity);
        if (proton is null) throw new IOException("The active Proton game exited before dashboard attachment.");
        // Activity detection can report Steam's launcher PID. Find the actual
        // executable and its prefix, as the telemetry bridges do.
        gameProcessId = proton.ProcessId;
        payload = ProtonRelayPayload.Prepare(RelayPath, proton.GameRoot, Path.GetDirectoryName(RelayPath));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        helper = proton.Start(payload.RelayPath, ((IPEndPoint)listener.LocalEndpoint).Port, token);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        // Reject unauthenticated loopback connections without consuming the helper's slot.
        while (true)
        {
            var candidate = await listener.AcceptTcpClientAsync(deadline.Token).ConfigureAwait(false);
            try
            {
                using var helloDeadline = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                helloDeadline.CancelAfter(TimeSpan.FromSeconds(2));
                var hello = await ProtonOverlayProtocol.ReadAsync(candidate.GetStream(), helloDeadline.Token).ConfigureAwait(false);
                if (hello.Command == "hello" && hello.Token == token) { client = candidate; client.NoDelay = true; break; }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException) { }
            candidate.Dispose();
        }
        startSent = true;
        return await SendAsync(new("start") { Port = dashboardPort }).ConfigureAwait(false);
    }

    public Task<ProtonOverlayMessage> QueryAsync() => SendAsync(new("status"));

    private async Task<ProtonOverlayMessage> SendAsync(ProtonOverlayMessage request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(request.Command == "start" ? 30 : 15));
        var stream = client?.GetStream() ?? throw new IOException("Overlay helper is disconnected.");
        await ProtonOverlayProtocol.WriteAsync(stream, request, timeout.Token).ConfigureAwait(false);
        var result = await ProtonOverlayProtocol.ReadAsync(stream, timeout.Token).ConfigureAwait(false);
        if (result.Command != request.Command) throw new InvalidDataException("Unexpected overlay response.");
        if (!string.IsNullOrEmpty(result.Error)) throw new IOException(result.Error);
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (startSent && Directory.Exists($"/proc/{gameProcessId}"))
            {
                var result = await SendAsync(new("stop")).ConfigureAwait(false);
                if (result.Started) throw new IOException("The in-game renderer did not acknowledge Stop.");
                startSent = false;
            }
        }
        finally
        {
            client?.Dispose(); client = null;
            if (helper is not null)
            {
                try { await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false); }
                catch (TimeoutException) { /* The helper has its own deadline and Stop cleanup. */ }
                helper.Dispose(); helper = null;
            }
            payload?.Dispose(); payload = null;
        }
    }
}
