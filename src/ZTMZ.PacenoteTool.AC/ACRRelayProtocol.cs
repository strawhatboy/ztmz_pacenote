using System.IO;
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

    public static Task WriteAsync(Stream stream, ACRRelayMessage message, CancellationToken token) =>
        ProtonJsonFraming.WriteAsync(stream, message, MaximumPayloadSize, AcrRelayJson.Default.ACRRelayMessage, token);

    public static async Task<ACRRelayMessage> ReadAsync(Stream stream, CancellationToken token)
    {
        var message = await ProtonJsonFraming.ReadAsync<ACRRelayMessage>(stream, MaximumPayloadSize, AcrRelayJson.Default.ACRRelayMessage, token).ConfigureAwait(false);
        if (message.Version != Version) throw new InvalidDataException("Unsupported ACR relay protocol. Rebuild the app and relay together.");
        return message;
    }

    // Core consumers expect bool/int/finish-state values, not JsonElement. Do
    // not accept arbitrary CLR type names from a relay for event parameters.
    internal sealed class EventParametersConverter : JsonConverter<Dictionary<string, object>>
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
                JsonSerializer.Serialize(writer, pair.Value, options.GetTypeInfo(pair.Value?.GetType() ?? typeof(object)));
            }
            writer.WriteEndObject();
        }
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, MaxDepth = 32, Converters = [typeof(ACRRelayProtocol.EventParametersConverter)])]
[JsonSerializable(typeof(ACRRelayMessage))]
[JsonSerializable(typeof(GameStateRaceEnd))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
internal partial class AcrRelayJson : JsonSerializerContext { }
