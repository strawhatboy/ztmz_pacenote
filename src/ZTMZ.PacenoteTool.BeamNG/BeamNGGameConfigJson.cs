using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.BeamNG;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(BeamNGRallyBridgeConfig))]
internal partial class BeamNGGameConfigJson : JsonSerializerContext;
