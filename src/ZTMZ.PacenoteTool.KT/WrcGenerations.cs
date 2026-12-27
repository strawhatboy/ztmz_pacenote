using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerations : IGame, ISteamGameIdentity, IGameWithIntegrationProviders, IGamePacenoteSourcePolicy, ILocalGameBridgeControl
{
    public string Name => "WRC Generations";
    public string WindowTitle => "WRCG";
    public string Description => I18NLoader.Instance["game.wrcg.description"];
    public string ImageUri => new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Games", "wrcg.jpg")).AbsoluteUri;
    public string Executable => ProtonGameCatalog.WrcGenerations.Executable;
    public uint SteamApplicationId => ProtonGameCatalog.WrcGenerations.SteamId;
    public bool IsObsoleteConfiguration(string name) => name == UdpGameConfig.Name;
    public int Order => 4100;
    public bool UseLivePacenotesOnly => true;
    public bool AllowLivePacenotesBeforeGo => true;
    public bool UseTelemetryGoSound => false;
    public bool IsRunning { get; set; }
    public bool IsInitialized { get; set; }
    public IGameDataReader GameDataReader { get; }
    public IGamePacenoteReader GamePacenoteReader { get; } = new BasePacenoteReader();
    public IGamePrerequisiteChecker GamePrerequisiteChecker { get; } = new WrcGenerationsPrerequisiteChecker();
    internal static int DefaultMemoryRate => OperatingSystem.IsLinux() ? 20 : 40;
    public Dictionary<string, IGameConfig> DefaultGameConfigurations => new()
    {
        [MemoryGameConfig.Name] = new MemoryGameConfig { RefreshRate = DefaultMemoryRate },
        [WrcGenerationsConfig.Name] = new WrcGenerationsConfig()
    };
    public Dictionary<string, IGameConfig> GameConfigurations { get; set; }
    public IReadOnlyList<IGameIntegrationProvider> IntegrationProviders { get; } = [new WrcGenerationsIntegrationProvider()];
    public event Action<int, string>? onCustomMessage;
    public void OnCustomMessage(int level, string message) => onCustomMessage?.Invoke(level, message);
    public WrcGenerations()
    {
        GameConfigurations = DefaultGameConfigurations;
        GameDataReader = new WrcGenerationsGameDataReader();
    }

    public string InjectionTitleKey => "game.wrcg.title";
    public string InjectionWarningKey => "game.wrcg.warning";
    public string InjectionPrivilegeWarningKey => "game.wrcg.privilegeWarning";
    internal static string BridgeDirectory => Path.Combine(KtProviderFiles.DirectoryPath, "WRCGBridge");
    public LocalBridgeDiagnosticsInfo GetLocalBridgeDiagnostics()
    {
        var enabled = ((WrcGenerationsConfig)GameConfigurations[WrcGenerationsConfig.Name]).ControlsEnabled;
        var available = (OperatingSystem.IsWindows() && File.Exists(Path.Combine(BridgeDirectory, "WrcGenerationsBridge.dll"))
            && File.Exists(Path.Combine(BridgeDirectory, "WrcGenerationsBridgeInject.exe"))) ||
            (OperatingSystem.IsLinux() && KtProtonGame.Generations.IsAvailable);
        var reader = (WrcGenerationsGameDataReader)GameDataReader;
        var unavailable = reader.VoiceFailureKey;
        var detail = unavailable != null ? I18NLoader.Instance[unavailable]
            : !enabled ? I18NLoader.Instance["game.wrcg.disabled"]
            : reader.BridgeError ?? I18NLoader.Instance[reader.StatusKey];
        return new("WRCG live bridge", enabled, available && unavailable == null, reader.BridgeConnected, detail)
        {
            UnavailableReasonKey = unavailable
        };
    }

    public async Task<LocalBridgeInjectionResult> InjectLocalBridgeAsync()
    {
        var result = await IntegrationProviders[0].ExecuteActionAsync("inject",
            GameConfigurations[WrcGenerationsConfig.Name], this, CancellationToken.None);
        return new(result.Succeeded, result.MessageIsResourceKey ? I18NLoader.Instance[result.Message] : result.Message);
    }
}
