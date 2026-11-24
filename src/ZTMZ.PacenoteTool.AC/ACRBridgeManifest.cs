using System;
using System.Linq;

namespace ZTMZ.PacenoteTool.AC;

internal sealed class ACRBridgeManifest
{
    public int SchemaVersion { get; init; }
    public string AcrExecutableSha256 { get; init; } = string.Empty;
    public string FmodStudioSha256 { get; init; } = string.Empty;
    public string[] AdditionalAcrExecutableHashes { get; init; } = [];

    public bool Matches(string executableHash, string fmodHash) =>
        string.Equals(fmodHash, FmodStudioSha256, StringComparison.OrdinalIgnoreCase) &&
        (string.Equals(executableHash, AcrExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
         AdditionalAcrExecutableHashes?.Contains(executableHash, StringComparer.OrdinalIgnoreCase) == true);
}
