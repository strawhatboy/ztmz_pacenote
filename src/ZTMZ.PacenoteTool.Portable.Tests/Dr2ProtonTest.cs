using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class Dr2ProtonTest
{
    [Fact]
    public void SlowPollingKeepsAFrameBetweenReadsAndStillExpiresIt()
    {
        long now = 0;
        var cache = new Dr2ProtonSnapshotCache(() => now, pollInterval: 1000);
        cache.Update(new Dr2ProtonFrame("snapshot"));
        now = 1100;
        Assert.NotNull(cache.Current);
        now = 2000;
        Assert.Null(cache.Current);
    }

    [Fact]
    public async Task SnapshotPreservesCountdownResultAndOptionalVehicleData()
    {
        var frame = new Dr2ProtonFrame("snapshot")
        {
            Verified = true, Idle = 100, Maximum = 800, Lights = new(0x10000, 3),
            Race = new(0x20000, Dr2RaceState.TerminalDamage),
            Vehicle = new(0.75f, 6500, "a2q")
            { PhysicsAddress = 0x30000, Damage = CarDamageSnapshot.Unavailable("DR2") }
        };
        using var stream = new MemoryStream();
        await Dr2ProtonProtocol.WriteAsync(stream, frame, default);
        stream.Position = 0;
        var received = await Dr2ProtonProtocol.ReadAsync(stream, default);
        Assert.True(received.Verified);
        Assert.Equal(frame.Lights, received.Lights);
        Assert.Equal(frame.Race, received.Race);
        Assert.Equal(0.75f, received.Vehicle!.Value.HandBrake);
        Assert.Equal("DR2", received.Vehicle.Value.Damage!.Source);
        Assert.Equal(0x30000UL, received.Vehicle.Value.PhysicsAddress);
    }

    [Fact]
    public void ExpiredDisconnectedOrDifferentVehicleDataIsUnavailable()
    {
        long now = 100;
        var cache = new Dr2ProtonSnapshotCache(() => now);
        var frame = new Dr2ProtonFrame("snapshot")
        { Idle = 100, Maximum = 800, Lights = new(0x10000, 3), Vehicle = new(1, 6500, "a2q") };
        cache.Update(frame);
        Assert.NotNull(cache.Vehicle(100, 800));
        Assert.Null(cache.Vehicle(101, 800));
        Assert.Null(cache.Vehicle(100, 900));
        now += 250;
        Assert.Null(cache.Current);
        Assert.Null(cache.Vehicle(100, 800));
        cache.Update(frame);
        cache.Update(null);
        Assert.Null(cache.Current);
    }

    [Fact]
    public async Task RejectsWrongSecretAndGameWithoutLosingTheListener()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accepting = Dr2ProtonMemoryReader.AcceptAuthenticatedAsync(listener, "secret", timeout.Token);
        foreach (var bad in new[] { new Dr2ProtonFrame("hello") { Token = "wrong" }, new("hello") { Token = "secret", GameId = "wrc7" } })
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
            await Dr2ProtonProtocol.WriteAsync(client.GetStream(), bad, timeout.Token);
            Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], timeout.Token));
            Assert.False(accepting.IsCompleted);
        }
        using var correct = new TcpClient();
        await correct.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
        await Dr2ProtonProtocol.WriteAsync(correct.GetStream(), new("hello") { Token = "secret" }, timeout.Token);
        using var accepted = await accepting;
        Assert.True(accepted.Connected);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65537)]
    public async Task RejectsInvalidFrameLengthBeforeReadingPayload(int length)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(() => Dr2ProtonProtocol.ReadAsync(stream, default));
    }

    [Fact]
    public async Task DisposalCompletesEvenWhileWaitingForGameOrBundle()
    {
        using var reader = new Dr2ProtonMemoryReader();
        reader.Dispose();
        await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(reader.Verified);
        Assert.Null(reader.ReadStartLights());
    }
}
