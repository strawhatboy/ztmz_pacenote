#nullable enable
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    public static ProtonGameIdentity? GetGame(uint steamId) =>
        ProtonGameCatalog.Find(steamId) is { SupportsInGameOverlay: true } game ? game : null;
    public static ProtonGameIdentity? GetGame(string id) =>
        ProtonGameCatalog.Find(id) is { SupportsInGameOverlay: true } game ? game : null;

    public static Task WriteAsync(Stream stream, ProtonOverlayMessage message, CancellationToken token) =>
        ProtonJsonFraming.WriteAsync(stream, message, 8192, ProtonOverlayJson.Default.ProtonOverlayMessage, token);

    public static async Task<ProtonOverlayMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var message = await ProtonJsonFraming.ReadAsync<ProtonOverlayMessage>(stream, 8192, ProtonOverlayJson.Default.ProtonOverlayMessage, token).ConfigureAwait(false);
        if (message.Version != 1) throw new InvalidDataException("Unsupported overlay protocol.");
        return message;
    }
}

[JsonSerializable(typeof(ProtonOverlayMessage))]
internal partial class ProtonOverlayJson : JsonSerializerContext { }
