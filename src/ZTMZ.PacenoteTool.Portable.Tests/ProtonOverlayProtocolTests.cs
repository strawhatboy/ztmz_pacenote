using System.Buffers.Binary;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class ProtonOverlayProtocolTests
{
    [Theory]
    [InlineData(690790u, "dirtrally2")]
    [InlineData(621830u, "WRC7")]
    [InlineData(1267540u, "WRC9")]
    [InlineData(1953520u, "WRCG")]
    [InlineData(3917090u, "acr")]
    public void OnlyKnownProtonGamesHaveAnOverlayIdentity(uint id, string executable)
    {
        var game = ProtonOverlayProtocol.GetGame(id);
        Assert.NotNull(game);
        Assert.Equal(executable, game.Executable);
        Assert.Same(game, ProtonOverlayProtocol.GetGame(game.Id));
    }

    [Theory]
    [InlineData(1849250u)]
    [InlineData(123456u)]
    public void EaWrcAndUnknownGamesCannotBeInjected(uint id)
        => Assert.Null(ProtonOverlayProtocol.GetGame(id));

    [Theory]
    [InlineData("eawrc")]
    [InlineData("arbitrary.exe")]
    public void HelperRejectsUnsupportedGameNames(string id)
        => Assert.Null(ProtonOverlayProtocol.GetGame(id));

    [Fact]
    public async Task FramesRemainSeparateAndPreserveRendererAcknowledgement()
    {
        using var stream = new MemoryStream();
        await ProtonOverlayProtocol.WriteAsync(stream, new("hello") { Token = "session-token" }, default);
        await ProtonOverlayProtocol.WriteAsync(stream, new("status") { Started = true, Rendering = true, Window = 42, Frames = 120 }, default);
        stream.Position = 0;
        Assert.Equal("session-token", (await ProtonOverlayProtocol.ReadAsync(stream, default)).Token);
        var status = await ProtonOverlayProtocol.ReadAsync(stream, default);
        Assert.True(status.Rendering);
        Assert.Equal(120ul, status.Frames);
        Assert.Equal(42ul, status.Window);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8193)]
    public async Task InvalidLengthsAreRejectedBeforeAllocatingPayload(int size)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProtonOverlayProtocol.ReadAsync(new MemoryStream(header), default));
    }

    [Fact]
    public async Task RenderingDiagnosticsAreNotCommandFailures()
    {
        using var stream = new MemoryStream();
        await ProtonOverlayProtocol.WriteAsync(stream, new("status")
        { Started = true, RenderError = "DXGI window mismatch" }, default);
        stream.Position = 0;
        var status = await ProtonOverlayProtocol.ReadAsync(stream, default);
        Assert.True(status.Started);
        Assert.Null(status.Error);
        Assert.Equal("DXGI window mismatch", status.RenderError);
    }

    [Fact]
    public async Task UnexpectedVersionIsRejected()
    {
        using var stream = new MemoryStream();
        await ProtonOverlayProtocol.WriteAsync(stream, new("hello") { Version = 2 }, default);
        stream.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => ProtonOverlayProtocol.ReadAsync(stream, default));
    }
}
