using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.WebDashboard;

// WebSocket messages have historically omitted optional null values.
internal sealed class DashboardMessage : Dictionary<string, object>
{
    public new object this[string key]
    {
        get => base[key];
        set
        {
            if (value is not null)
                base[key] = value;
        }
    }
}

internal sealed record DashboardReplaySample(float Time, float Distance);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, PropertyNameCaseInsensitive = true,
    AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip,
    Converters = new[] { typeof(DashboardJsonValueConverter) })]
[JsonSerializable(typeof(DashboardMessage))]
[JsonSerializable(typeof(List<DashboardMessage>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(List<Dictionary<string, object>>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, object>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(System.DateTime))]
[JsonSerializable(typeof(System.DateTimeOffset))]
[JsonSerializable(typeof(GameStateRaceEnd))]
[JsonSerializable(typeof(CarDamageDashboardState))]
[JsonSerializable(typeof(CarDamageGroupSnapshot[]))]
[JsonSerializable(typeof(CarDamageComponentSnapshot[]))]
[JsonSerializable(typeof(IReadOnlyList<CarDamageGroupSnapshot>))]
[JsonSerializable(typeof(IReadOnlyList<CarDamageComponentSnapshot>))]
[JsonSerializable(typeof(PacenotePlaybackSnapshot))]
[JsonSerializable(typeof(PacenotePlaybackSnapshot[]))]
[JsonSerializable(typeof(List<DashboardReplaySample>))]
[JsonSerializable(typeof(DashboardReplaySample[]))]
[JsonSerializable(typeof(HybridTelemetrySnapshot))]
[JsonSerializable(typeof(EngineTelemetrySnapshot))]
[JsonSerializable(typeof(TurboTelemetrySnapshot))]
[JsonSerializable(typeof(ForceFeedbackTelemetrySnapshot))]
[JsonSerializable(typeof(WebDashboardBrowserLuaConfig))]
[JsonSerializable(typeof(IReadOnlyList<DrawingCommand>))]
[JsonSerializable(typeof(WebDashboardServer.BrowserLuaClientControlMessage))]
[JsonSerializable(typeof(WebDashboardCatalog.DashboardDescriptorData))]
internal partial class DashboardJsonContext : JsonSerializerContext;

internal sealed class DashboardJsonValueConverter : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, System.Type typeToConvert, JsonSerializerOptions options)
        => JsonElement.ParseValue(ref reader);

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case DashboardMessage message:
                JsonSerializer.Serialize(writer, message, DashboardJsonContext.Default.DashboardMessage);
                break;
            case IReadOnlyList<DrawingCommand> commands:
                JsonSerializer.Serialize(writer, commands, DashboardJsonContext.Default.IReadOnlyListDrawingCommand);
                break;
            case IReadOnlyDictionary<string, string> strings:
                JsonSerializer.Serialize(writer, strings, DashboardJsonContext.Default.IReadOnlyDictionaryStringString);
                break;
            case IReadOnlyDictionary<string, object> map:
                JsonSerializer.Serialize(writer, map, DashboardJsonContext.Default.IReadOnlyDictionaryStringObject);
                break;
            case IReadOnlyList<CarDamageGroupSnapshot> groups:
                JsonSerializer.Serialize(writer, groups, DashboardJsonContext.Default.IReadOnlyListCarDamageGroupSnapshot);
                break;
            case IReadOnlyList<CarDamageComponentSnapshot> components:
                JsonSerializer.Serialize(writer, components, DashboardJsonContext.Default.IReadOnlyListCarDamageComponentSnapshot);
                break;
            case JToken token:
                using (var document = JsonDocument.Parse(token.ToString(Newtonsoft.Json.Formatting.None)))
                    document.RootElement.WriteTo(writer);
                break;
            default:
                JsonSerializer.Serialize(writer, value, DashboardJsonContext.Default.GetTypeInfo(value.GetType())
                    ?? throw new JsonException($"Unsupported dashboard value of type {value.GetType()}."));
                break;
        }
    }
}
