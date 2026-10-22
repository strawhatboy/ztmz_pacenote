namespace ZTMZ.PacenoteTool.KT;

internal sealed record KtProtonGame(string Id, string Executable, uint SteamId, string BridgeFolder, string Dll, string Injector)
{
    public static readonly KtProtonGame Wrc7 = new("wrc7", "WRC7", 621830, "WRC7Bridge", "Wrc7BridgeAbsolute.dll", "Wrc7BridgeAbsoluteInject.exe");
    public static readonly KtProtonGame Wrc9 = new("wrc9", "WRC9", 1267540, "WRC9Bridge", "Wrc9Bridge.dll", "Wrc9BridgeInject.exe");
    public static readonly KtProtonGame Generations = new("wrcg", "WRCG", 1953520, "WRCGBridge", "WrcGenerationsBridge.dll", "WrcGenerationsBridgeInject.exe");
    public static IReadOnlyList<KtProtonGame> All { get; } = [Wrc7, Wrc9, Generations];
    public static KtProtonGame FromId(string id) => All.SingleOrDefault(game => game.Id == id)
        ?? throw new ArgumentException("Unsupported KT Proton game.", nameof(id));
    public static string BundleDirectory => Path.Combine(Path.GetDirectoryName(typeof(KtProtonGame).Assembly.Location)!, "KTProton");
    public static string RelayPath => Path.Combine(BundleDirectory, "relay", "ZTMZ.Kt.ProtonRelay.exe");
    public bool IsAvailable => File.Exists(RelayPath) && File.Exists(Path.Combine(BundleDirectory, BridgeFolder, Dll))
        && File.Exists(Path.Combine(BundleDirectory, BridgeFolder, Injector));
    public bool MatchesExecutable(string name) => string.Equals(Path.GetFileName(name.Replace('\\', '/')), Executable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileName(name.Replace('\\', '/')), Executable + ".exe", StringComparison.OrdinalIgnoreCase);
    public string Status(string suffix) => $"game.{Id}.{suffix}";
}
