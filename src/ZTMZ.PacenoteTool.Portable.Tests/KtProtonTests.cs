using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class KtProtonTests
{
    [Fact]
    public void ConcurrentGamesKeepTheirOwnPrefixAndProtonAndRediscoverVersionChanges()
    {
        var root = Directory.CreateTempSubdirectory("ztmz-kt-processes-").FullName;
        try
        {
            var games = KtProtonGame.All.Cast<ProtonGameIdentity>().Append(new("dr2", "dirtrally2", 690790)).ToArray();
            for (var index = 0; index < games.Length; ++index)
            {
                var game = games[index];
                var pid = 100 + index;
                var parent = 200 + index;
                var directory = Directory.CreateDirectory(Path.Combine(root, pid.ToString())).FullName;
                var launcher = Directory.CreateDirectory(Path.Combine(root, parent.ToString())).FullName;
                var prefix = Directory.CreateDirectory(Path.Combine(root, game.Id, "prefix")).FullName;
                var proton = Path.Combine(root, game.Id, "proton");
                File.WriteAllText(proton, "");
                File.WriteAllText(Path.Combine(directory, "comm"), game.Executable + ".exe");
                File.WriteAllText(Path.Combine(directory, "cmdline"), $"Z:\\Games\\{game.Executable}.exe\0");
                File.WriteAllText(Path.Combine(directory, "status"), $"PPid:\t{parent}\n");
                File.WriteAllText(Path.Combine(directory, "environ"), $"STEAM_COMPAT_DATA_PATH={prefix}\0SteamAppId={game.SteamId}\0");
                File.WriteAllText(Path.Combine(launcher, "comm"), "python3");
                File.WriteAllText(Path.Combine(launcher, "cmdline"), $"python3\0{proton}\0run\0{game.Executable}.exe\0");
            }
            foreach (var game in games)
            {
                var context = ProtonGameProcess.Find(root, game)!;
                Assert.Equal(game, context.Game);
                Assert.Equal(Path.Combine(root, game.Id, "prefix"), context.CompatData);
                Assert.Equal(Path.Combine(root, game.Id, "proton"), context.Proton);
            }
            var updated = Directory.CreateDirectory(Path.Combine(root, "new-version")).FullName;
            var updatedProton = Path.Combine(updated, "proton");
            File.WriteAllText(updatedProton, "");
            File.WriteAllText(Path.Combine(root, "201", "cmdline"), $"python3\0{updatedProton}\0run\0WRC9.exe\0");
            Assert.Equal(updatedProton, ProtonGameProcess.Find(root, KtProtonGame.Wrc9)!.Proton);
            Assert.Equal(Path.Combine(root, "wrc7", "proton"), ProtonGameProcess.Find(root, KtProtonGame.Wrc7)!.Proton);
            File.WriteAllText(Path.Combine(root, "101", "environ"), $"STEAM_COMPAT_DATA_PATH={root}\0SteamAppId=621830\0");
            Assert.Null(ProtonGameProcess.Find(root, KtProtonGame.Wrc9));
            // A running game can rename its main thread after entering a stage.
            File.WriteAllText(Path.Combine(root, "102", "comm"), "Kt-Main");
            Assert.Equal(102, ProtonGameProcess.Find(root, KtProtonGame.Generations)!.ProcessId);
            // Later launcher arguments cannot masquerade as the actual executable.
            File.WriteAllText(Path.Combine(root, "102", "comm"), "python3");
            File.WriteAllText(Path.Combine(root, "102", "cmdline"), $"python3\0{root}/wrcg/proton\0run\0WRCG.exe\0");
            Assert.Null(ProtonGameProcess.Find(root, KtProtonGame.Generations));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("wrc7")]
    [InlineData("wrc9")]
    [InlineData("wrcg")]
    public void ReconnectInvalidatesOldCallsAndKeepsLocalizedVoiceOnlyStatus(string id)
    {
        using var relay = new KtProtonSession(KtProtonGame.FromId(id), 50);
        var live = new KtProtonMessage("status") { Connected = true, TelemetryUnavailable = true };
        relay.ApplyStatus(live);
        var original = relay.ConnectionId;
        Assert.NotNull(original);
        relay.ApplyStatus(live with { Detail = "ready" });
        Assert.Same(original, relay.ConnectionId);
        Assert.Equal($"game.{id}.voiceOnly", relay.StatusKey);
        var result = relay.ConnectionResult(new("inject-result") { Succeeded = true, Detail = "Raw status" });
        Assert.True(result.MessageIsResourceKey);
        Assert.Equal(relay.StatusKey, result.Message);
        relay.ApplyStatus(live);
        Assert.NotSame(original, relay.ConnectionId);
        relay.ApplyStatus(live with { Connected = false });
        Assert.Null(relay.ConnectionId);
        relay.ApplyStatus(live with { TelemetryUnavailable = false });
        Assert.Equal($"game.{id}.connected", relay.StatusKey);
    }

    [Fact]
    public async Task SessionCapabilitiesSurviveProtonTransportWithoutAnActiveStage()
    {
        var status = await RoundTrip(new("status") { GameId = "wrc9", Detail = "ready", TelemetryUnavailable = true });
        Assert.True(status.TelemetryUnavailable);
        Assert.False(status.VoiceUnavailable);
        var other = await RoundTrip(new("status") { GameId = "wrc7", VoiceUnavailable = true });
        Assert.True(other.VoiceUnavailable);
        Assert.False(other.TelemetryUnavailable);
        using var relay = new KtProtonSession(KtProtonGame.Wrc7, 50);
        relay.ApplyStatus(other);
        Assert.Equal("game.wrc7.unsupportedVoice", relay.StatusKey);
        relay.ApplyStatus(await RoundTrip(other with { VoiceFailure = KtVoiceFailure.Definitions }));
        Assert.Equal("game.wrc7.voiceDefinitions", relay.StatusKey);
        Assert.True(relay.VoiceUnavailable);
        Assert.False(relay.TelemetryUnavailable);
        Assert.False(relay.Connected);
    }

    [Theory]
    [InlineData("wrc7")]
    [InlineData("wrc9")]
    public void VoiceOnlyRequiresEnabledConnectedAudioAndNoPriorStage(string id)
    {
        var session = new KtSessionStatus(KtProtonGame.FromId(id));
        session.SetCapabilities(KtVoiceFailure.None, noTelemetry: true);
        Assert.Equal($"game.{id}.voiceOnly", session.StatusKey(true, null));
        Assert.True(session.CanPlayWithoutTelemetry(true, true, GameState.Unknown));
        Assert.False(session.CanPlayWithoutTelemetry(false, true, GameState.Unknown));
        Assert.False(session.CanPlayWithoutTelemetry(true, false, GameState.Unknown));
        Assert.False(session.CanPlayWithoutTelemetry(true, true, GameState.Paused));
        Assert.False(session.CanPlayWithoutTelemetry(true, true, GameState.RaceEnd));

        session.SetCapabilities(KtVoiceFailure.Unsupported, noTelemetry: false);
        Assert.Equal($"game.{id}.unsupportedVoice", session.StatusKey(false, null));
        Assert.False(session.CanPlayWithoutTelemetry(true, true, GameState.Unknown));

        session.Reset();
        Assert.True(session.CanPlayWithoutTelemetry(true, true, GameState.Unknown));
        session.ObserveTelemetry();
        Assert.False(session.CanPlayWithoutTelemetry(true, true, GameState.Unknown));
        Assert.Equal($"game.{id}.connected", session.StatusKey(true, null));
    }

    [Fact]
    public async Task RelayConfigurationCarriesTheSelectedPollingInterval()
    {
        var setup = await RoundTrip(new("configure") { GameId = "wrc9", PollIntervalMilliseconds = 125 });
        Assert.Equal(125, setup.PollIntervalMilliseconds);
        Assert.Null((await RoundTrip(new("configure"))).PollIntervalMilliseconds);
    }

    [Fact]
    public async Task Wrc9SnapshotPreservesVehicleDamageAndVerifiedResult()
    {
        var snapshot = new Wrc9Snapshot("race", "stage", "car", "class", 1200)
        {
            PenaltyMilliseconds = 200, ResultMilliseconds = 1400,
            NativeResult = new(10, 20, true, true, false, true, false),
            Telemetry = new() { Speed = 101.5f, RPM = 6500, CarDamage = CarDamageSnapshot.Unavailable("wrc9") }
        };
        var result = await RoundTrip(new("snapshot") { GameId = "wrc9", Wrc9Snapshot = snapshot });
        Assert.Equal("wrc9", result.GameId);
        Assert.Null(result.Snapshot);
        Assert.Equal(snapshot.NativeResult, result.Wrc9Snapshot!.NativeResult);
        Assert.Equal(1400, result.Wrc9Snapshot.ResultMilliseconds);
        Assert.Equal(101.5f, result.Wrc9Snapshot.Telemetry.Speed);
        Assert.Equal("wrc9", result.Wrc9Snapshot.Telemetry.CarDamage!.Source);
    }

    [Fact]
    public async Task GenerationsMetadataKeepsOptionalChannelsAndClearsOnDisconnectOrExpiry()
    {
        var snapshot = new WrcGenerationsSessionSnapshot("race", "stage", "car", "WRC", false, 1000, 0,
            new(20, 1000, 300)) { ShiftWarningRpm = 6500 };
        var frame = new KtProtonGenerationsFrame(snapshot, 0.75f, CarDamageSnapshot.Unavailable("wrcg"),
            new("wrcg", DateTimeOffset.UtcNow) { BatteryChargeFraction = 0.5f, BoostActive = true })
        {
            Telemetry = new(new GameData { LapDistance = 560.25f, LapTime = 12.5f, RPM = 5500 }, 12.5f)
        };
        var result = await RoundTrip(new("snapshot") { GameId = "wrcg", Generations = frame });
        Assert.Equal(560.25f, result.Generations!.Telemetry!.Data.LapDistance);
        Assert.Equal(5500f, result.Generations.Telemetry.Data.RPM);
        Assert.Equal(12.5f, result.Generations.Telemetry.FinishTime);
        long time = 100;
        using var source = new KtProtonGenerationsSource(() => time);
        source.Update(result.Generations);
        Assert.Equal(snapshot, source.Read());
        Assert.Equal(0.75f, source.ReadHandBrake());
        Assert.Equal(0.5f, source.ReadHybrid(20)!.BatteryChargeFraction);
        Assert.Equal("wrcg", source.ReadDamage(20)!.Source);
        Assert.Null(source.ReadHybrid(21));
        Assert.Null(source.ReadDamage(21));
        time += 2000;
        Assert.Null(source.Read());
        Assert.Null(source.ReadHandBrake());
        Assert.Null(source.ReadHybrid(20));
        source.Update(frame);
        Assert.NotNull(source.Read());
        source.Update(null);
        Assert.Null(source.Read());
        Assert.Null(source.ReadDamage(20));
    }

    [Fact]
    public async Task AuthenticatedRelayMustMatchTheRequestedGame()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accept = KtProtonSession.AcceptAuthenticatedAsync(listener, "secret", timeout.Token, "wrc9");
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using (var wrong = new TcpClient())
        {
            await wrong.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            await KtProtonProtocol.WriteAsync(wrong.GetStream(), new("hello") { Token = "secret", GameId = "wrcg" }, timeout.Token);
            Assert.Equal(0, await wrong.GetStream().ReadAsync(new byte[1], timeout.Token));
            Assert.False(accept.IsCompleted);
        }
        using var correct = new TcpClient();
        await correct.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
        await KtProtonProtocol.WriteAsync(correct.GetStream(), new("hello") { Token = "secret", GameId = "wrc9" }, timeout.Token);
        using var connected = await accept;
        Assert.True(connected.Connected);
    }

    private static async Task<KtProtonMessage> RoundTrip(KtProtonMessage message)
    {
        using var stream = new MemoryStream();
        await KtProtonProtocol.WriteAsync(stream, message, default);
        stream.Position = 0;
        return await KtProtonProtocol.ReadAsync(stream, default);
    }
}
