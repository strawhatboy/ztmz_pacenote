using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NAudio.Wave;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using ScriptResource = ZTMZ.PacenoteTool.Base.Script.ScriptResource;

namespace ZTMZ.PacenoteTool.Portable.Tests;

// Config, paths, the token dictionary and decoder are process-wide.
[Collection("Audio output recovery")]
public sealed class StageCodriverSwitchTest
{
    private const string Turn = "synthetic_turn";
    private const string Modifier = "synthetic_modifier";
    private const int TurnId = 42;
    private const float A = .125f, B = .5f, C = .875f, Recording = .75f;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SwitchingDuringRaceUsesNewVoiceForScriptLiveAndPreviewWithoutLosingPosition(bool preload)
    {
        using var data = new TestStage(preload);
        var output = data.Output;
        var manager = data.Manager;
        var controls = data.Controls;
        data.InstallVoice("a", A);
        data.InstallVoice("b", B);

        Assert.True(controls.TrySelectCodriver("id:a"));
        // Await the initial warm-up as well, so no lazy decoder can outlive the temporary settings.
        manager.PlayExample();
        await output.Expect(A);
        data.BeginRace();
        var recording = new AudioFile { Distance = 100, Sound = new([Recording, -Recording]) };
        manager.AudioFiles = [Script(-1), Script(100, withModifier: false), Script(100), recording, Script(200)];
        manager.PrepareScriptAudio();
        if (!preload) Assert.Equal(1, data.Reads["a-" + Modifier]);
        manager.PlayMinusScript();
        await output.Expect(A, A / 2);
        Assert.True(manager.Play());
        await output.Expect(A);
        Assert.Equal(2, manager.CurrentPlayIndex);
        // Stage timing already inspected the next call while voice A was selected.
        Assert.Equal(new[] { A, -A, A / 2, -A / 2 }, manager.CurrentAudioFile.Sound.AudioData);

        Assert.True(controls.TrySelectCodriver("id:b"));
        Assert.Equal("b", controls.GetSnapshot().SelectedCodriver?.id);
        Assert.Equal(2, manager.CurrentPlayIndex);
        manager.CurrentPlaySpeed = 1.125f;
        Assert.True(controls.TryPlayExample());
        await output.Expect(B);
        Assert.Equal(1.125f, manager.CurrentPlaySpeed);
        Assert.True(manager.PlayLivePacenote(Record(42)));
        await output.Expect(B, B / 2);
        Assert.Equal(2, manager.CurrentPlayIndex);
        Assert.True(manager.Play());
        await output.Expect(B, B / 2);
        Assert.Same(recording, manager.CurrentAudioFile);
        Assert.True(manager.Play());
        await output.Expect(Recording);
        Assert.True(manager.Play());
        await output.Expect(B, B / 2);
        Assert.False(manager.Play());

        manager.ReIndex(100);
        Assert.Equal(1, manager.CurrentPlayIndex);
        Assert.True(manager.Play());
        await output.Expect(B);
        Assert.True(controls.TrySelectCodriver("id:a"));
        Assert.True(manager.Play());
        await output.Expect(A, A / 2);
        Assert.Same(recording, manager.CurrentAudioFile);
        Assert.True(controls.GetSnapshot().IsStageActive);
        manager.ReIndex(200);
        Assert.True(manager.Play());
        await output.Expect(A, A / 2);

        if (preload)
            Assert.Empty(data.Reads);
        else
        {
            Assert.Equal(4, data.Reads.Count);
            foreach (var id in new[] { "a", "b" })
            {
                Assert.Equal(1, data.Reads[id + "-" + Turn]);
                Assert.Equal(1, data.Reads[id + "-" + Modifier]);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SwitchingVoiceKeepsTheSpeakingCallAndChangesWaitingScriptAndLiveCalls(bool preload)
    {
        using var stage = new TestStage(preload);
        stage.InstallVoice("b", B);
        var mixer = stage.StartMixer(new VoiceOnlyGame(), sequential: true);
        var manager = stage.Manager;
        manager.AudioFiles = [Script(100), Script(110, false), Script(120, false)];
        manager.PrepareScriptAudio();
        Assert.True(manager.Play());
        Assert.True(manager.Play());
        Assert.True(manager.PlayLivePacenote(Record(115)));
        mixer.Expect(A); // Only the first frame of the first turn has reached the device.

        Assert.True(stage.Controls.TrySelectCodriver("id:b"));
        Assert.True(manager.Play());
        mixer.Expect(A / 2); // Finish that turn in the original voice.
        await mixer.ExpectNextCall(B); // Waiting scripted turn
        await mixer.ExpectNextCall(B); // Waiting live turn and its modifier
        mixer.Expect(B / 2);
        await mixer.ExpectNextCall(B); // Newly triggered turn
        mixer.Expect(0);
        Assert.Equal(3, manager.CurrentPlayIndex);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RaceEndStopsPlayingAndWaitingStageCallsButKeepsThePreview(bool preload, bool sequential)
    {
        using var stage = new TestStage(preload);
        var game = new VoiceOnlyGame();
        var mixer = stage.StartMixer(game, sequential);
        var manager = stage.Manager;
        manager.AudioFiles = [Script(100)];
        manager.PrepareScriptAudio();
        Assert.True(manager.Play());
        Assert.True(manager.PlayLivePacenote(Record(110)));
        Assert.True(manager.PlayPreview(new([B, -B, Recording, -Recording]), 1f));
        mixer.Expect(B + (sequential ? A : A + A));

        game.ChangeState(GameState.RaceEnd);
        Assert.False(stage.Controls.GetSnapshot().IsStageActive);
        mixer.Expect(Recording);
        mixer.Expect(0);
        mixer.Expect(0);
    }

    [Theory]
    [InlineData(GameStateRaceEnd.Normal, B)]
    [InlineData(GameStateRaceEnd.Retired, C)]
    public void LosingTelemetryImmediatelyAfterRaceEndStillPlaysTheResultOnce(GameStateRaceEnd result, float expected)
    {
        using var stage = new TestStage(preload: true);
        var game = new VoiceOnlyGame();
        var mixer = stage.StartMixer(game, sequential: true);
        Config.Instance.PlayStartAndEndSound = true;
        var voice = stage.Manager.CoDriverPackages["a"];
        voice.tokens[Constants.SYSTEM_END_STAGE] = [new([B, -B])];
        voice.tokens[Constants.SYSTEM_RETIRED] = [new([C, -C])];
        Assert.True(stage.Manager.PlayLivePacenote(Record(100)));

        // A delayed DR2 result and the loss of the race record can arrive in one poll.
        game.ChangeState(GameState.RaceEnd, result);
        game.ChangeState(GameState.Unknown);
        mixer.Expect(expected);
        mixer.Expect(0);
    }

    [Fact]
    public async Task CarResetDuringLiveDecodeDiscardsOnlyTheOldPosition()
    {
        using var stage = new TestStage(preload: false);
        var game = new VoiceOnlyGame();
        var mixer = stage.StartMixer(game, sequential: true);
        Assert.True(await stage.Session.PrepareAsync("stage", () => { }, () => { }));
        stage.BeforeDecode = path =>
        {
            if (path == "a-" + Modifier) game.ResetCar();
        };
        game.Publish(Record(100));
        await stage.DrainLiveCalls();
        Assert.Equal(1, stage.Reads["a-" + Modifier]);
        mixer.Expect(0);

        game.Publish(Record(200, false));
        await stage.DrainLiveCalls();
        mixer.Expect(A);
        mixer.Expect(0);
    }

    [Fact]
    public async Task LatestVoicePlaysWhileAnEarlierReplacementIsStillDecoding()
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("b", B);
        stage.InstallVoice("c", C);
        var mixer = stage.StartMixer(new VoiceOnlyGame(), sequential: true);
        Assert.True(stage.Manager.PlayLivePacenote(Record(100)));

        // Only the waiting call needs this modifier. The example uses the turn alone.
        var decoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        stage.BeforeDecode = path =>
        {
            if (path != "b-" + Modifier) return;
            decoding.TrySetResult();
            released.TrySetResult(release.Wait(Timeout));
        };
        try
        {
            Assert.True(stage.Controls.TrySelectCodriver("id:b"));
            await decoding.Task.WaitAsync(Timeout);
            mixer.Expect(0);
            Assert.True(stage.Controls.TrySelectCodriver("id:c"));
            await mixer.ExpectNextCall(C);
            mixer.Expect(C / 2);
        }
        finally { release.Set(); }
        Assert.True(await released.Task.WaitAsync(Timeout));
        mixer.Expect(0);
    }

    [Fact]
    public async Task ChangingVoiceDuringSlowPreviewPlaysNewCallsImmediatelyAndDiscardsOldPreview()
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("a", A);
        stage.InstallVoice("b", B);
        stage.InstallVoice("c", C);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.BeginRace();
        stage.Manager.AudioFiles = [Script(100, withModifier: false), Script(200, withModifier: false)];
        stage.Manager.PrepareScriptAudio();
        Assert.True(stage.Manager.Play());
        await stage.Output.Expect(A);

        Assert.True(stage.Controls.TrySelectCodriver("id:b"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(B);
        // Neither read-ahead nor selection warm-up touches this preview-only clip.
        Config.Instance.ExamplePacenoteString = Modifier;
        var decoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        stage.BeforeDecode = path =>
        {
            if (path != "b-" + Modifier) return;
            decoding.TrySetResult();
            release.Wait();
        };

        // Track the old preview task so its eventual completion is observable even when silent.
        var oldPreview = Task.Run(() => stage.Manager.PlayExample());
        var nextVoice = Task.CompletedTask;
        try
        {
            await decoding.Task.WaitAsync(Timeout);
            nextVoice = Task.Run(async () =>
            {
                Assert.True(stage.Controls.TrySelectCodriver("id:c"));
                Assert.True(stage.Controls.TryPlayExample());
                await stage.Output.Expect(C / 2);
                Assert.True(stage.Manager.Play());
                await stage.Output.Expect(C);
            });
            await nextVoice.WaitAsync(Timeout);
            Assert.False(oldPreview.IsCompleted);
        }
        finally
        {
            release.Set();
            await Task.WhenAll(oldPreview, nextVoice).WaitAsync(Timeout);
        }

        stage.Output.AssertEmpty();
        Assert.Equal(2, stage.Manager.CurrentPlayIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacingPackageAtSamePathRefreshesPreparedCallsAndExample(bool preload)
    {
        using var stage = new TestStage(preload);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
        stage.BeginRace();
        stage.Manager.AudioFiles = [Script(100), Script(200)];
        stage.Manager.PrepareScriptAudio();
        Assert.True(stage.Manager.Play());
        await stage.Output.Expect(A, A / 2);
        Assert.Equal(A, stage.Manager.CurrentAudioFile.Sound.AudioData[0]);

        // The refreshed package and clip names are identical. Only the samples changed.
        stage.InstallVoice("a", B);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        Assert.True(stage.Controls.TryPlayExample());
        await stage.Output.Expect(B);
        Assert.True(stage.Manager.Play());
        await stage.Output.Expect(B, B / 2);
        Assert.True(stage.Manager.PlayLivePacenote(Record(250)));
        await stage.Output.Expect(B, B / 2);
        if (!preload)
        {
            Assert.Equal(2, stage.Reads["a-" + Turn]);
            Assert.Equal(2, stage.Reads["a-" + Modifier]);
        }
    }

    [Fact]
    public async Task EditorPreviewAndMuteInvalidatePendingHomeExamples()
    {
        using var stage = new TestStage(preload: true);
        stage.InstallVoice("a", A);
        stage.InstallVoice("b", B);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        var pending = stage.Manager.BeginPreview();
        stage.PreviewFile("b-" + Turn);
        await stage.Output.Expect(B);
        stage.Manager.PlayExample(isCurrent: pending);
        stage.Output.AssertEmpty();

        pending = stage.Manager.BeginPreview();
        stage.Manager.CurrentPlaybackGainDb = PlaybackGain.MinimumDb;
        stage.Manager.CurrentPlaybackGainDb = 0;
        stage.Manager.PlayExample(isCurrent: pending);
        stage.Output.AssertEmpty();
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
    }

    [Fact]
    public async Task NextLiveStageRetriesUnavailableTakesAndKeepsSuccessfulDecodes()
    {
        using var stage = new TestStage(preload: false);
        var manager = stage.Manager;
        var game = new VoiceOnlyGame();
        stage.InstallVoice("a", A);
        manager.CurrentCoDriverSoundPackagePath = "a";
        manager.StartReplaying(game, "first");
        stage.BeforeDecode = path =>
        {
            if (path == "a-" + Modifier) throw new IOException("Temporarily unavailable");
        };
        Assert.True(manager.PlayLivePacenote(Record(1)));
        await stage.Output.Expect(A);
        stage.BeforeDecode = null;
        Assert.True(manager.PlayLivePacenote(Record(2)));
        await stage.Output.Expect(A);
        Assert.Equal(1, stage.Reads["a-" + Modifier]);

        manager.StartReplaying(game, "next");
        Assert.True(manager.PlayLivePacenote(Record(3)));
        await stage.Output.Expect(A, A / 2);
        Assert.Equal(1, stage.Reads["a-" + Turn]);
        Assert.Equal(2, stage.Reads["a-" + Modifier]);
    }

    [Fact]
    public async Task VoiceOnlyCallsPlayWithoutStartingAStageAndRespectSourceAvailability()
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
        var game = new VoiceOnlyGame();
        stage.Activate(game);
        Assert.False(GamePacenoteSourcePolicy.AllowsLivePlayback(game, GameState.Unknown));
        game.CanPlayWithoutTelemetry = true;
        Assert.False(GamePacenoteSourcePolicy.AllowsLivePlayback(game, GameState.Paused));
        Assert.False(GamePacenoteSourcePolicy.AllowsLivePlayback(game, GameState.RaceEnd));
        game.UseLivePacenotesOnly = false;
        Assert.False(GamePacenoteSourcePolicy.AllowsLivePlayback(game, GameState.Unknown));
        game.UseLivePacenotesOnly = true;

        game.Publish(Record(1, false));
        await stage.Output.Expect(A);
        Assert.Equal(GameState.Unknown, game.GameState);
        Assert.False(stage.Controls.GetSnapshot().IsStageActive);

        // Disconnect during a cold decode. The call must be discarded before enqueue.
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stage.BeforeDecode = path =>
        {
            if (path != "a-" + Modifier) return;
            game.CanPlayWithoutTelemetry = false;
            disconnected.SetResult();
        };
        game.Publish(Record(2));
        await disconnected.Task.WaitAsync(Timeout);
        await stage.DrainLiveCalls();
        stage.Output.AssertEmpty();

        game.CanPlayWithoutTelemetry = true;
        game.EnableExternalPacenotes = false;
        game.Publish(Record(3));
        await stage.DrainLiveCalls();
        stage.Output.AssertEmpty();
        game.EnableExternalPacenotes = true;
        stage.Manager.CurrentPlaybackGainDb = PlaybackGain.MinimumDb;
        game.Publish(Record(4));
        await stage.DrainLiveCalls();
        stage.Output.AssertEmpty();
        stage.Manager.CurrentPlaybackGainDb = 0;
        game.Publish(Record(5));
        await stage.Output.Expect(A, A / 2);
    }

    [Theory]
    [InlineData(GameState.Unknown, true)]
    [InlineData(GameState.CountingDown, false)]
    [InlineData(GameState.Racing, false)]
    [InlineData(GameState.Racing, true)]
    public async Task LiveCallsBelongToTheConnectionThatPublishedThem(GameState state, bool reconnect)
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
        var game = new VoiceOnlyGame { GameState = state, CanPlayWithoutTelemetry = state == GameState.Unknown };
        stage.Activate(game);
        if (state != GameState.Unknown)
            Assert.True(await stage.Session.PrepareAsync("stage", () => { }, () => { }));

        // Simulate a disconnect during a cold decode with no stage transition.
        var original = game.LivePacenoteSession;
        stage.BeforeDecode = path =>
        {
            if (path == "a-" + Modifier) game.LivePacenoteSession = reconnect ? new object() : null;
        };
        game.Publish(Record(1));
        await stage.DrainLiveCalls();
        Assert.NotSame(original, game.LivePacenoteSession);
        stage.Output.AssertEmpty();

        game.LivePacenoteSession = null;
        game.Publish(Record(2));
        await stage.DrainLiveCalls();
        stage.Output.AssertEmpty();

        stage.BeforeDecode = null;
        game.LivePacenoteSession = new object();
        game.Publish(Record(3));
        await stage.Output.Expect(A, A / 2);
    }

    [Fact]
    public async Task LiveCallIsDiscardedWhenStageEndsDuringDecode()
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
        var session = new ExternalPacenoteSession();
        var current = session.Ready;
        stage.BeforeDecode = path =>
        {
            if (path == "a-" + Modifier) session.Reset();
        };
        Assert.False(stage.Manager.PlayLivePacenote(Record(100), () => session.Ready == current));
        Assert.NotSame(current, session.Ready);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task LiveCallIsRecheckedBeforeEnqueueAndCanStillBeDisplayedWhenMuted()
    {
        using var stage = new TestStage(preload: true);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);

        // The stage is current after decoding but has ended by the time the output is available.
        var checks = 0;
        Assert.False(stage.Manager.PlayLivePacenote(Record(100), () => ++checks == 1));
        stage.Output.AssertEmpty();

        stage.Manager.CurrentPlaybackGainDb = PlaybackGain.MinimumDb;
        Assert.True(stage.Manager.PlayLivePacenote(Record(200), () => true));
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task ReselectingCurrentVoiceKeepsThePreviewAndDoesNotRewriteSettings()
    {
        using var stage = new TestStage(preload: true);
        stage.InstallVoice("a", A);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.Manager.PlayExample();
        await stage.Output.Expect(A);
        var changes = 0;
        stage.Controls.StateChanged += (_, _) => changes++;
        // Deliberately point at a directory. A redundant save would fail.
        Config.USER_CONFIG_FILE = stage.GetConfiguredDataRoot();
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        Assert.Equal(1, changes);
        Assert.Equal("a", stage.Controls.GetSnapshot().SelectedCodriver?.id);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public void RemovedVoiceCannotBeSelectedThroughAStaleList()
    {
        using var stage = new TestStage(preload: true);
        stage.InstallVoice("a", A);
        stage.InstallVoice("b", B);
        Assert.True(stage.Manager.CoDriverPackages.TryRemove("b", out _));
        Assert.False(stage.Controls.TrySelectCodriver("id:b"));
        Assert.NotEqual("b", stage.Manager.CurrentCoDriverSoundPackagePath);
    }

    [Fact]
    public async Task VoiceSwitchWarmsOnlyRemainingScriptBeforeDrivingResumes()
    {
        using var stage = new TestStage(preload: false);
        stage.InstallVoice("a", A);
        stage.InstallVoice("b", B);
        Assert.True(stage.Controls.TrySelectCodriver("id:a"));
        stage.BeginRace();
        var manager = stage.Manager;
        var past = Script(0, false);
        past.PacenoteRecord.Pacenotes[0].Note = "past";
        manager.AudioFiles = [past, .. Enumerable.Range(1, 1000).Select(i => Script(i, i == 1000))];
        manager.PrepareScriptAudio();
        manager.ReIndex(1);

        // Only the last call uses this modifier. The preview contains the turn alone.
        var lastClip = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stage.BeforeDecode = path =>
        {
            if (path == "b-" + Modifier) lastClip.TrySetResult();
        };
        Assert.True(stage.Controls.TrySelectCodriver("id:b"));
        await lastClip.Task.WaitAsync(Timeout);
        Assert.Equal(1, manager.CurrentPlayIndex);
        Assert.DoesNotContain("b-past", stage.Reads.Keys);
        Assert.Equal(1, stage.Reads["b-" + Turn]);
        Assert.Equal(1, stage.Reads["b-" + Modifier]);
        var readsBeforePlayback = stage.Reads.Values.Sum();
        for (int i = 1; i <= 1000; i++)
        {
            var upcoming = manager.CurrentAudioFile;
            Assert.Same(upcoming, manager.CurrentAudioFile);
            Assert.True(manager.Play());
            if (i == 1000) await stage.Output.Expect(B, B / 2);
            else await stage.Output.Expect(B);
        }
        Assert.Equal(readsBeforePlayback, stage.Reads.Values.Sum());

        var rewound = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stage.BeforeDecode = path =>
        {
            if (path == "b-past") rewound.TrySetResult();
        };
        manager.ReIndex(0);
        await rewound.Task.WaitAsync(Timeout);
        Assert.True(manager.Play());
        await stage.Output.Expect(B);
        Assert.Equal(readsBeforePlayback + 1, stage.Reads.Values.Sum());
    }

    [Fact]
    public async Task NextGridDoesNotCompareAgainstThePreviousStageEvenAfterDashboardReload()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid();
        stage.Tool.BestLocalReplay = new() { track = "Previous stage", finish_time = 60, track_length = 1000 };
        stage.Tool.BestLocalReplayDetailsPerTimes = [new() { time = 1, distance = 5 }];
        stage.Tool.BestLocalReplayDetailsPerCheckpoints = [new()];
        using var dashboard = new ZTMZ.PacenoteTool.WebDashboard.DashboardGameSessionContext(
            stage.Tool, new(), (_, _) => { });
        Assert.True(dashboard.Context.LocalReplayValid);
        grid.Poll(0, -20);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        Assert.False(dashboard.Context.LocalReplayValid);
        Assert.False(dashboard.Context.LocalReplayComparison.Valid);
        Assert.Null(stage.Tool.BestLocalReplay);
        Assert.Empty(stage.Tool.BestLocalReplayDetailsPerTimes);
        dashboard.SynchronizeSession(stage.Tool.CurrentGame);
        Assert.False(dashboard.Context.LocalReplayValid);
    }

    [Fact]
    public async Task SourceWarningBelongsOnlyToThePreparedStageBeforeGo()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid();
        grid.Poll(0, -20);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        stage.Manager.CurrentScriptReader.PacenoteSourceWarning = "Default stage notes";
        using var dashboard = new ZTMZ.PacenoteTool.WebDashboard.DashboardGameSessionContext(
            stage.Tool, new(), (_, _) => { });
        Assert.Equal("Default stage notes", dashboard.Context.PacenoteSourceWarning);
        grid.Poll(1, -2);
        Assert.Equal("Default stage notes", stage.Tool.PreStartPacenoteWarning);
        grid.Poll(6, 0);
        Assert.Empty(stage.Tool.PreStartPacenoteWarning);
        Assert.Empty(dashboard.Context.PacenoteSourceWarning);
        grid.Poll(0, -2);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        Assert.Empty(stage.Tool.PreStartPacenoteWarning);
    }

    [Fact]
    public async Task Dr2PreloadsSilentlyAndSpeaksOnceAtTheLineOnEachAttempt()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid();
        grid.Poll(0, -20.2f);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        Assert.Equal(3, stage.Manager.ScriptPacenoteCount);
        Assert.Equal(0, stage.Manager.CurrentPlayIndex);
        stage.Output.AssertEmpty();

        grid.Poll(0, -2, paused: true);
        stage.Output.AssertEmpty();
        grid.Poll(0, -2); // Resume without a numbered light.
        await stage.Output.Expect(C); // Welcome
        await stage.Output.Expect(A);
        await stage.Output.Expect(A, A / 2);
        grid.Poll(0, -2);
        grid.Poll(1, -2);
        Assert.Equal(1, stage.Output.SystemStops);
        await stage.Output.Expect(B); // Five
        grid.Poll(null, -2);
        grid.Poll(6, -2);
        grid.Poll(6, 0);
        await stage.Output.Expect(A); // Zero-distance call
        Assert.Equal(3, stage.Manager.CurrentPlayIndex);

        grid.Poll(0, -2);
        await stage.Output.Expect(A); // Retry repeats the notes without a second welcome.
        await stage.Output.Expect(A, A / 2);
        grid.Poll(6, -2); // No intermediate lights observed.
        Assert.Equal(2, stage.Output.SystemStops);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task Dr2CountdownCancelsAnIntroEvenDuringVoiceDecoding()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid();
        var decoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        stage.BeforeDecode = path =>
        {
            if (path != "a-welcome") return;
            decoding.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
        };
        grid.Poll(0, -2);
        try
        {
            await decoding.Task.WaitAsync(Timeout);
            grid.Poll(1, -2);
            await stage.Output.Expect(B);
        }
        finally { release.Set(); }
        grid.Poll(6, 0);
        await stage.Output.Expect(A);
        Assert.Equal(3, stage.Manager.CurrentPlayIndex);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task Dr2LateRouteDuringCountdownDoesNotSeekToTheEndOfAWrappedGrid()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid();
        grid.HasRoute = false;
        grid.Poll(0, 6679);
        grid.Poll(1, 6679);
        await stage.Output.Expect(B);
        grid.HasRoute = true;
        grid.Poll(1, 6679, paused: true);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        grid.Poll(6, 0);
        await stage.Output.Expect(A);
        Assert.Equal(3, stage.Manager.CurrentPlayIndex);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task Dr2CountdownBeatsAnUnfinishedLoadAndNegativeSeekCannotReviveTheIntro()
    {
        using var stage = new TestStage(preload: true);
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var grid = stage.ActivateGrid(() =>
        {
            loading.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
        });
        grid.Poll(0, -2);
        try
        {
            await loading.Task.WaitAsync(Timeout);
            grid.Poll(1, -2);
            await stage.Output.Expect(B);
        }
        finally { release.Set(); }
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        grid.Poll(null, -2);
        grid.Poll(6, -2);
        grid.Poll(6, -2, paused: true);
        grid.Poll(6, -2); // A resume here normally seeks back to the -1 m note.
        grid.Poll(6, 0);
        await stage.Output.Expect(A);
        Assert.Equal(3, stage.Manager.CurrentPlayIndex);
        stage.Output.AssertEmpty();
    }

    [Fact]
    public async Task DirtReplayDoesNotQueueSkippedCallsOrRepeatCallsAfterPause()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid(distances: [0, 30, 60, 90, 120, 150, 180, 1000, 1000, 1001, 1010]);
        var heard = new List<float?>();
        stage.Tool.onPacenoteDispatched += call => heard.Add(call.Distance);
        grid.Poll(1, -2);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        await stage.Output.Expect(B);

        async Task Frame(float distance, float seconds, bool paused = false)
        {
            grid.Poll(6, distance, paused, seconds);
            await stage.DrainDistanceCalls();
        }

        await Frame(0, 0.1f);
        var stops = stage.Output.StageStops;
        await Frame(999, 40);
        await Frame(999, 40);
        Assert.Equal(new float?[] { 0 }, heard);
        Assert.Equal(stops + 1, stage.Output.StageStops);

        await Frame(1000, 40.05f);
        await Frame(1001, 40.10f);
        await Frame(1001, 40.15f);
        await Frame(1001, 40.15f, paused: true);
        await Frame(1001, 40.15f);
        Assert.Equal(new float?[] { 0, 1000, 1000, 1001 }, heard);

        await Frame(600, 25);
        await Frame(150, 6);
        await Frame(119, 5);
        await Frame(120, 5.05f);
        Assert.Equal(new float?[] { 0, 1000, 1000, 1001, 120 }, heard);
        Assert.Equal(stops + 2, stage.Output.StageStops);
    }

    [Fact]
    public async Task DirtPauseKeepsReadAheadAndSeekingWhilePausedUsesTheNewTriggerPosition()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid(distances: [10, 20, 40, 100, 1010, 1020, 1040, 1041]);
        stage.Tool.SetPlaybackAdjustSeconds(-2);
        var heard = new List<float?>();
        stage.Tool.onPacenoteDispatched += call => heard.Add(call.Distance);
        grid.Poll(1, -2);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        async Task Frame(float distance, float seconds, bool paused = false)
        {
            grid.Poll(6, distance, paused, seconds, speed: 72);
            await stage.DrainDistanceCalls();
        }

        await Frame(0, .1f);
        await Frame(1, .15f);
        await Frame(2, .2f);
        await Frame(2, .2f, true);
        await Frame(2, .2f);
        await Frame(3, .25f);
        Assert.Equal(new float?[] { 10, 20, 40 }, heard);
        await Frame(3, .25f, true);
        grid.Poll(6, 1000, paused: true, seconds: 50, speed: 0);
        await Frame(1000, 50);
        await Frame(1001, 50.05f);
        Assert.Equal(new float?[] { 10, 20, 40, 1040, 1041 }, heard);
    }

    [Fact]
    public async Task DirtWrappedStartDoesNotPlayTheWholeScriptBeforeCrossingTheLine()
    {
        using var stage = new TestStage(preload: true);
        var grid = stage.ActivateGrid(distances: [0, 30, 60, 90, 120, 150]);
        var heard = new List<float?>();
        stage.Tool.onPacenoteDispatched += call => heard.Add(call.Distance);
        grid.Poll(1, 6679);
        Assert.True(await stage.Session.Ready.WaitAsync(Timeout));
        foreach (var distance in new[] { 6679, 6680, 6680, 0, 1 })
        {
            grid.Poll(6, distance);
            await stage.DrainDistanceCalls();
            if (distance >= 6679) Assert.Empty(heard);
        }
        Assert.Equal(new float?[] { 0 }, heard);
    }

    private sealed class GridReader : Dr2GameDataReader, IGameDataReader
    {
        bool IGameDataReader.Initialize(IGame game) => true; // Manual memory frames, no process or timer.
        private Dr2RaceStateSnapshot race;
        private Dr2StartLightsSnapshot? lights;
        private long tick;
        protected override Dr2RaceStateSnapshot? ReadRaceState() => race;
        protected override Dr2StartLightsSnapshot? ReadStartLights() => lights;
        public bool HasRoute { get; set; } = true;
        protected override Dr2StageIdentity? ReadStageIdentity(ulong record) =>
            HasRoute ? new(6681, "usa_rally_01_route_5", "fr5") : null;
        public void Poll(int? phase, float distance, bool paused = false, float seconds = .1f, float speed = 0)
        {
            lights = phase.HasValue ? new(0x10000, phase.Value) : null;
            race = new(0x20000, Dr2RaceState.Racing)
            {
                StageSeconds = phase == 6 ? seconds : 0, Paused = paused, Progress = new(distance, speed, 0, 0, 0)
            };
            PollSession(tick += 50);
        }
    }

    private sealed class GridScript(Action? beforeLoad, int[]? distances) : BasePacenoteReader
    {
        public override ScriptReader ReadPacenoteRecord(string profile, IGame game, string track)
        {
            beforeLoad?.Invoke();
            if (distances != null)
                return new() { PacenoteRecords = distances.Select(d => Record(d, false)).ToList() };
            return new() { PacenoteRecords = [Record(-5, false), Record(-1), Record(0, false)] };
        }
    }

    private static PacenoteRecord Record(int distance, bool withModifier = true) => new()
    {
        Distance = distance,
        Pacenotes = [new Pacenote { Note = Turn, Modifiers = withModifier ? [Modifier] : [] }]
    };

    private static AudioFile Script(int distance, bool withModifier = true) => new()
    {
        Distance = distance, PacenoteRecord = Record(distance, withModifier)
    };

    // Pull one stereo frame at a time so the test controls exactly which calls have started.
    private sealed class MixerOutput : IAudioOutputBackend
    {
        private ISampleProvider source = null!;
        public string DeviceId => "test";
        public string DeviceName => "In-memory mixer";
        public int LatencyMilliseconds => 0;
        public DateTimeOffset? LastErrorUtc => null;
        public string LastError => string.Empty;
        public void Start(ISampleProvider source) => this.source = source;
        public void Dispose() { }

        private float Read()
        {
            Span<float> frame = stackalloc float[2];
            Assert.Equal(2, source.Read(frame));
            // Test clips have opposite channels. Subtraction cancels the mono keep-alive tone.
            return (frame[0] - frame[1]) / 2;
        }

        public void Expect(float expected) => Assert.Equal(expected, Read(), 5);

        public async Task ExpectNextCall(float expected)
        {
            // A voice change can require a background decode. Only silence may precede the call.
            using var timeout = new CancellationTokenSource(Timeout);
            var sample = Read();
            while (sample == 0)
            {
                await Task.Delay(1, timeout.Token);
                sample = Read();
            }
            Assert.Equal(expected, sample, 5);
        }
    }

    private sealed class CapturingEngine : IAudioPlaybackEngine
    {
        private readonly Channel<float[]> calls = Channel.CreateUnbounded<float[]>();
        public AudioPlaybackStatus Status => AudioPlaybackStatus.NotAvailable with { IsActive = true };
        public bool IsMuted { get; private set; }
        public float PlaybackRate { get; set; } = 1;
        public void SetMuted(bool muted) => IsMuted = muted;
        public void SetPlaybackGainDb(double decibels) => SetMuted(PlaybackGain.IsMuted(decibels));
        public void PlayPreview(AutoResampledCachedSound sound) => PlaySound(sound, false);
        public void StopPreview() { }
        public int SystemStops { get; private set; }
        public int StageStops { get; private set; }
        public void StopStageSounds() => StageStops++;
        public void StopSystemSounds() => SystemStops++;
        public void PlaySound(AutoResampledCachedSound sound, bool isSequential = true, bool isSystem = false)
            => calls.Writer.TryWrite(sound.AudioData.ToArray());
        public async Task Expect(params float[] expected)
        {
            var samples = await calls.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
            Assert.Equal(expected.SelectMany(value => new[] { value, -value }).ToArray(), samples);
        }
        public void AssertEmpty() => Assert.False(calls.Reader.TryRead(out _));
        public void Dispose() => calls.Writer.TryComplete();
    }

    private sealed class VoiceOnlyGame : IGame, IGameDataReader, IGamePrerequisiteChecker,
        IGamePacenoteSourcePolicy, IGamePacenotePlaybackControl, ILivePacenoteAvailability
    {
        public object? LivePacenoteSession { get; set; } = new object();
        public bool CanPlayWithoutTelemetry { get; set; }
        public bool UseLivePacenotesOnly { get; set; } = true;
        public bool AllowLivePacenotesBeforeGo => true;
        public bool EnableExternalPacenotes { get; set; } = true;
        public void Publish(PacenoteRecord record) => onLivePacenote?.Invoke(new() { Record = record });
        public event Action<LivePacenoteEvent>? onLivePacenote;
        public GameState GameState { get; set; }
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }
        public IGameDataReader? Reader { get; init; }
        public IGameDataReader GameDataReader => Reader ?? this;
        public bool UseImmediateRaceCues => Reader is GridReader;
        public IGamePrerequisiteChecker GamePrerequisiteChecker => this;
        public IGamePacenoteReader GamePacenoteReader { get; init; } = new BasePacenoteReader();
        public PrerequisitesCheckResult CheckPrerequisites(IGame game) => new() { Code = PrerequisitesCheckResultCode.OK };
        public void ForceFix(IGame game) => throw new NotSupportedException();
        public bool Initialize(IGame game) => true;
        public void Uninitialize(IGame game) { }
        public Dictionary<string, IGameConfig> GameConfigurations { get; set; } = [];
        public Dictionary<string, IGameConfig> DefaultGameConfigurations => [];
        public string Name => "Voice only";
        public string Executable => Name;
        public string WindowTitle => Name;
        public string Description => Name;
        public string ImageUri => string.Empty;
        public string TrackName => string.Empty;
        public string CarName => string.Empty;
        public string CarClass => string.Empty;
        public int Order => 0;
        public GameData CurrentGameData { get; set; }
        public GameData LastGameData { get; set; }
        public event Action<GameData, GameData>? onNewGameData { add { } remove { } }
        public event Action<GameStateChangeEvent>? onGameStateChanged;
        public void ChangeState(GameState state, GameStateRaceEnd? finish = null)
        {
            var change = new GameStateChangeEvent { LastGameState = GameState, NewGameState = state };
            if (finish.HasValue) change.Parameters[GameStateRaceEndProperty.FINISH_STATE] = finish.Value;
            GameState = state;
            onGameStateChanged?.Invoke(change);
        }
        public event Action<CarDamageEvent>? onCarDamaged { add { } remove { } }
        public event Action<bool>? onGameDataAvailabilityChanged { add { } remove { } }
        public event Action? onCarReset;
        public void ResetCar() => onCarReset?.Invoke();
        public event Action<int, string>? onCustomMessage { add { } remove { } }
        public void OnCustomMessage(int level, string message) { }
    }

    private sealed class TestStage : IDisposable, IConfigurationLocation, IAudioFileDecoder
    {
        private static FieldInfo InstanceOf(Type type) => type.GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object? config = InstanceOf(typeof(Config)).GetValue(null);
        private readonly object? paths = InstanceOf(typeof(AppLevelVariables)).GetValue(null);
        private readonly object? resource = InstanceOf(typeof(ScriptResource)).GetValue(null);
        private readonly string userConfig = Config.USER_CONFIG_FILE;
        private readonly IAudioFileDecoder decoder = AudioDecodingServices.Decoder;
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("ztmz-stage-voice-");
        private readonly ConcurrentDictionary<string, float> samples = new();
        private readonly ZTMZPacenoteTool tool;
        public ZTMZPacenoteTool Tool => tool;
        public ProfileManager Manager { get; }
        public SharedRuntimeControlsService Controls { get; }
        public CapturingEngine Output { get; } = new();
        public ConcurrentDictionary<string, int> Reads { get; } = new();
        public Action<string>? BeforeDecode { get; set; }

        public TestStage(bool preload)
        {
            try
            {
                InstallTestSettings(preload);
                var audio = UnavailableAudioPlaybackEngineFactory.Instance;
                Manager = new ProfileManager(audio) { Player = Output };
                tool = new ZTMZPacenoteTool(EmptyAudioOutputDeviceEnumerator.Instance, audio);
                tool.InitializeAudioDevices(Manager, []);
                Controls = new SharedRuntimeControlsService(tool, new Dashboard());
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void InstallTestSettings(bool preload)
        {
            InstanceOf(typeof(AppLevelVariables)).SetValue(null, new AppLevelVariables(this));
            InstanceOf(typeof(Config)).SetValue(null, new Config
            {
                PreloadSounds = preload,
                ExamplePacenoteString = Turn,
                AudioProcessType = (int)AudioProcessType.None
            });
            Config.USER_CONFIG_FILE = Path.Combine(root.FullName, "userconfig.json");
            // Resolve the turn by ID and the custom modifier by filename without opening a user database.
            var tokens = RuntimeHelpers.GetUninitializedObject(typeof(ScriptResource));
            typeof(ScriptResource).GetProperty(nameof(ScriptResource.FilenameToIdDict))!
                .SetValue(tokens, new Dictionary<string, int> { [Turn] = TurnId });
            InstanceOf(typeof(ScriptResource)).SetValue(null, tokens);
            AudioDecodingServices.Decoder = this;
        }

        public void PreviewFile(string path) => tool.PlaySound(path);

        public void Activate(IGame game)
        {
            foreach (var field in new[] { "_enableReplayIntegration", "_enableObsIntegration" })
                typeof(ZTMZPacenoteTool).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(tool, false);
            Assert.True(tool.ActivateGame(game));
        }

        public MixerOutput StartMixer(VoiceOnlyGame game, bool sequential)
        {
            Config.Instance.UseSequentialMixerToHandleAudioConflict = sequential;
            Config.Instance.IntercomEffect = 0;
            Config.Instance.UseDynamicVolume = false;
            Config.Instance.PlayStartAndEndSound = false;
            game.GameState = GameState.Racing;
            Activate(game);
            InstallVoice("a", A);
            Assert.True(Controls.TrySelectCodriver("id:a"));
            BeginRace();
            var output = new MixerOutput();
            Manager.Player = new ZTMZAudioPlaybackEngine(output);
            Manager.CurrentPlaybackGainDb = 0;
            Manager.CurrentPlaySpeed = 1f;
            return output;
        }

        public GridReader ActivateGrid(Action? beforeLoad = null, int[]? distances = null)
        {
            Manager.CurrentProfile = Constants.DEFAULT_PROFILE;
            InstallVoice("a", A);
            Manager.CurrentCoDriverSoundPackagePath = "a";
            Config.Instance.PlayStartAndEndSound = true;
            Config.Instance.PlayGoSound = false;
            var voice = Manager.CoDriverPackages["a"];
            voice.tokensPath[Constants.SYSTEM_START_STAGE] = ["a-welcome"];
            samples["a-welcome"] = C;
            voice.tokens[Constants.SYSTEM_COUNTDOWN_5] = [new([B, -B])];
            var grid = new GridReader();
            Activate(new VoiceOnlyGame { Reader = grid, GamePacenoteReader = new GridScript(beforeLoad, distances), UseLivePacenotesOnly = false });
            return grid;
        }

        public ExternalPacenoteSession Session => (ExternalPacenoteSession)typeof(ZTMZPacenoteTool)
            .GetField("_externalPacenotes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tool)!;

        public Task DrainLiveCalls() =>
            Session.DispatchLiveAsync(Session.Ready, () => Task.CompletedTask).WaitAsync(Timeout);

        public Task DrainDistanceCalls() =>
            ((Task)typeof(ExternalPacenoteSession).GetField("_worker", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(Session)!).WaitAsync(Timeout);

        public void BeginRace()
        {
            var raceBegin = typeof(ZTMZPacenoteTool).GetField(nameof(ZTMZPacenoteTool.onRaceBegin),
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Action<IGame>)raceBegin.GetValue(tool)!)(new DirtRally2());
            Assert.True(Controls.GetSnapshot().IsStageActive);
        }

        public void InstallVoice(string id, float sample)
        {
            var package = new CoDriverPackage { Info = new() { id = id, name = id, Path = id } };
            package.id2tokensPath[TurnId] = [id + "-" + Turn];
            package.tokensPath[Modifier] = [id + "-" + Modifier];
            package.tokensPath["past"] = [id + "-past"];
            samples[id + "-past"] = sample;
            samples[id + "-" + Turn] = sample;
            samples[id + "-" + Modifier] = sample / 2;
            if (Config.Instance.PreloadSounds)
            {
                package.id2tokens[TurnId] = [new AutoResampledCachedSound([sample, -sample])];
                package.tokens[Modifier] = [new AutoResampledCachedSound([sample / 2, -sample / 2])];
            }
            var index = tool.CoDriverPackages.FindIndex(existing => existing.Info.Path == id);
            if (index < 0) tool.CoDriverPackages.Add(package);
            else tool.CoDriverPackages[index] = package;
            Manager.CoDriverPackages[id] = package;
        }

        public DecodedAudio Decode(string fileName, int targetSampleRate, int targetChannelCount)
        {
            Reads.AddOrUpdate(fileName, 1, static (_, count) => count + 1);
            BeforeDecode?.Invoke(fileName);
            var sample = samples[fileName];
            return new([sample, -sample], WaveFormat.CreateIeeeFloatWaveFormat(targetSampleRate, targetChannelCount));
        }

        public string GetConfiguredDataRoot() => root.FullName;
        public void SetConfiguredDataRoot(string path) => throw new NotSupportedException();
        public void Dispose()
        {
            try
            {
                Manager?.EndScriptAudio();
                tool?.Dispose();
            }
            finally
            {
                AudioDecodingServices.Decoder = decoder;
                InstanceOf(typeof(ScriptResource)).SetValue(null, resource);
                InstanceOf(typeof(Config)).SetValue(null, config);
                InstanceOf(typeof(AppLevelVariables)).SetValue(null, paths);
                Config.USER_CONFIG_FILE = userConfig;
                root.Delete(true);
            }
        }
    }

    private sealed class Dashboard : IRuntimeDashboardController
    {
        public event EventHandler? StatusChanged { add { } remove { } }
        public RuntimeDashboardStatus Status { get; } = new("Stopped", 0, "", "", false);
        public RuntimeDashboardDiagnostics Diagnostics => new(Status, 0, 0, 0, null);
        public void Configure(bool enabled, int port, int targetFrameRate) { }
    }
}
