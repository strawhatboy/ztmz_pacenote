using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.Base;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, AllowTrailingCommas = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(CoDriverPackageInfo))]
[JsonSerializable(typeof(List<DynamicPacenoteRecord>))]
internal partial class PackageJsonContext : JsonSerializerContext;
