using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.RBR;

[GameConfig(Name)]
public sealed class RBRGameInstallationConfig : IGameConfig
{
    System.Text.Json.Serialization.Metadata.JsonTypeInfo IGameConfig.GetJsonTypeInfo() => RBRGameConfigJson.Default.RBRGameInstallationConfig;

    public const string Name = "rbr_installation";

    // Runtime only. Do not turn auto-detection into a saved override.
    internal string? DetectedRoot { get; set; }

    /// <summary>The RBR executable selected by the player for a portable installation.</summary>
    public string ExecutablePath { get; set; } = string.Empty;
}
