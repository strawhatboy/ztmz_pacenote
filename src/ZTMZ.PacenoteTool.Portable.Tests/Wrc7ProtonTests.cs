using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class Wrc7ProtonTests
{
    [Fact]
    public async Task SnapshotSurvivesFragmentedTransportIncludingPublicTelemetryFields()
    {
        var message = new KtProtonMessage("snapshot")
        {
            Snapshot = new("stage-1", "Monte Carlo", "Fiesta", "WRC", 1250)
            {
                Telemetry = new GameData { Speed = 123.5f, RPM = 6000, HandBrakeValid = true },
                ResultMilliseconds = 2250, PenaltyMilliseconds = 1000,
                NativeResult = new(true, false, true, false)
            }
        };
        using var stream = new FragmentedStream();
        await KtProtonProtocol.WriteAsync(stream, message, default);
        stream.Position = 0;
        var result = await KtProtonProtocol.ReadAsync(stream, default);
        Assert.Equal("snapshot", result.Kind);
        Assert.Equal(message.Snapshot.Identity, result.Snapshot!.Identity);
        Assert.Equal(123.5f, result.Snapshot.Telemetry.Speed);
        Assert.Equal(6000, result.Snapshot.Telemetry.RPM);
        Assert.True(result.Snapshot.Telemetry.HandBrakeValid);
        Assert.Equal(message.Snapshot.NativeResult, result.Snapshot.NativeResult);
        Assert.Equal(2250, result.Snapshot.ResultMilliseconds);
    }

    [Fact]
    public async Task PacenoteKeepsTokensAndCountdownMetadata()
    {
        using var stream = new MemoryStream();
        await KtProtonProtocol.WriteAsync(stream, new("pacenote")
        {
            Pacenote = new LivePacenoteEvent
            {
                Id = "123:456:voice", SystemSoundToken = "go", SystemSoundSequential = false,
                Record = new PacenoteRecord { RawText = "3_left", Pacenotes = [new() { Note = "3_left", Modifiers = ["dont_cut"] }] }
            }
        }, default);
        stream.Position = 0;
        var result = await KtProtonProtocol.ReadAsync(stream, default);
        Assert.Equal("go", result.Pacenote!.SystemSoundToken);
        Assert.Equal("3_left", result.Pacenote.Record.Pacenotes[0].Note);
        Assert.Equal("dont_cut", Assert.Single(result.Pacenote.Record.Pacenotes[0].Modifiers));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(KtProtonProtocol.MaximumPayload + 1)]
    public async Task RejectsInvalidLengthsBeforeReadingPayload(int length)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(() => KtProtonProtocol.ReadAsync(stream, default));
    }

    [Fact]
    public async Task RejectsVersionMismatchAndTruncation()
    {
        using var stream = new MemoryStream();
        await KtProtonProtocol.WriteAsync(stream, new("hello") { Version = 2 }, default);
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => KtProtonProtocol.ReadAsync(stream, default));
        stream.SetLength(stream.Length - 1);
        stream.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => KtProtonProtocol.ReadAsync(stream, default));
    }

    [Fact]
    public async Task ListenerRejectsWrongTokenAndAcceptsTheExpectedRelay()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accept = KtProtonSession.AcceptAuthenticatedAsync(listener, "expected-token", timeout.Token);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using (var wrong = new TcpClient())
        {
            await wrong.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            await KtProtonProtocol.WriteAsync(wrong.GetStream(), new("hello") { Token = "wrong-token" }, timeout.Token);
            Assert.Equal(0, await wrong.GetStream().ReadAsync(new byte[1], timeout.Token));
            Assert.False(accept.IsCompleted);
        }
        using var correct = new TcpClient();
        await correct.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
        await KtProtonProtocol.WriteAsync(correct.GetStream(), new("hello") { Token = "expected-token" }, timeout.Token);
        using var authenticated = await accept;
        Assert.True(authenticated.Connected);
    }

    [Fact]
    public void LocatorUsesGamePrefixAndParentProtonAndRejectsOtherSteamApps()
    {
        var root = Path.Combine(Path.GetTempPath(), "ztmz-wrc7-locator-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "42"));
            Directory.CreateDirectory(Path.Combine(root, "41"));
            var compat = Directory.CreateDirectory(Path.Combine(root, "compat")).FullName;
            var proton = Path.Combine(root, "proton");
            File.WriteAllText(proton, "");
            File.WriteAllText(Path.Combine(root, "42", "cmdline"), "Z:\\games\\WRC7.exe\0");
            File.WriteAllText(Path.Combine(root, "42", "comm"), "WRC7.exe\n");
            File.WriteAllText(Path.Combine(root, "42", "status"), "PPid:\t41\n");
            File.WriteAllText(Path.Combine(root, "41", "cmdline"), "python3\0" + proton + "\0run\0");
            var environment = Path.Combine(root, "42", "environ");
            File.WriteAllText(environment, $"STEAM_COMPAT_DATA_PATH={compat}\0STEAM_COMPAT_APP_ID=621830\0");
            var found = ProtonGameProcess.Find(root, KtProtonGame.Wrc7);
            Assert.NotNull(found);
            Assert.Equal(proton, found.Proton);
            Assert.Equal(compat, found.CompatData);
            File.WriteAllText(environment, $"STEAM_COMPAT_DATA_PATH={compat}\0STEAM_COMPAT_APP_ID=3917090\0");
            Assert.Null(ProtonGameProcess.Find(root, KtProtonGame.Wrc7));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class FragmentedStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], cancellationToken);
    }
}
