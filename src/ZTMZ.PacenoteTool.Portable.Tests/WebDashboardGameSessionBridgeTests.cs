using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class WebDashboardGameSessionBridgeTests
{
    [Theory]
    [InlineData(GameState.Racing)]
    [InlineData(GameState.Paused)]
    public void JoiningAnOngoingStageSeedsMetadataWithoutAnotherStageEvent(GameState state)
    {
        var game = new RunningGame();
        game.Reader.GameState = state;
        using var tool = new ZTMZPacenoteTool();
        using var dashboard = new WebDashboardRuntime();
        try
        {
            Assert.True(tool.ActivateGame(game));
            using var bridge = new WebDashboardGameSessionBridge(tool, dashboard);
            Assert.Equal("Fury Lake Depart", bridge.Context.TrackName);
            Assert.Equal("Fiesta R5", bridge.Context.CarName);
            Assert.Equal("R5", bridge.Context.CarClass);
            Assert.Equal((int)state, bridge.Context.GameState);
            Assert.Equal(tool.CurrentScriptAuthor, bridge.Context.ScriptAuthor);
        }
        finally { game.IsInitialized = false; }
    }

    [Fact]
    public void ReloadDuringAStageRehydratesTheNewBridge()
    {
        var game = new RunningGame();
        using var tool = new ZTMZPacenoteTool();
        using var dashboard = new WebDashboardRuntime();
        try
        {
            tool.ActivateGame(game);
            using (var original = new WebDashboardGameSessionBridge(tool, dashboard))
                Assert.Equal("Fury Lake Depart", original.Context.TrackName);
            game.Reader.TrackName = "Next stage";
            game.Reader.CarName = "Next car";
            using var reloaded = new WebDashboardGameSessionBridge(tool, dashboard);
            Assert.Equal("Next stage", reloaded.Context.TrackName);
            Assert.Equal("Next car", reloaded.Context.CarName);
        }
        finally { game.IsInitialized = false; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothRenderersReceiveTimedReplayAndClearItOnGameExit(bool hasCheckpoints)
    {
        var game = new RunningGame();
        game.Reader.CurrentGameData = new() { Time = 55, LapTime = 55, LapDistance = 500, TrackLength = 1000, CompletionRate = .5f };
        using var tool = new ZTMZPacenoteTool();
        using var dashboard = new WebDashboardRuntime();
        try
        {
            tool.ActivateGame(game);
            tool.BestLocalReplay = new() { finish_time = 100, track_length = 1000 };
            tool.BestLocalReplayDetailsPerCheckpoints = hasCheckpoints ? [new()] : [];
            tool.BestLocalReplayDetailsPerTimes = [new() { time = 0, distance = 0 }, new() { time = 100, distance = 1000 }];
            using var web = new WebDashboardGameSessionBridge(tool, dashboard);
            var native = new GameContext();
            using var session = new DashboardGameSessionContext(tool, native, (_, _) => { });
            Assert.True(web.Context.LocalReplayValid);
            Assert.True(web.Context.LocalReplayComparison.Valid);
            Assert.Equal(5f, web.Context.LocalReplayComparison.DeltaAtCurrentProgress);
            Assert.Equal(web.Context.LocalReplayComparison.DeltaAtCurrentProgress, native.LocalReplayComparison.DeltaAtCurrentProgress);
            Assert.Equal(100f, native.LocalReplayFinishTime);
            ToolEventTestSource.Raise(tool, "onGameUninitialized", game);
            Assert.False(web.Context.LocalReplayValid);
            Assert.False(native.LocalReplayValid);
            Assert.False(web.Context.LocalReplayComparison.Valid);
            Assert.Empty(native.LocalReplayDetailsPerTimes);
            // Replay loading is asynchronous; completion can arrive after exit
            // while Core still keeps this game selected.
            ToolEventTestSource.Raise(tool, "onLocalReplayLoaded", true);
            Assert.False(web.Context.LocalReplayValid);
            Assert.False(native.LocalReplayValid);
        }
        finally { game.IsInitialized = false; }
    }

    // Already initialized to model a stage whose startup events predate the dashboard.
    private sealed class RunningGame : IGame
    {
        public Reader Reader { get; } = new();
        public string WindowTitle => "Test";
        public string Name => "Test";
        public string Description => "";
        public string ImageUri => "";
        public string Executable => "Test";
        public IGamePacenoteReader GamePacenoteReader => null!;
        public IGameDataReader GameDataReader => Reader;
        public IGamePrerequisiteChecker GamePrerequisiteChecker => null!;
        public Dictionary<string, IGameConfig> GameConfigurations { get; set; } = [];
        public Dictionary<string, IGameConfig> DefaultGameConfigurations => [];
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; } = true;
        public int Order => 0;
        public event Action<int, string>? onCustomMessage;
        public void OnCustomMessage(int level, string message) => onCustomMessage?.Invoke(level, message);
    }

    private sealed class Reader : IGameDataReader
    {
        public GameState GameState { get; set; } = GameState.Racing;
        public GameData LastGameData { get; set; }
        public GameData CurrentGameData { get; set; } = new() { LapDistance = 547, Speed = 57 };
        public string TrackName { get; set; } = "Fury Lake Depart";
        public string CarName { get; set; } = "Fiesta R5";
        public string CarClass => "R5";
        public event Action<GameData, GameData>? onNewGameData { add { } remove { } }
        public event Action<bool>? onGameDataAvailabilityChanged { add { } remove { } }
        public event Action<GameStateChangeEvent>? onGameStateChanged { add { } remove { } }
        public event Action<CarDamageEvent>? onCarDamaged { add { } remove { } }
        public event Action? onCarReset { add { } remove { } }
        public bool Initialize(IGame game) => true;
        public void Uninitialize(IGame game) { }
    }
}
