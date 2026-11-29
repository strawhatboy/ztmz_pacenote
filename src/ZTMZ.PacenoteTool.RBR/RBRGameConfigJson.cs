using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.RBR;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(RBRGameInstallationConfig))]
internal partial class RBRGameConfigJson : JsonSerializerContext;
