using System;
using System.Collections.Generic;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters
{
    public class DirtRally2 : IGame, ISteamGameIdentity, IGameWithResourceLinks, IGamePacenoteSourcePolicy
    {

        public string WindowTitle => "DiRT Rally 2.0";

        public string Name => GameName;
        public static string GameName = "Dirt Rally 2.0";
        public const uint SteamAppId = ProtonGameCatalog.DirtRally2SteamId;
        public uint SteamApplicationId => SteamAppId;
        public bool UseLivePacenotesOnly => false;
        public bool UseImmediateRaceCues => true;

        public string ResourceCatalogGameId => ProtonGameCatalog.DirtRally2.Id;

        public IReadOnlyList<GameResourceLink> ResourceLinks { get; } =
        [
            new("chinese-localization", "game.resources.chineseLocalization",
                new Uri("https://gitee.com/ztmz/dr2_-chinese_localization/releases"),
                GameResourceKind.Localization,
                DescriptionKey: "game.resources.dr2ChineseLocalizationDescription")
        ];

        public event Action<int, string> onCustomMessage;

        public string Description { get; private set; } = "";

        public string Executable => ProtonGameCatalog.DirtRally2.Executable;

        public IGamePacenoteReader GamePacenoteReader { get; } = new BasePacenoteReader();

        public IGameDataReader GameDataReader { get; } = new DirtGameDataReader();

        public string ImageUri { get; } = "pack://application:,,,/ZTMZ.PacenoteTool.Codemasters;component/dirtrally2.jpg";
        
        public Dictionary<string, IGameConfig> GameConfigurations { set; get; }

        internal static int DefaultMemoryRate => OperatingSystem.IsLinux() ? 20 : 60;
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }
        public int Order => 2000;

        public IGamePrerequisiteChecker GamePrerequisiteChecker { get; } = new DirtGamePrerequisiteChecker();

        public Dictionary<string, IGameConfig> DefaultGameConfigurations { get; } = new Dictionary<string, IGameConfig>() 
        {
            { MemoryGameConfig.Name, new MemoryGameConfig { RefreshRate = DefaultMemoryRate } },
            { UdpGameConfig.Name, new UdpGameConfig() { IPAddress = System.Net.IPAddress.Loopback.ToString(), Port = 30000 } }
        };

        public DirtRally2()
        {
            this.Description = I18NLoader.Instance["game.dr2.description"];
            this.GameConfigurations = DefaultGameConfigurations;
        }

        public void OnCustomMessage(int level, string message)
        {
            onCustomMessage?.Invoke(level, message);
        }
    }
}
