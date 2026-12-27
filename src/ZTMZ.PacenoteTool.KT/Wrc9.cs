using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

[GameConfig("wrc9_bridge")]
public sealed class Wrc9Config : IGameConfig
{
    System.Text.Json.Serialization.Metadata.JsonTypeInfo IGameConfig.GetJsonTypeInfo() => KTGameConfigJson.Default.Wrc9Config;

    public const string Name = "wrc9_bridge";
    public bool ControlsEnabled { get; set; }
}

public sealed class Wrc9 : IGame, ISteamGameIdentity, IGameWithIntegrationProviders, IGamePacenoteSourcePolicy, ILocalGameBridgeControl
{
    public string Name => "WRC 9";
    public string Executable => ProtonGameCatalog.Wrc9.Executable;
    public string WindowTitle => "WRC9";
    public uint SteamApplicationId => ProtonGameCatalog.Wrc9.SteamId;
    public string Description => I18NLoader.Instance["game.wrc9.description"];
    public string ImageUri => new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Games", "wrc9.jpg")).AbsoluteUri;
    public int Order => 4009;
    public bool IsRunning { get; set; }
    public bool IsInitialized { get; set; }
    public bool UseLivePacenotesOnly => true;
    public bool AllowLivePacenotesBeforeGo => true;
    public bool UseTelemetryGoSound => false;
    public IGameDataReader GameDataReader { get; } = new Wrc9GameDataReader();
    public IGamePacenoteReader GamePacenoteReader { get; } = new BasePacenoteReader();
    public IGamePrerequisiteChecker GamePrerequisiteChecker { get; } = new Wrc9Prerequisites();
    internal const int DefaultMemoryRate = 20;
    public Dictionary<string, IGameConfig> DefaultGameConfigurations => new()
    {
        [MemoryGameConfig.Name] = new MemoryGameConfig { RefreshRate = DefaultMemoryRate },
        [Wrc9Config.Name] = new Wrc9Config()
    };
    public Dictionary<string, IGameConfig> GameConfigurations { get; set; }
    public IReadOnlyList<IGameIntegrationProvider> IntegrationProviders { get; } = [new Wrc9IntegrationProvider()];
    public event Action<int, string>? onCustomMessage;
    public void OnCustomMessage(int level, string message) => onCustomMessage?.Invoke(level, message);
    public Wrc9() => GameConfigurations = DefaultGameConfigurations;
    public string InjectionTitleKey => "game.wrc9.title";
    public string InjectionWarningKey => "game.wrc9.warning";
    public string InjectionPrivilegeWarningKey => "game.wrc9.privilegeWarning";
    internal static string BridgeDirectory => Path.Combine(KtProviderFiles.DirectoryPath, "WRC9Bridge");
    public LocalBridgeDiagnosticsInfo GetLocalBridgeDiagnostics()
    {
        var reader = (Wrc9GameDataReader)GameDataReader;
        var installed = (OperatingSystem.IsWindows() && File.Exists(Path.Combine(BridgeDirectory, "Wrc9Bridge.dll"))
            && File.Exists(Path.Combine(BridgeDirectory, "Wrc9BridgeInject.exe")))
            || (OperatingSystem.IsLinux() && KtProtonGame.Wrc9.IsAvailable);
        var enabled = ((Wrc9Config)GameConfigurations[Wrc9Config.Name]).ControlsEnabled;
        var unavailable = reader.VoiceUnavailable ? reader.StatusKey : null;
        var detail = unavailable != null ? I18NLoader.Instance[unavailable]
            : !enabled ? I18NLoader.Instance["game.wrc9.disabled"]
            : reader.Error ?? I18NLoader.Instance[reader.StatusKey];
        return new("WRC9 live bridge", enabled, installed && unavailable == null, reader.BridgeConnected, detail)
        {
            UnavailableReasonKey = unavailable
        };
    }
    public async Task<LocalBridgeInjectionResult> InjectLocalBridgeAsync()
    {
        var result = await IntegrationProviders[0].ExecuteActionAsync("inject", GameConfigurations[Wrc9Config.Name], this, CancellationToken.None);
        return new(result.Succeeded, result.MessageIsResourceKey ? I18NLoader.Instance[result.Message] : result.Message);
    }
    private sealed class Wrc9Prerequisites : ProcessGamePrerequisites
    {
        protected override PrerequisitesCheckResult CheckConfiguration(IGame game) => new()
        {
            Code = (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) ? PrerequisitesCheckResultCode.OK : PrerequisitesCheckResultCode.SETUP_REQUIRED,
            IsOK = OperatingSystem.IsWindows() || OperatingSystem.IsLinux(), Msg = (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) ? "" : I18NLoader.Instance["game.wrc9.windowsOnly"]
        };
        public override void ForceFix(IGame game) { }
    }
}
