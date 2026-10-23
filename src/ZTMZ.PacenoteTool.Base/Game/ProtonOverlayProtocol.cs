#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base.Game;

public sealed record ProtonOverlayMessage(string Command)
{
    public int Version { get; init; } = 1;
    public string? Token { get; init; }
    public string? Error { get; init; }
    public string? RenderError { get; init; }
    public int Port { get; init; }
    public bool Started { get; init; }
    public bool Rendering { get; init; }
    public ulong Frames { get; init; }
    public ulong Window { get; init; }
}

public static class ProtonOverlayProtocol
{
    private static readonly ProtonGameIdentity[] Games =
    [
        new("dr2", "dirtrally2", 690790),
        new("wrc7", "WRC7", 621830),
        new("wrc9", "WRC9", 1267540),
        new("wrcg", "WRCG", 1953520),
        new("acr", "acr", 3917090)
    ];

    public static ProtonGameIdentity? GetGame(uint steamId) => Games.SingleOrDefault(game => game.SteamId == steamId);
    public static ProtonGameIdentity? GetGame(string id) => Games.SingleOrDefault(game => game.Id == id);

    public static async Task WriteAsync(Stream stream, ProtonOverlayMessage message, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > 8192) throw new InvalidDataException("Overlay message too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, bytes.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    public static async Task<ProtonOverlayMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32BigEndian(header);
        if (size is <= 0 or > 8192) throw new InvalidDataException("Invalid overlay message length.");
        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        var message = JsonSerializer.Deserialize<ProtonOverlayMessage>(bytes)
            ?? throw new InvalidDataException("Empty overlay message.");
        if (message.Version != 1) throw new InvalidDataException("Unsupported overlay protocol.");
        return message;
    }
}
