using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.Base.Game;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
    Converters = new[] { typeof(CommonGameConfigValueConverter) })]
[JsonSerializable(typeof(UdpGameConfig))]
[JsonSerializable(typeof(MemoryGameConfig))]
[JsonSerializable(typeof(CommonGameConfigs))]
internal partial class GameConfigJsonContext : JsonSerializerContext;

public sealed class CommonGameConfigValueConverter : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType switch
        {
            JsonTokenType.True or JsonTokenType.False => reader.GetBoolean(),
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt64(out var integer) => integer,
            JsonTokenType.Number => reader.GetDouble(),
            _ => JsonElement.ParseValue(ref reader)
        };

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case JsonElement element: element.WriteTo(writer); break;
            case bool boolean: writer.WriteBooleanValue(boolean); break;
            case string text: writer.WriteStringValue(text); break;
            case int number: writer.WriteNumberValue(number); break;
            case long number: writer.WriteNumberValue(number); break;
            case float number when float.IsFinite(number): writer.WriteNumberValue(number); break;
            case double number when double.IsFinite(number): writer.WriteNumberValue(number); break;
            case float or double: writer.WriteStringValue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)); break;
            case decimal number: writer.WriteNumberValue(number); break;
            default: throw new JsonException($"Unsupported game setting of type {value.GetType()}.");
        }
    }
}
