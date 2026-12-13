using System;

namespace ZTMZ.PacenoteTool.Base.Game
{
    public interface IGameStageMetadataSource
    {
        bool IsTrackPending { get; }
        bool IsPlaybackPending => IsTrackPending;
        bool IsStageRestart => false;
        event Action StageMetadataChanged;
    }

    public interface IGameDataReader
    {
        GameState GameState { set; get; }
        GameData LastGameData { set; get; }
        GameData CurrentGameData { set; get; }

        string TrackName { get; }
        string CarName { get; }
        string CarClass { get; }
        event Action<GameData, GameData> onNewGameData;

        event Action<bool> onGameDataAvailabilityChanged;

        event Action<GameStateChangeEvent> onGameStateChanged;
        event Action<CarDamageEvent> onCarDamaged;

        event Action onCarReset;

        bool RequiresRunningGame => false;
        bool Initialize(IGame game);
        void Uninitialize(IGame game);
    }
}
