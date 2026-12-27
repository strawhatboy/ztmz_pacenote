using System.Text.Json;
using System.Text.Json.Serialization;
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
    public int? PollIntervalMilliseconds { get; init; }
    public string? GameId { get; init; }
    public Wrc7Snapshot? Snapshot { get; init; }
    public Wrc9Snapshot? Wrc9Snapshot { get; init; }
    public KtProtonGenerationsFrame? Generations { get; init; }
    public LivePacenoteEvent? Pacenote { get; init; }
    public bool Connected { get; init; }
    public bool VoiceUnavailable { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public KtVoiceFailure VoiceFailure { get; init; }
    public bool TelemetryUnavailable { get; init; }
    public bool Succeeded { get; init; }
    public string? Detail { get; init; }
}

internal static class KtProtonProtocol
{
    internal const int MaximumPayload = 1024 * 1024;

    public static Task WriteAsync(Stream stream, KtProtonMessage message, CancellationToken token) =>
        ProtonJsonFraming.WriteAsync(stream, message, MaximumPayload, KtProtonJson.Default.KtProtonMessage, token);

    public static async Task<KtProtonMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var message = await ProtonJsonFraming.ReadAsync<KtProtonMessage>(stream, MaximumPayload, KtProtonJson.Default.KtProtonMessage, token).ConfigureAwait(false);
        if (message.Version != 1) throw new InvalidDataException("Unsupported KT relay protocol.");
        return message;
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, MaxDepth = 32)]
[JsonSerializable(typeof(KtProtonMessage))]
internal partial class KtProtonJson : JsonSerializerContext { }
