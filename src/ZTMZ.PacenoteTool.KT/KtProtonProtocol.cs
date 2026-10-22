using System.Buffers.Binary;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

// Both endpoints are shipped together. No polymorphic type names or arbitrary
// commands are accepted across the boundary.
internal sealed record KtProtonMessage(string Kind)
{
    public int Version { get; init; } = 1;
    public string? RequestId { get; init; }
    public long CreatedAtMilliseconds { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string? Token { get; init; }
    public string[]? Vocabulary { get; init; }
    public string? GameId { get; init; }
    public Wrc7Snapshot? Snapshot { get; init; }
    public Wrc9Snapshot? Wrc9Snapshot { get; init; }
    public KtProtonGenerationsFrame? Generations { get; init; }
    public LivePacenoteEvent? Pacenote { get; init; }
    public bool Connected { get; init; }
    public bool Succeeded { get; init; }
    public string? Detail { get; init; }
}

internal static class KtProtonProtocol
{
    internal const int MaximumPayload = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, MaxDepth = 32 };

    public static async Task WriteAsync(Stream stream, KtProtonMessage message, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (payload.Length > MaximumPayload) throw new InvalidDataException("KT relay frame is too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
    }

    public static async Task<KtProtonMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is <= 0 or > MaximumPayload) throw new InvalidDataException("Invalid KT relay frame length.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token);
        var message = JsonSerializer.Deserialize<KtProtonMessage>(payload, Options)
            ?? throw new InvalidDataException("Empty KT relay message.");
        if (message.Version != 1) throw new InvalidDataException("Unsupported KT relay protocol.");
        return message;
    }
}
