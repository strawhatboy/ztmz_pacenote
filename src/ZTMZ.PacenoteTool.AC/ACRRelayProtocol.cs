using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

internal sealed record ACRRelaySnapshot(GameData Data, string TrackName, string CarName, string CarClass);

internal sealed record ACRRelayMessage(string Kind)
{
    public int Version { get; init; } = ACRRelayProtocol.Version;
    public string? Token { get; init; }
    public double RefreshRate { get; init; } = ACRGameDataReader.TARGET_FPS;
    public ACRRelaySnapshot? Snapshot { get; init; }
    public LivePacenoteEvent? Pacenote { get; init; }
    public GameStateChangeEvent? State { get; init; }
    public CarDamageEvent? Damage { get; init; }
    public bool Available { get; init; }
    public string? Status { get; init; }
    public string? Detail { get; init; }
}

internal static class ACRRelayProtocol
{
    // v2 transports the shared reader's output, not v1's partial raw-memory ABI.
    public const int Version = 2;
    public const int MaximumPayloadSize = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true, MaxDepth = 32,
        Converters = { new EventParametersConverter() }
    };

    public static async Task WriteAsync(Stream stream, ACRRelayMessage message, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (payload.Length > MaximumPayloadSize) throw new InvalidDataException("ACR relay frame is too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(payload, token).ConfigureAwait(false);
    }

    public static async Task<ACRRelayMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is <= 0 or > MaximumPayloadSize) throw new InvalidDataException("Invalid ACR relay frame length.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        var message = JsonSerializer.Deserialize<ACRRelayMessage>(payload, Options)
            ?? throw new InvalidDataException("Empty ACR relay message.");
        if (message.Version != Version) throw new InvalidDataException("Unsupported ACR relay protocol. Rebuild the app and relay together.");
        return message;
    }

    // Core consumers expect bool/int/finish-state values, not JsonElement. Do
    // not accept arbitrary CLR type names from a relay for event parameters.
    private sealed class EventParametersConverter : JsonConverter<Dictionary<string, object>>
    {
        public override Dictionary<string, object> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var result = new Dictionary<string, object>();
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                var value = entry.Value;
                result[entry.Name] = entry.Name == GameStateRaceEndProperty.FINISH_STATE
                    ? (GameStateRaceEnd)value.GetInt32()
                    : value.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.String => value.GetString()!,
                        JsonValueKind.Number when value.TryGetInt32(out var integer) => integer,
                        JsonValueKind.Number => value.GetDouble(),
                        _ => value.Clone()
                    };
            }
            return result;
        }

        public override void Write(Utf8JsonWriter writer, Dictionary<string, object> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var pair in value)
            {
                writer.WritePropertyName(pair.Key);
                JsonSerializer.Serialize(writer, pair.Value, pair.Value?.GetType() ?? typeof(object), options);
            }
            writer.WriteEndObject();
        }
    }
}
