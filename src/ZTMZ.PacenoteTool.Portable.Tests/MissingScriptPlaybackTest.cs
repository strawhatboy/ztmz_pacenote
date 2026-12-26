using System.Reflection;
using NAudio.Wave;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

// Paths, configuration and the audio decoder are process-wide.
[Collection("Audio output recovery")]
public sealed class MissingScriptPlaybackTest : IConfigurationLocation, IAudioFileDecoder
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ztmz-missing-script-");

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void MissingDefinitionClearsPreviousStageAndKeepsRequestedRecordings(int mode, int recordings)
    {
        var paths = typeof(AppLevelVariables).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var config = typeof(Config).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previousPaths = paths.GetValue(null);
        var previousConfig = config.GetValue(null);
        var previousDecoder = AudioDecodingServices.Decoder;
        try
        {
            paths.SetValue(null, new AppLevelVariables(this));
            config.SetValue(null, new Config
            {
                SupportedAudioTypes = ["*.wav", "*.mp3", "*.aiff", "*.wma", "*.aac", "*.mp4", "*.m4a", "*.ogg"]
            });
            AudioDecodingServices.Decoder = this;
            var manager = new ProfileManager(UnavailableAudioPlaybackEngineFactory.Instance);
            var game = new TestGame();
            manager.StartReplaying(game, "previous");
            Assert.NotNull(manager.CurrentScriptReader);
            manager.AudioFiles = [new AudioFile { Distance = 700 }];
            manager.CurrentPlayIndex = 1;

            var folder = manager.GetRecordingsFolder(game, "missing");
            Assert.StartsWith(_root.FullName, folder);
            File.WriteAllBytes(Path.Combine(folder, "120.wav"), []);
            manager.StartReplaying(game, "missing", mode);

            Assert.Null(manager.CurrentScriptReader);
            Assert.Equal(0, manager.CurrentPlayIndex);
            Assert.Equal(0, manager.ScriptPacenoteCount);
            Assert.Equal(recordings, manager.AudioPacenoteCount);
            if (recordings == 0) Assert.Empty(manager.AudioFiles);
            else Assert.Equal(120, Assert.Single(manager.AudioFiles).Distance);
        }
        finally
        {
            AudioDecodingServices.Decoder = previousDecoder;
            config.SetValue(null, previousConfig);
            paths.SetValue(null, previousPaths);
            _root.Delete(recursive: true);
        }
    }

    public string GetConfiguredDataRoot() => _root.FullName;
    public void SetConfiguredDataRoot(string path) => throw new NotSupportedException();
    public DecodedAudio Decode(string fileName, int targetSampleRate, int targetChannelCount) =>
        new([.5f, -.5f], WaveFormat.CreateIeeeFloatWaveFormat(targetSampleRate, targetChannelCount));

    private sealed class TestGame : BasePacenoteReader, IGame
    {
        // RBR returns null when the selected pacenote definition is unavailable.
        public override ScriptReader ReadPacenoteRecord(string profile, IGame game, string track) =>
            track == "previous" ? new ScriptReader() : null!;

        public string Name => "Test";
        public string WindowTitle => Name;
        public string Description => Name;
        public string ImageUri => string.Empty;
        public string Executable => Name;
        public IGamePacenoteReader GamePacenoteReader => this;
        public IGameDataReader GameDataReader => null!;
        public IGamePrerequisiteChecker GamePrerequisiteChecker => null!;
        public Dictionary<string, IGameConfig> GameConfigurations { get; set; } = [];
        public Dictionary<string, IGameConfig> DefaultGameConfigurations => [];
        public event Action<int, string>? onCustomMessage;
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }
        public int Order => 0;
        public void OnCustomMessage(int level, string message) => onCustomMessage?.Invoke(level, message);
    }
}
