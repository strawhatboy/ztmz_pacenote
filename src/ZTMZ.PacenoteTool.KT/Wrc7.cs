using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

[GameConfig("wrc7_bridge")]
public sealed class Wrc7Config : IGameConfig
{
    System.Text.Json.Serialization.Metadata.JsonTypeInfo IGameConfig.GetJsonTypeInfo() => KTGameConfigJson.Default.Wrc7Config;

    public const string Name = "wrc7_bridge";
    public bool ControlsEnabled { get; set; }
}

public sealed class Wrc7 : IGame, ISteamGameIdentity, IGameWithIntegrationProviders, IGamePacenoteSourcePolicy, ILocalGameBridgeControl
{
    public string Name => "WRC 7";
    public string Executable => ProtonGameCatalog.Wrc7.Executable;
    public string WindowTitle => "WRC7";
    public uint SteamApplicationId => ProtonGameCatalog.Wrc7.SteamId;
    public string Description => I18NLoader.Instance["game.wrc7.description"];
    public string ImageUri => new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Games", "wrc7.jpg")).AbsoluteUri;
    public int Order => 4007;
    public bool IsRunning { get; set; }
    public bool IsInitialized { get; set; }
    public bool UseLivePacenotesOnly => true;
    public bool AllowLivePacenotesBeforeGo => true;
    public bool UseTelemetryGoSound => false;
    public IGameDataReader GameDataReader { get; } = new Wrc7GameDataReader();
    public IGamePacenoteReader GamePacenoteReader { get; } = new BasePacenoteReader();
    public IGamePrerequisiteChecker GamePrerequisiteChecker { get; } = new Wrc7Prerequisites();
    internal const int DefaultMemoryRate = 20;
    public Dictionary<string, IGameConfig> DefaultGameConfigurations => new()
    {
        [MemoryGameConfig.Name] = new MemoryGameConfig { RefreshRate = DefaultMemoryRate },
        [Wrc7Config.Name] = new Wrc7Config()
    };
    public Dictionary<string, IGameConfig> GameConfigurations { get; set; }
    public IReadOnlyList<IGameIntegrationProvider> IntegrationProviders { get; } = [new Wrc7IntegrationProvider()];
    public event Action<int, string>? onCustomMessage;
    public void OnCustomMessage(int level, string message) => onCustomMessage?.Invoke(level, message);
    public Wrc7() => GameConfigurations = DefaultGameConfigurations;
    public string InjectionTitleKey => "game.wrc7.title";
    public string InjectionWarningKey => "game.wrc7.warning";
    public string InjectionPrivilegeWarningKey => "game.wrc7.privilegeWarning";
    internal static string BridgeDirectory => Path.Combine(KtProviderFiles.DirectoryPath, "WRC7Bridge");
    public LocalBridgeDiagnosticsInfo GetLocalBridgeDiagnostics()
    {
        var reader = (Wrc7GameDataReader)GameDataReader;
        var installed = (OperatingSystem.IsWindows() && File.Exists(Path.Combine(BridgeDirectory, "Wrc7BridgeAbsolute.dll"))
            && File.Exists(Path.Combine(BridgeDirectory, "Wrc7BridgeAbsoluteInject.exe")))
            || (OperatingSystem.IsLinux() && KtProtonGame.Wrc7.IsAvailable);
        var enabled = ((Wrc7Config)GameConfigurations[Wrc7Config.Name]).ControlsEnabled;
        var unavailable = reader.VoiceUnavailable ? reader.StatusKey : null;
        var detail = unavailable != null ? I18NLoader.Instance[unavailable]
            : !enabled ? I18NLoader.Instance["game.wrc7.disabled"]
            : reader.Error ?? I18NLoader.Instance[reader.StatusKey];
        return new("WRC7 live bridge", enabled, installed && unavailable == null, reader.BridgeConnected, detail)
        {
            UnavailableReasonKey = unavailable
        };
    }
    public async Task<LocalBridgeInjectionResult> InjectLocalBridgeAsync()
    {
        var result = await IntegrationProviders[0].ExecuteActionAsync("inject", GameConfigurations[Wrc7Config.Name], this, CancellationToken.None);
        return new(result.Succeeded, result.MessageIsResourceKey ? I18NLoader.Instance[result.Message] : result.Message);
    }
    private sealed class Wrc7Prerequisites : ProcessGamePrerequisites
    {
        protected override PrerequisitesCheckResult CheckConfiguration(IGame game) => new()
        {
            Code = (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) ? PrerequisitesCheckResultCode.OK : PrerequisitesCheckResultCode.SETUP_REQUIRED,
            IsOK = OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), Msg = (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) ? "" : I18NLoader.Instance["game.wrc7.windowsOnly"]
        };
        public override void ForceFix(IGame game) { }
    }
}
