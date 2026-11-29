using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.KT;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(Wrc7Config))]
[JsonSerializable(typeof(Wrc9Config))]
[JsonSerializable(typeof(WrcGenerationsConfig))]
internal partial class KTGameConfigJson : JsonSerializerContext;
