using System;
using System.Collections.Generic;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters
{
    public class DirtRally : IGame, ISteamGameIdentity
    {
        public string WindowTitle => "DiRT Rally";

        public string Name => GameName;

        public static string GameName = "Dirt Rally 1.0";
        public const uint SteamAppId = ProtonGameCatalog.DirtRallySteamId;
        public uint SteamApplicationId => SteamAppId;

        public event Action<int, string> onCustomMessage;

        public string Description { get; private set; } = "";

        public string Executable => "drt";
        public IGamePacenoteReader GamePacenoteReader {get;} = new BasePacenoteReader();

        public IGameDataReader GameDataReader { set; get; } = new Dr1GameDataReader();
        
        public string ImageUri { get; } = "pack://application:,,,/ZTMZ.PacenoteTool.Codemasters;component/dirtrally.jpg";
        
        public Dictionary<string, IGameConfig> GameConfigurations { set; get; }

        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }

        public bool IsObsoleteConfiguration(string name) => name == UdpGameConfig.Name;
        public int Order => 1000;

        public IGamePrerequisiteChecker GamePrerequisiteChecker { get; } = new DirtMemoryPrerequisites();
        public Dictionary<string, IGameConfig> DefaultGameConfigurations { get; } = new Dictionary<string, IGameConfig>() 
        {
            { MemoryGameConfig.Name, new MemoryGameConfig { RefreshRate = DirtRally2.DefaultMemoryRate } }
        };

        public DirtRally()
        {
            this.Description = I18NLoader.Instance["game.dr1.description"];
            this.GameConfigurations = DefaultGameConfigurations;
        }

        public void OnCustomMessage(int level, string message)
        {
            onCustomMessage?.Invoke(level, message);
        }
    }
}
