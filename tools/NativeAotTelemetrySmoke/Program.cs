using System.IO.MemoryMappedFiles;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WebDashboard;

Require(!RuntimeFeature.IsDynamicCodeSupported, "Run the published NativeAOT executable.");

if (OperatingSystem.IsWindows())
    CheckSharedMemoryReader();

var directory = Directory.CreateTempSubdirectory("ztmz-nativeaot-smoke-");
try
{
    Environment.SetEnvironmentVariable("ZTMZ_DATA_HOME", directory.FullName);
    Config.CONFIG_FILE = Path.Combine(directory.FullName, "config.json");
    Config.USER_CONFIG_FILE = Path.Combine(directory.FullName, "userconfig.json");
    if (args is ["--liquid-glass", var packageDirectory])
    {
        await LiquidGlassFixture.RunAsync(Path.GetFullPath(packageDirectory));
        return;
    }
    await CheckExistingFilesAsync(directory.FullName);
    await CheckReplayAsync(directory.FullName);
    await CheckDashboardPayloadAsync(directory.FullName);
    Console.WriteLine("NativeAOT telemetry smoke passed.");
}
finally
{
    ZTMZ.PacenoteTool.Base.Script.ScriptResource.LoadedInstance?.Connection.Dispose();
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    directory.Delete(recursive: true);
}

static async Task CheckReplayAsync(string root)
{
    var game = new DirtRally2();
    var legacyPath = AppLevelVariables.Instance.GetPath(
        Path.Combine(Constants.PATH_GAMES, game.Name + Constants.FILEEXT_REPLAYS));
    await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacyPath }.ToString()))
    {
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE replay (id INTEGER PRIMARY KEY, track TEXT, car TEXT, car_class TEXT,
                finish_time REAL, track_length REAL, date TEXT);
            INSERT INTO replay VALUES (11, 'Smoke stage', 'Smoke car', 'Rally', 1, 30, '2026-01-01 00:00:00');
            CREATE TABLE replay_details_per_time (id INTEGER, time REAL, distance REAL, timestamp INTEGER);
            INSERT INTO replay_details_per_time VALUES (11, 0, 0, 1), (11, 0.5, 12, 501), (11, 1, 30, 1001);
            CREATE TABLE replay_details_per_checkpoint (id INTEGER, checkpoint INTEGER, time REAL, distance REAL);
            INSERT INTO replay_details_per_checkpoint VALUES (11, 1, 1, 30);
            """;
        await command.ExecuteNonQueryAsync();
    }

    var manager = ReplayManager.Instance;
    manager.Init(Path.Combine(root, "new-replay.zdb"));
    await manager.ImportLegacyReplaysAsync([game]);
    await manager.ImportLegacyReplaysAsync([game]);
    var catalog = new ReplayCatalogService();
    var replay = (await catalog.GetReplaysAsync(game)).Single();
    Require(replay.track == "Smoke stage" && replay.available && replay.finish_time == 1,
        "Legacy replay metadata did not survive import.");
    var best = await catalog.GetBestReplayAsync(game, replay.track, replay.car_class, replay.car);
    Require(best?.id == replay.id, "Best replay lookup did not find the imported replay.");
    Require((await catalog.GetDetailsPerCheckpointAsync(replay.id)).Single().distance == 30,
        "Replay checkpoint data did not survive import.");
    var export = await catalog.ExportMotecAsync(replay.id, Path.Combine(root, "export"));
    Require(export.SampleCount >= 3 && new FileInfo(export.LogPath).Length > 0 && File.Exists(export.IndexPath),
        "MoTeC export did not write the imported telemetry.");
    await catalog.SetLockedAsync(replay.id, true);
    Require((await catalog.GetReplayAsync(replay.id)).locked, "Replay lock did not persist.");
    Console.WriteLine($"NativeAOT replay import and MoTeC export passed ({export.SampleCount} samples).");
}

static async Task CheckExistingFilesAsync(string root)
{
    File.WriteAllText(Config.CONFIG_FILE, """{"PreloadSounds":true,"SupportedAudioTypes":["*.wav"]}""");
    File.WriteAllText(Config.USER_CONFIG_FILE, """{"PreloadSounds":false}""");
    Require(!Config.Instance.PreloadSounds && Config.Instance.SupportedAudioTypes.Single() == "*.wav",
        "Existing default and user settings failed to merge.");
    Config.Instance.Save(Path.Combine(root, "saved-config.json"));
    Config.Instance.SaveUserConfig();

    var game = new DirtRally2();
    Require(GameProviderFiles.GetDirectory(typeof(DirtRally2).Assembly) ==
        Path.Combine(AppContext.BaseDirectory, Constants.PATH_GAMES),
        "The embedded game provider did not resolve its installed support directory.");
    var gamesPath = AppLevelVariables.Instance.GetPath(Constants.PATH_GAMES);
    Directory.CreateDirectory(gamesPath);
    var configPath = Path.Combine(gamesPath, $"{game.Name}.json");
    File.WriteAllText(configPath, """{"udp":{"ipaddress":"127.0.0.2","port":"18011"}}""");
    game.GameConfigurations = Config.Instance.LoadGameConfig(game);
    Require(((UdpGameConfig)game.GameConfigurations["udp"]).Port == 18011, "Legacy DR2 UDP settings were lost.");
    Config.Instance.SaveGameConfig(game);
    Require(((UdpGameConfig)Config.Instance.LoadGameConfig(game)["udp"]).IPAddress == "127.0.0.2",
        "Saved DR2 UDP settings did not round-trip.");

    var notes = Path.Combine(root, "old-roadbook.json");
    File.WriteAllText(notes, """
        [{"distance":"125","pacenote":"left_3","modifier":"none",
          "sourceAudioCue":{"providerId":"sample","modifierTypes":[2,3]}}]
        """);
    var record = ScriptReader.ReadFromJson(notes).PacenoteRecords.Single();
    Require(record.Distance == 125 && record.SourceAudioCueSpans[0].Cue.ModifierTypes.SequenceEqual(new[] { 2, 3 }),
        "The legacy roadbook lost the nested co-driver audio cue.");

    var voicePath = Path.Combine(root, "test-codriver");
    Directory.CreateDirectory(voicePath);
    File.Copy(Path.Combine(AppContext.BaseDirectory, "data.zdb"), Path.Combine(root, "data.zdb"));
    File.WriteAllText(Path.Combine(voicePath, Constants.CODRIVER_PACKAGE_INFO_FILENAME),
        """{"NAME":"Test co-driver","version":"1.0","integrity_simple":"0.75"}""");
    var voice = await CoDriverPackage.Load(voicePath);
    Require(voice.Info.name == "Test co-driver" && voice.Info.version == "1.0",
        "Legacy co-driver metadata was lost.");
}

static void CheckSharedMemoryReader()
{
    var mappingName = "ztmz-nativeaot-smoke-" + Guid.NewGuid().ToString("N");
    using var file = MemoryMappedFile.CreateNew(mappingName, sizeof(int));
    using var view = file.CreateViewAccessor();
    view.Write(0, 23);
    using var reader = new SmokeReader(mappingName);
    Require(reader.TryOpenAllDebounced(), "The registered reader did not open its mapping.");
    Require(reader.ReadUnsafe<int>() == 23, "The mapped telemetry value was lost.");
    reader.CloseAll();
    Require(!reader.IsAnyConnected, "The telemetry mapping stayed open after CloseAll.");
    Require(reader.TryOpenAll(), "The telemetry mapping could not be reopened.");
}

static async Task CheckDashboardPayloadAsync(string root)
{
    using var server = new WebDashboardServer { LoopbackOnly = true, Port = 0 };
    server.Initialize([new WebDashboardDefinition
    {
        Id = "smoke",
        Name = "Smoke dashboard",
        PackagePath = root,
        SettingsProvider = () => new Dictionary<string, object> { ["showDamage"] = true, ["scale"] = 1.25 }
    }], root, root);
    server.Start();
    using var http = new HttpClient();
    using var catalog = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{server.Port}/api/dashboards"));
    Require(catalog.RootElement[0].GetProperty("name").GetString() == "Smoke dashboard",
        "The dashboard list endpoint lost its metadata.");
    using var package = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{server.Port}/api/dashboard/0"));
    Require(package.RootElement.GetProperty("settings").GetProperty("scale").GetDouble() == 1.25,
        "The dashboard package endpoint lost saved settings.");
    using var socket = new ClientWebSocket();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var cancellationToken = timeout.Token;
    await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}/ws"), cancellationToken);
    await socket.SendAsync(
        "{\"type\":\"browserLuaCapabilities\",\"supported\":true}"u8.ToArray(),
        WebSocketMessageType.Text, true, cancellationToken);

    var now = DateTimeOffset.UtcNow;
    var telemetry = new GameData
    {
        ForceFeedback = new("smoke", now) { OutputFraction = -0.375f },
        GameSpecificData = new DirtRawData { Time = 7, SpeedX = 42 },
        CarDamage = CarDamageSnapshot.Unavailable("smoke") with
        {
            Dashboard = new() { IsAvailable = true, EngineAvailable = true, EngineSeverity = 3 }
        }
    };
    var context = new GameContext
    {
        CurrentPacenote = new(25, [new("left_3", ["tightens"])], now, "smoke", "roadbook", "stage")
        {
            GroupId = "smoke-note"
        }
    };
    var scene = new WebDashboardBrowserLuaScene([], new(false, 0, 0, 0, 60, 1920, 1080));
    var pendingFrame = ReceiveFrameAsync(socket, cancellationToken);
    while (!pendingFrame.IsCompleted)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await server.BroadcastBrowserLuaTelemetryAsync(scene, telemetry, context);
        await Task.WhenAny(pendingFrame, Task.Delay(25, cancellationToken));
    }

    using var frame = await pendingFrame;
    var data = frame.RootElement.GetProperty("data");
    Require(data.GetProperty("ForceFeedback").GetProperty("OutputFraction").GetSingle() == -0.375f,
        "The dashboard payload lost force feedback.");
    Require(data.GetProperty("CarDamage").GetProperty("Dashboard").GetProperty("EngineSeverity").GetInt32() == 3,
        "The dashboard payload lost engine damage.");
    Require(data.GetProperty("GameSpecificDataText").GetString()!.Contains("SpeedX: 42", StringComparison.Ordinal),
        "The debug dashboard lost raw DR2 telemetry.");
    var recent = frame.RootElement.GetProperty("context").GetProperty("RecentPacenotes")[0];
    Require(recent.GetProperty("GroupId").GetString() == "smoke-note" &&
        recent.GetProperty("Tokens")[0].GetProperty("Modifiers")[0].GetString() == "tightens",
        "The dashboard payload lost the pacenote or its modifier.");

    await server.BroadcastGameData(telemetry, context, [new FillRectangleCommand { X = 12 }]);
    using var drawingFrame = await ReceiveFrameAsync(socket, cancellationToken);
    var command = drawingFrame.RootElement.GetProperty("commands")[0];
    Require(command.GetProperty("type").GetString() == "fillRectangle" && command.GetProperty("x").GetSingle() == 12,
        "The drawing protocol lost the command type or its parameters.");
}

static async Task<JsonDocument> ReceiveFrameAsync(ClientWebSocket socket, CancellationToken cancellationToken)
{
    using var frame = new MemoryStream();
    var buffer = new byte[4096];
    WebSocketReceiveResult result;
    do
    {
        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
        Require(result.MessageType == WebSocketMessageType.Text, "Expected a dashboard JSON frame.");
        frame.Write(buffer, 0, result.Count);
    } while (!result.EndOfMessage);

    return JsonDocument.Parse(frame.ToArray());
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

sealed class SmokeReader : SharedMemoryGameReader
{
    public SmokeReader(string mappingName) => AddReader<int>(mappingName);
}
