using System.Buffers.Binary;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

public class WrcGenerationsIntegrationTests
{
    [Theory]
    [InlineData("keep_into", "hold/into")]
    [InlineData("keep_in", "keep_in")]
    [InlineData("def_dont_cut", "important/dont_cut")]
    [InlineData("dont_cut", "dont_cut")]
    [InlineData("DONUT", "reverse_donut")]
    [InlineData("UNDER_BRIDGE", "under_bridge")]
    [InlineData("under_arch", "under_arch")]
    [InlineData("go_back", "go_back")]
    [InlineData("around_panels", "around_sign")]
    [InlineData("forest", "forest")]
    [InlineData("canyon", "canyon")]
    [InlineData("tightens_7", "tightens_to_7")]
    [InlineData("go_left", "left")]
    public void AuditedSemanticsResolveAgainstPackagedDatabase(string atom, string expected)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(AppContext.BaseDirectory, "TestData", "official-data.zdb"),
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT filename FROM pacenote_filenames";
        using var rows = command.ExecuteReader();
        var vocabulary = new HashSet<string>(StringComparer.Ordinal);
        while (rows.Read()) vocabulary.Add(rows.GetString(0));
        Assert.True(WrcGenerationsTokenMapper.TryMap(atom, vocabulary, out var tokens));
        Assert.Equal(expected.Split('/'), tokens);
    }

    [Fact]
    public void WrcGoComesFromCountdownRatherThanCrossingStartLine()
    {
        IGamePacenoteSourcePolicy policy = new WrcGenerations();
        Assert.False(policy.UseTelemetryGoSound);
        Assert.True(WrcGenerationsLiveSession.TryGetCountdownSound("ztmz:/countdown/0", out var go));
        Assert.Equal(ZTMZ.PacenoteTool.Base.Constants.SYSTEM_GO, go);
        Assert.False(WrcGenerationsLiveSession.TryGetCountdownSound("MALE/IMMERSION_START_02", out _));
        Assert.False(WrcGenerationsLiveSession.TryGetCountdownSound("event:/GUI/Start", out _));
        Assert.False(WrcGenerationsLiveSession.TryGetCountdownSound("ztmz:/countdown/6", out _));
    }

    [Fact]
    public async Task CountdownPipeUsesImmediateSystemSoundsAndRejectsStaleGo()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pid = Random.Shared.Next(100000, int.MaxValue);
        var cues = new System.Collections.Concurrent.ConcurrentQueue<LivePacenoteEvent>();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new WrcGenerationsLiveSession(pid, "", evt =>
        {
            cues.Enqueue(evt);
            if (evt.SystemSoundToken == ZTMZ.PacenoteTool.Base.Constants.SYSTEM_GO) completed.TrySetResult();
        }, () => WrcGenerationsPacenoteCatalog.Parse(
            "PaceNotes = {\n LEFT_3 = { DetailedSound = \"Atom_LEFT_3\" },\n}\n",
            "PaceNoteBlocks = {\n Block_0000 = { \"LEFT_3\" },\n}\n"), new HashSet<string>());
        await using var client = new System.IO.Pipes.NamedPipeClientStream(".", $"ZTMZ.WRCG.Live.v1.{pid}", System.IO.Pipes.PipeDirection.Out, System.IO.Pipes.PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        await using var writer = new StreamWriter(client) { AutoFlush = true };
        await writer.WriteLineAsync("READY");
        await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await writer.WriteLineAsync($"{Environment.TickCount64 - 10000}\tztmz:/countdown/0");
        for (var i = 3; i >= 0; --i)
            await writer.WriteLineAsync($"{Environment.TickCount64}\tztmz:/countdown/{i}");
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, cues.Count);
        Assert.Equal(new[] { "system_countdown_3", "system_countdown_2", "system_countdown_1", ZTMZ.PacenoteTool.Base.Constants.SYSTEM_GO }, cues.Select(c => c.SystemSoundToken));
        Assert.All(cues, cue => Assert.False(cue.SystemSoundSequential));
    }

    [Fact]
    public void FinishRequiresResultTimeAndDoesNotConfusePauseOrRestart()
    {
        long now = 0;
        var reader = new WrcGenerationsGameDataReader(() => now);
        var states = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += states.Add;
        void Send(float lap, float result, float distance)
        {
            var finished = result > 0 ? result / 1000f : (float?)null;
            var session = new WrcGenerationsSessionSnapshot("stage", "Harju", "Puma", "WRC", false, 0, 0);
            reader.ProcessMemoryFrame(session, new(new GameData { LapTime = lap, LapDistance = distance }, finished));
        }
        Send(20, -27833, 100);
        Send(21, -27833, 110);
        now = 1000;
        Send(21, -27833, 110);
        Assert.Equal(GameState.Paused, reader.GameState);
        Send(379.473f, -27833, 2264);
        Send(379.457f, 379457, 2264.675f);
        Send(379.457f, 379457, 2264.675f);
        var finish = Assert.Single(states.Where(e => e.NewGameState == GameState.RaceEnd));
        Assert.Equal(GameStateRaceEnd.Normal, finish.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
        Assert.Equal(379.457f, (float)finish.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Send(0, 0, -1);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        Send(.054f, -27833, -1);
        Assert.Equal(GameState.Racing, reader.GameState);
    }

    [Theory]
    [InlineData(20, 19000)]
    [InlineData(0, 0)]
    [InlineData(20, -27833)]
    [InlineData(20, 20000.5f)]
    public void InvalidOrUnrelatedResultIsNotFinish(float lap, float result)
    {
        var packet = new byte[280];
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(4, 4), lap);
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(248, 4), result);
        Assert.False(WrcGenerationsTelemetry.TryGetFinishTime(packet, out _));
    }
    [Theory]
    [InlineData(GameState.RaceBegin, true)]
    [InlineData(GameState.CountingDown, true)]
    [InlineData(GameState.AdHocRaceBegin, true)]
    [InlineData(GameState.Racing, true)]
    [InlineData(GameState.Unknown, false)]
    [InlineData(GameState.Paused, false)]
    [InlineData(GameState.RaceEnd, false)]
    public void PreStartCallsAreAllowedOnlyInPreparedStageStates(GameState state, bool expected)
    {
        Assert.Equal(expected, GamePacenoteSourcePolicy.AllowsLivePlayback(new WrcGenerations(), state));
        var acr = (ZTMZ.PacenoteTool.AC.ACRally)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ZTMZ.PacenoteTool.AC.ACRally));
        Assert.Equal(state == GameState.Racing, GamePacenoteSourcePolicy.AllowsLivePlayback(acr, state));
    }

    [Fact]
    public void VoiceOnlyPlaybackRequiresAnEnabledConnectionAndMissingTelemetry()
    {
        long now = 0;
        using var reader = new WrcGenerationsGameDataReader(() => now);
        var game = new WrcGenerations();
        var config = (WrcGenerationsConfig)game.GameConfigurations[WrcGenerationsConfig.Name];
        var changes = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += changes.Add;
        Assert.False(((ILivePacenoteAvailability)reader).CanPlayWithoutTelemetry);
        Assert.False(reader.AllowsVoiceOnlyPlayback(null, true));
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
        config.ControlsEnabled = true;
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, false));
        Assert.True(reader.AllowsVoiceOnlyPlayback(game, true));

        // A valid frame can arrive before either a stage start or the availability timer.
        reader.ProcessMemoryFrame(new("stage", "Harju", "Puma", "WRC", false, 0, 0),
            new(new GameData { LapDistance = 1, LapTime = 0 }, null));
        Assert.Equal(GameState.Unknown, reader.GameState);
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
        now = 2500;
        Assert.True(reader.AllowsVoiceOnlyPlayback(game, true));
        config.ControlsEnabled = false;
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
        Assert.Empty(changes);
    }

    [Theory]
    [InlineData(GameState.Paused)]
    [InlineData(GameState.RaceEnd)]
    public void MissingTelemetryDoesNotOverrideAKnownPauseOrFinish(GameState state)
    {
        var game = new WrcGenerations();
        ((WrcGenerationsConfig)game.GameConfigurations[WrcGenerationsConfig.Name]).ControlsEnabled = true;
        using var reader = new WrcGenerationsGameDataReader { GameState = state };
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
        Assert.Equal(state, reader.GameState);
    }

    [Theory]
    [InlineData(GameState.Paused)]
    [InlineData(GameState.RaceEnd)]
    public void ProtonDisconnectClearsOldStageBeforeVoiceOnlyReconnect(GameState previousState)
    {
        var game = new WrcGenerations();
        ((WrcGenerationsConfig)game.GameConfigurations[WrcGenerationsConfig.Name]).ControlsEnabled = true;
        var source = new KtProtonGenerationsSource(() => 0);
        using var reader = new WrcGenerationsGameDataReader(source, () => 0);
        var availability = new List<bool>();
        reader.onGameDataAvailabilityChanged += availability.Add;
        var session = new WrcGenerationsSessionSnapshot("stage", "Harju", "Puma", "WRC", false, 0, 0);
        var sample = new KtProtonMessage("snapshot")
        {
            Generations = new(session, null, null, null)
            {
                Telemetry = new(new GameData { LapTime = 21, LapDistance = 200, Speed = 51 }, null)
            }
        };
        reader.ApplyProtonMessage(source, sample);
        reader.ApplyProtonMessage(source, sample);
        reader.RefreshAvailability();
        reader.GameState = previousState;

        reader.ApplyProtonMessage(source, new("snapshot") { Generations = new(null, null, null, null) });
        Assert.Equal(previousState, reader.GameState);
        Assert.Equal("Harju", reader.TrackName);
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
        Assert.True(Assert.Single(availability));

        reader.ApplyProtonMessage(source, null);
        reader.ApplyProtonMessage(source, null);
        Assert.Equal(new[] { true, false }, availability);
        Assert.Equal(GameState.Unknown, reader.GameState);
        Assert.Empty(reader.TrackName);
        Assert.Empty(reader.CarName);
        Assert.Equal(0, reader.CurrentGameData.Speed);
        Assert.Equal(0, reader.LastGameData.Speed);
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, false));
        Assert.True(reader.AllowsVoiceOnlyPlayback(game, true));
        reader.ApplyProtonMessage(source, sample);
        Assert.Equal(GameState.AdHocRaceBegin, reader.GameState);
        Assert.False(reader.AllowsVoiceOnlyPlayback(game, true));
    }

    [Fact]
    public async Task VoiceOnlyStatusRequiresConfirmedIncompatibilityAndClearsAfterRecovery()
    {
        long now = 0;
        using var reader = new WrcGenerationsGameDataReader(() => now);
        await reader.DiscoverMetadataAsync(() => null);
        Assert.Equal("game.wrcg.connected", reader.ResolveStatusKey(true));
        for (int i = 0; i < 2; i++)
        {
            now += 5000;
            await reader.DiscoverMetadataAsync(() => throw new IOException("Scene still loading"));
            Assert.Equal("game.wrcg.connected", reader.ResolveStatusKey(true));
        }
        now += 5000;
        await reader.DiscoverMetadataAsync(() => throw new NotSupportedException("Incompatible session layout"));
        Assert.Equal("game.wrcg.voiceOnly", reader.ResolveStatusKey(true));
        Assert.Equal("game.wrcg.disconnected", reader.StatusKey);
        now += 5000;
        await reader.DiscoverMetadataAsync(() => new KtProtonGenerationsSource());
        Assert.Equal("game.wrcg.connected", reader.ResolveStatusKey(true));
    }

    [Theory]
    [InlineData(0, 2, 2, 6, true)]
    [InlineData(2, 2, 6, 0, false)]
    [InlineData(0, 2, 2, 7, false)]
    public void FmodCompatibilityUsesAllFourWindowsVersionParts(int major, int minor, int build, int revision, bool expected)
        => Assert.Equal(expected, WrcGenerationsIntegrationProvider.IsVerifiedFmodVersion(major, minor, build, revision));

    [Fact]
    public void BridgeControlsUseSharedContractAndRequireOptIn()
    {
        var game = new WrcGenerations();
        var bridge = Assert.IsAssignableFrom<ILocalGameBridgeControl>(game);
        Assert.False(bridge.GetLocalBridgeDiagnostics().IsEnabled);
        ((WrcGenerationsConfig)game.GameConfigurations[WrcGenerationsConfig.Name]).ControlsEnabled = true;
        Assert.True(bridge.GetLocalBridgeDiagnostics().IsEnabled);
        Assert.Equal("game.wrcg.warning", bridge.InjectionWarningKey);
    }
    [Fact]
    public async Task SanremoStageCallsFollowGoInOrderIncludingTheRepeatedLeftTwo()
    {
        if (!OperatingSystem.IsWindows()) return;
        var catalog = WrcGenerationsPacenoteCatalog.Parse("""
            PaceNotes = {
              m50 = { DetailedSound = "Atom_m50" },
              caution2 = { DetailedSound = "Atom_caution2" },
              LEFT_2 = { DetailedSound = "Atom_LEFT_2" },
              narrows2 = { DetailedSound = "Atom_narrows2" },
              _and = { DetailedSound = "Atom__and" },
              LEFT_3 = { DetailedSound = "Atom_LEFT_3" },
              _into = { DetailedSound = "Atom__into" },
              RIGHT_2 = { DetailedSound = "Atom_RIGHT_2" },
            }
            """, """
            PaceNoteBlocks = {
              Block_5414 = { "caution2", "LEFT_2", "narrows2", "_and", "LEFT_2" },
              Block_5415 = { "_and", "LEFT_3", "_into", "RIGHT_2" },
            }
            """);
        var game = new WrcGenerations();
        using var reader = (WrcGenerationsGameDataReader)game.GameDataReader;
        var stage = new WrcGenerationsSessionSnapshot("stage", "Rally Sanremo - Ronde", "Car", "WRC", false, 0, 0);
        reader.ProcessMemoryFrame(stage, new(new GameData { LapDistance = -5 }, null));
        var pid = Random.Shared.Next(100000, int.MaxValue);
        var calls = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new WrcGenerationsLiveSession(pid, "", evt =>
        {
            if (evt.SystemSoundToken == ZTMZ.PacenoteTool.Base.Constants.SYSTEM_GO)
                reader.ProcessMemoryFrame(stage, new(new GameData { LapTime = 1, LapDistance = 5 }, null));
            else if (GamePacenoteSourcePolicy.AllowsLivePlayback(game, reader.GameState))
                calls.Add(string.Join("/", evt.Record.Pacenotes.Select(note => note.Note)));
            if (evt.SourceResourceName == "MALE/Block_5415") done.TrySetResult();
        }, () => catalog, new HashSet<string> { "50", "caution", "2_left", "narrows", "and", "3_left", "into", "2_right" });
        await using var client = new System.IO.Pipes.NamedPipeClientStream(".", $"ZTMZ.WRCG.Live.v1.{pid}",
            System.IO.Pipes.PipeDirection.Out, System.IO.Pipes.PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        await using var writer = new StreamWriter(client) { AutoFlush = true };
        await writer.WriteLineAsync("READY");
        await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        foreach (var resource in new[] { "ztmz:/countdown/0", "MALE/Atom_m50", "MALE/Block_5414", "MALE/Block_5415" })
            await writer.WriteLineAsync($"{Environment.TickCount64}\t{resource}");
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Equal(["50", "caution/2_left/narrows/and/2_left", "and/3_left/into/2_right"], calls);
    }

    [Fact]
    public async Task PipeHandshakeRejectsStaleCallsAndPublishesMappedCall()
    {
        if (!OperatingSystem.IsWindows()) return;
        var notes="PaceNotes = {\n LEFT_3 = { DetailedSound = \"Atom_LEFT_3\" },\n}\n";
        var blocks="PaceNoteBlocks = {\n Block_0000 = { \"LEFT_3\" },\n}\n";
        var pid=Random.Shared.Next(100000, int.MaxValue);
        var received=new TaskCompletionSource<LivePacenoteEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session=new WrcGenerationsLiveSession(pid,"",evt=>received.TrySetResult(evt),
            ()=>WrcGenerationsPacenoteCatalog.Parse(notes,blocks),new HashSet<string>{"3_left"});
        await using var client=new System.IO.Pipes.NamedPipeClientStream(".",$"ZTMZ.WRCG.Live.v1.{pid}",System.IO.Pipes.PipeDirection.Out,System.IO.Pipes.PipeOptions.Asynchronous);
        await client.ConnectAsync(5000);
        await using var writer=new StreamWriter(client){AutoFlush=true};
        await writer.WriteLineAsync("READY");
        await session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await writer.WriteLineAsync($"{Environment.TickCount64-10000}\tMALE/Block_0000");
        await writer.WriteLineAsync($"{Environment.TickCount64}\tFEMALE/IMMERSION_START_02");
        await writer.WriteLineAsync($"{Environment.TickCount64}\tFEMALE/Atom_LEFT_3");
        var result=await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("FEMALE/Atom_LEFT_3",result.SourceResourceName);
        Assert.Equal("3_left",Assert.Single(result.Record.Pacenotes).Note);
    }

    [Fact]
    public void LateAttachmentPreparesBeforeRacingAndRestartPreparesAgain()
    {
        var reader = new WrcGenerationsGameDataReader();
        var states = new List<GameState>();
        reader.onGameStateChanged += e => states.Add(e.NewGameState);
        void Send(float time, float distance)
        {
            var session = new WrcGenerationsSessionSnapshot("stage", "Harju", "Puma", "WRC", false, 0, 0);
            reader.ProcessMemoryFrame(session, new(new GameData { LapTime = time, LapDistance = distance }, null));
        }
        Send(40,300);
        var game = new WrcGenerations();
        Assert.True(GamePacenoteSourcePolicy.AllowsLivePlayback(game, reader.GameState));
        Assert.False(GamePacenoteSourcePolicy.AllowsDistancePlayback(game));
        Assert.Equal(300, reader.CurrentGameData.LapDistance);
        Send(40.1f,301);Send(40.084f,301);Send(0,-1);Send(.1f,1);
        Assert.Equal(new[]{GameState.AdHocRaceBegin,GameState.Racing,GameState.RaceBegin,GameState.Racing},states);
    }

    [Fact]
    public void TokenMappingPreservesDirectionAndShortModifier()
    {
        var vocabulary = new HashSet<string>{"3_left","short","hard","brake","tightens_to_2","twisty_left","2"};
        Assert.True(WrcGenerationsTokenMapper.TryMap("LEFT_3_SHORT",vocabulary,out var tokens));
        Assert.Equal(new[]{"3_left","short"},tokens);
        Assert.True(WrcGenerationsTokenMapper.TryMap("hard_brake",vocabulary,out tokens));
        Assert.Equal(new[]{"hard","brake"},tokens);
        Assert.True(WrcGenerationsTokenMapper.TryMap("LEFT_RIGHT_2",vocabulary,out tokens));
        Assert.Equal(new[]{"twisty_left","2"},tokens);
        Assert.False(WrcGenerationsTokenMapper.TryMap("unknown_warning",vocabulary,out tokens));
        Assert.Empty(tokens);
    }

    [Theory]
    [InlineData("CHICANE_LEFT", "right_entry_chicane")]
    [InlineData("CHICANE_RIGHT", "left_entry_chicane")]
    [InlineData("CHICANE_LEFTENTRY", "left_entry_chicane")]
    [InlineData("CHICANE_RIGHTENTRY", "right_entry_chicane")]
    public void ChicanesDistinguishFirstTurnFromEntrySide(string atom, string expected)
    {
        var catalog = WrcGenerationsPacenoteCatalog.Parse(
            $"PaceNotes = {{\n {atom} = {{ DetailedSound = \"Atom_{atom}\" }},\n}}\n",
            $"PaceNoteBlocks = {{\n Block_0000 = {{ \"{atom}\" }},\n}}\n");
        var vocabulary = new HashSet<string> { "left_entry_chicane", "right_entry_chicane" };
        foreach (var resource in new[] { $"MALE/Atom_{atom}", $"FEMALE/Atom_{atom}", "MALE/Block_0000" })
        {
            Assert.True(catalog.TryResolve(resource, out var atoms));
            Assert.True(WrcGenerationsTokenMapper.TryMap(Assert.Single(atoms), vocabulary, out var tokens));
            Assert.Equal(expected, Assert.Single(tokens));
        }
    }

    [Fact]
    public void WrcgRequiresOnlyGameMemoryForTelemetry()
    {
        var game = new WrcGenerations();
        Assert.True(game.GameDataReader.RequiresRunningGame);
        Assert.False(game.GameDataReader is UdpGameDataReader);
        Assert.DoesNotContain(UdpGameConfig.Name, game.DefaultGameConfigurations.Keys);
        Assert.DoesNotContain(game.IntegrationProviders.SelectMany(p => p.Fields), f => f.Id == "forwarded");
        Assert.True(game.GamePrerequisiteChecker.CheckPrerequisites(game).IsOK);
        game.GamePrerequisiteChecker.ForceFix(game);
    }
}
