using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.AC;

[GameConfig(Name)]
public sealed class ACRExperimentalBridgeConfig : IGameConfig
{
    System.Text.Json.Serialization.Metadata.JsonTypeInfo IGameConfig.GetJsonTypeInfo() => ACGameConfigJson.Default.ACRExperimentalBridgeConfig;

    public const string Name = "acr_experimental_live_bridge";

    // Enables the experimental bridge and its per-game-process injection confirmation.
    public bool ControlsEnabled { get; set; }
}
