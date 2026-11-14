using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.AC;
using ZTMZ.PacenoteTool.KT;
using ZTMZ.PacenoteTool.Codemasters;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class ProtonRelayTransportTests
{
    [Fact]
    public async Task MalformedClientDoesNotConsumeTheAuthenticatedHelpersSlot()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var secret = ProtonRelayTransport.CreateToken();
        var accept = ProtonRelayTransport.AcceptAuthenticatedAsync(listener, secret, ProtonOverlayProtocol.ReadAsync,
            hello => hello.Command == "hello", hello => hello.Token, timeout.Token);
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        using (var malformed = new TcpClient())
        {
            await malformed.ConnectAsync(endpoint, timeout.Token);
            await malformed.GetStream().WriteAsync(new byte[] { 0, 0, 0, 1, (byte)'{' }, timeout.Token);
            Assert.Equal(0, await malformed.GetStream().ReadAsync(new byte[1], timeout.Token));
        }
        using var valid = new TcpClient();
        await valid.ConnectAsync(endpoint, timeout.Token);
        await ProtonOverlayProtocol.WriteAsync(valid.GetStream(), new("hello") { Token = secret }, timeout.Token);
        using var accepted = await accept;
        Assert.True(accepted.NoDelay);
        await ProtonOverlayProtocol.WriteAsync(accepted.GetStream(), new("status") { Rendering = true }, timeout.Token);
        Assert.True((await ProtonOverlayProtocol.ReadAsync(valid.GetStream(), timeout.Token)).Rendering);
    }

    [Fact]
    public async Task HelperExitCancelsPendingAcceptWithoutWaitingForStartupDeadline()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "exit", "7" }, CreateNoWindow = true }
            : new ProcessStartInfo("/bin/false");
        using var helper = Process.Start(start)!;
        var cancelled = false;
        async Task<TcpClient> Accept(CancellationToken token)
        {
            try { await Task.Delay(Timeout.Infinite, token); return null!; }
            finally { cancelled = true; }
        }
        await Assert.ThrowsAsync<IOException>(() => ProtonRelayTransport.AcceptUntilExitAsync(
            Accept, helper, TimeSpan.FromSeconds(30), default).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(cancelled);
    }

    [Fact]
    public void EveryMigratedProviderUsesTheCatalogIdentityAndOverlayCapability()
    {
        IGame[] games = [new DirtRally2(), new Wrc7(), new Wrc9(), new WrcGenerations(), new ACRally()];
        foreach (var game in games)
        {
            var identity = ProtonGameCatalog.Find(((ISteamGameIdentity)game).SteamApplicationId)!;
            Assert.True(identity.MatchesExecutable(game.Executable));
            Assert.Same(identity, ProtonOverlayProtocol.GetGame(identity.SteamId));
        }
        Assert.False(ProtonGameCatalog.EaWrc.SupportsInGameOverlay);
        Assert.Null(ProtonOverlayProtocol.GetGame(ProtonGameCatalog.EaWrc.SteamId));
        Assert.Equal(ProtonGameCatalog.All.Count, ProtonGameCatalog.All.Select(game => game.SteamId).Distinct().Count());
    }
}
