using ZTMZ.PacenoteTool.Base.Game;
namespace ZTMZ.PacenoteTool.KT;

internal sealed record KtProtonGame : ProtonGameIdentity
{
    private KtProtonGame(ProtonGameIdentity identity, string bridgeFolder, string dll, string injector)
        : base(identity.Id, identity.Executable, identity.SteamId)
    {
        SupportsInGameOverlay = identity.SupportsInGameOverlay;
        BridgeFolder = bridgeFolder;
        Dll = dll;
        Injector = injector;
    }

    public string BridgeFolder { get; }
    public string Dll { get; }
    public string Injector { get; }

    public static readonly KtProtonGame Wrc7 = new(ProtonGameCatalog.Wrc7, "WRC7Bridge", "Wrc7BridgeAbsolute.dll", "Wrc7BridgeAbsoluteInject.exe");
    public static readonly KtProtonGame Wrc9 = new(ProtonGameCatalog.Wrc9, "WRC9Bridge", "Wrc9Bridge.dll", "Wrc9BridgeInject.exe");
    public static readonly KtProtonGame Generations = new(ProtonGameCatalog.WrcGenerations, "WRCGBridge", "WrcGenerationsBridge.dll", "WrcGenerationsBridgeInject.exe");
    public static IReadOnlyList<KtProtonGame> All { get; } = [Wrc7, Wrc9, Generations];
    public static KtProtonGame FromId(string id) => All.SingleOrDefault(game => game.Id == id)
        ?? throw new ArgumentException("Unsupported KT Proton game.", nameof(id));
    public static string BundleDirectory => Path.Combine(Path.GetDirectoryName(typeof(KtProtonGame).Assembly.Location)!, "KTProton");
    public static string RelayPath => Path.Combine(BundleDirectory, "relay", "ZTMZ.Kt.ProtonRelay.exe");
    public bool IsAvailable => File.Exists(RelayPath) && File.Exists(Path.Combine(BundleDirectory, BridgeFolder, Dll))
        && File.Exists(Path.Combine(BundleDirectory, BridgeFolder, Injector));
    public string Status(string suffix) => $"game.{Id}.{suffix}";
}
