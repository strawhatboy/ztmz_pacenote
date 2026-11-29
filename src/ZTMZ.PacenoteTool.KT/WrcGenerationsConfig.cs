using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

[GameConfig("wrcg_bridge")]
public sealed class WrcGenerationsConfig : IGameConfig
{
    System.Text.Json.Serialization.Metadata.JsonTypeInfo IGameConfig.GetJsonTypeInfo() => KTGameConfigJson.Default.WrcGenerationsConfig;

    public const string Name = "wrcg_bridge";
    public bool ControlsEnabled { get; set; }
    public bool ReceiveForwardedTelemetry { get; set; }
}
