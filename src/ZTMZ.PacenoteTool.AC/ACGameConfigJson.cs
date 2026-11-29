using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.AC;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(ACRExperimentalBridgeConfig))]
internal partial class ACGameConfigJson : JsonSerializerContext;
