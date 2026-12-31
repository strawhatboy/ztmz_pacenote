using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class Dr2ReaderStateTest
{
    private sealed class Reader : Dr2GameDataReader
    {
        public Dr2StartLightsSnapshot? Lights;
        public Dr2StageIdentity? Identity;
        public int IdentityReads;
        protected override Dr2StageIdentity? ReadStageIdentity(ulong record)
        {
            IdentityReads++;
            return Identity;
        }
        public Dr2RaceStateSnapshot? Race = new(0x20000, Dr2RaceState.Racing) { Paused = false };
        protected override Dr2RaceStateSnapshot? ReadRaceState() => Race;
        public readonly List<GameStateChangeEvent> Changes = [];
        public Reader()
        {
            onGameStateChanged += Changes.Add;
        }
        protected override Dr2StartLightsSnapshot? ReadStartLights() => Lights;
        public void Poll(int? phase)
        {
            Lights = phase.HasValue ? new(0x10000, phase.Value) : null;
            PollSession();
        }
        public int[] Numbers => Changes.Where(e => e.Parameters?.ContainsKey("number") == true)
            .Select(e => (int)e.Parameters["number"]).ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConsecutiveCareerStagesResetDistanceAndIdentifyEachRouteForPlayback(bool reuseRecord)
    {
        var reader = new Reader();
        var stages = new[]
        {
            ("spain_rally_01_route_2", "ES_ Ribadelles_ Ascenso por valle el Gualet"),
            ("spain_rally_01_route_3", "ES_ Ribadelles_ Vinedos dentro del valle Parra"),
            ("spain_rally_01_route_4", "ES_ Ribadelles_ Ascenso bosque Montverd")
        };
        var ready = new List<string>();
        reader.onGameStateChanged += e =>
        {
            if (e.NewGameState == GameState.RaceBegin && !reader.IsPlaybackPending)
                ready.Add(reader.TrackName);
        };
        reader.StageMetadataChanged += () =>
        {
            if (!reader.IsPlaybackPending) ready.Add(reader.TrackName);
        };
        for (int i = 0; i < stages.Length; i++)
        {
            ulong record = reuseRecord ? 0x20000UL : 0x20000UL + (ulong)i * 0x1000;
            var identity = new Dr2StageIdentity(5000, stages[i].Item1, "fr5");
            // Direct transition to the second grid, then a service break before the third.
            if (i == 2)
            {
                reader.Race = new(reader.Race!.Value.RecordAddress, Dr2RaceState.None);
                reader.Poll(null);
            }
            reader.Identity = i == 1 ? null : identity;
            reader.Race = new(record, Dr2RaceState.Racing) { StageSeconds = 0, Progress = new(0, 0, 0, 0, 0) };
            reader.Poll(0);
            Assert.Equal(0, reader.CurrentGameData.LapDistance);
            Assert.Equal(i == 1, reader.IsPlaybackPending);
            for (int phase = 1; phase <= 6; phase++) reader.Poll(phase);
            reader.Identity = identity;
            reader.Race = reader.Race.Value with { StageSeconds = 12, Progress = new(250, 80, 0, 0, 0) };
            reader.Poll(6);
            Assert.Equal(GameState.Racing, reader.GameState);
            Assert.False(reader.IsStageRestart);
            Assert.False(reader.IsPlaybackPending);
            Assert.Equal(stages[i].Item2, reader.TrackName);
            Assert.Equal(250, reader.CurrentGameData.LapDistance);
            reader.Race = new(record, Dr2RaceState.Finished) { FinishSeconds = 220 + i };
            reader.Poll(null);
            Assert.Equal(GameState.RaceEnd, reader.GameState);
        }
        Assert.Equal(stages.Select(s => s.Item2), ready);
        Assert.Equal(3, reader.Changes.Count(e => e.NewGameState == GameState.RaceBegin));
        Assert.Equal(3, reader.Changes.Count(e => e.NewGameState == GameState.RaceEnd));
        Assert.Equal(Enumerable.Repeat(new[] { 5, 4, 3, 2, 1 }, 3).SelectMany(n => n), reader.Numbers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MidStageJoinWaitsForNativeDistanceBeforeSeeking(bool paused)
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", "fr5") };
        var race = new Dr2RaceStateSnapshot(0x20000, Dr2RaceState.Racing) { StageSeconds = 52, Paused = paused };
        var positions = new List<float>();
        reader.StageMetadataChanged += () =>
        {
            if (!reader.IsPlaybackPending) positions.Add(reader.CurrentGameData.LapDistance);
        };
        reader.Race = race;
        reader.Poll(null);
        Assert.True(reader.IsPlaybackPending);
        Assert.False(reader.IsTrackPending);
        Assert.Equal(paused ? GameState.Paused : GameState.Racing, reader.GameState);
        reader.Race = race with { Progress = new(1146.8f, 40, 0, 0, 0) };
        reader.Poll(null);
        reader.Race = reader.Race.Value with { Paused = false };
        reader.Poll(null);
        Assert.Equal(new[] { 1146.8f }, positions);
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Single(reader.Changes, e => e.NewGameState == GameState.AdHocRaceBegin);
        Assert.DoesNotContain(reader.Changes, e => e.NewGameState is GameState.RaceBegin or GameState.CountingDown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WaitingOnGridDoesNotAnnounceNumbers(bool memoryAvailable)
    {
        var reader = new Reader();
        for (var i = 0; i < 900; i++)
        {
            reader.Poll(memoryAvailable ? 0 : null);
        }
        Assert.Empty(reader.Numbers);
        Assert.Equal(memoryAvailable ? GameState.RaceBegin : GameState.Unknown, reader.GameState);
    }

    [Fact]
    public void PreStartAudioWaitsForTheCarToSettleAtTheLineOnEachAttempt()
    {
        var reader = new Reader { Identity = new(6468.3f, "usa_rally_01_route_5", "fr5") };
        var waiting = reader.Race!.Value with { StageSeconds = 0 };
        reader.Race = waiting with { Progress = new(-20.215f, .019f, 0, 0, 0) };
        reader.Poll(0);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        Assert.False(reader.IsPlaybackPending);
        Assert.False(reader.IsPreStartAudioReady);

        reader.Race = waiting with { Progress = new(-3.659f, 8.06f, 0, 0, 0) };
        reader.Poll(0);
        Assert.False(reader.IsPreStartAudioReady);
        reader.Race = waiting with { Progress = new(-2.25f, .015f, 0, 0, 0) };
        reader.Poll(0);
        Assert.True(reader.IsPreStartAudioReady);
        reader.Poll(1);
        Assert.False(reader.IsPreStartAudioReady);
        reader.Poll(6);
        Assert.False(reader.IsPreStartAudioReady);
        reader.Poll(0);
        Assert.True(reader.IsPreStartAudioReady);
    }

    [Fact]
    public void PreStartAudioRequiresFreshUnpausedTelemetryEvenWhenResumingOnTheGrid()
    {
        var reader = new Reader();
        var grid = reader.Race!.Value with { StageSeconds = 0, Progress = new(-2.389f, 0, 0, 0, 0) };
        bool ReadyAfter(Dr2RaceStateSnapshot? snapshot)
        {
            reader.Race = snapshot;
            reader.Poll(0);
            return reader.IsPreStartAudioReady;
        }

        Assert.True(ReadyAfter(grid));
        Assert.False(ReadyAfter(null));
        Assert.False(ReadyAfter(grid with { Progress = null }));
        Assert.False(ReadyAfter(grid with { StageSeconds = null }));
        Assert.False(ReadyAfter(grid with { Paused = null }));
        Assert.False(ReadyAfter(grid with { Paused = true }));
        Assert.True(ReadyAfter(grid));
        Assert.Equal(GameState.CountingDown, reader.GameState);
        Assert.Empty(reader.Numbers);
    }

    [Fact]
    public void WrappedGridWithoutLightsBecomesReadyWhenTrackLengthArrives()
    {
        var reader = new Reader();
        reader.Race = reader.Race!.Value with { StageSeconds = 0, Progress = new(4998, 0, 0, 0, 0) };
        reader.Poll(null);
        Assert.False(reader.IsPreStartAudioReady);
        var readyAtMetadataChange = false;
        reader.StageMetadataChanged += () => readyAtMetadataChange = reader.IsPreStartAudioReady;
        reader.Identity = new(5000, "usa_rally_01_route_5", "fr5");
        reader.Poll(null);
        Assert.True(readyAtMetadataChange);
    }

    [Theory]
    [InlineData(-2f)]
    [InlineData(4998f)]
    public void GridWithoutNumberedLightsPreparesStageOnce(float distance)
    {
        var reader = new Reader();
        var grid = new Dr2RaceStateSnapshot(0x20000, Dr2RaceState.Racing)
        {
            StageSeconds = 0, Progress = new(distance, 0, 0, 0, 0), Paused = false
        };
        reader.Race = grid with { StageSeconds = null };
        reader.Poll(null);
        Assert.Equal(GameState.Unknown, reader.GameState);
        reader.Race = grid;
        reader.Poll(null); reader.Poll(null);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        reader.Race = grid with { StageSeconds = .1f };
        reader.Poll(null);
        Assert.Equal(new[] { GameState.RaceBegin, GameState.Racing }, reader.Changes.Select(e => e.NewGameState));
        Assert.Empty(reader.Numbers);
        // A completed lap's clock may also reset on a circuit.
        reader.Race = grid with { FinishSeconds = 60 };
        reader.Poll(null);
        Assert.Equal(GameState.Racing, reader.GameState);
        reader.Race = grid with { StageSeconds = 2 };
        reader.Poll(null);
        reader.Race = grid;
        reader.Poll(null);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
    }

    [Fact]
    public void WelcomeFollowsStageVisitAcrossRetriesAndMenuReentry()
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", "fr5") { StageAddress = 300 } };
        var game = new DirtRally2();
        var welcomes = new List<bool>();
        reader.onGameStateChanged += change =>
        {
            if (change.NewGameState == GameState.RaceBegin)
                welcomes.Add(ZTMZ.PacenoteTool.Core.RaceStartPlaybackPolicy.ShouldPlay(game, change, true));
        };
        reader.Poll(0); reader.Poll(1); reader.Poll(6);
        reader.Poll(0); reader.Poll(1); reader.Poll(6);
        reader.Race = new(0x21000, Dr2RaceState.Racing); // New player record in the loaded scene.
        reader.Poll(0); reader.Poll(6);
        reader.Race = new(0x21000, Dr2RaceState.None);
        reader.Poll(null);
        reader.Race = new(0x21000, Dr2RaceState.Racing);
        reader.Poll(0); reader.Poll(6);
        reader.Identity = reader.Identity!.Value with { StageAddress = 400 };
        reader.Poll(0); // Same route reloaded into a different stage object.
        Assert.Equal(new[] { true, false, false, true, true }, welcomes);
        Assert.Equal(new[] { 5, 5 }, reader.Numbers);
    }

    [Fact]
    public void TrackIdentifiedAfterGridCorrectsTheVisitBeforeTheNextRestart()
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", "fr5") };
        reader.Poll(0); reader.Poll(6);
        reader.Identity = null;
        reader.Race = new(0x21000, Dr2RaceState.Racing);
        reader.Poll(0);
        Assert.True(reader.IsTrackPending);
        Assert.True(reader.IsStageRestart);
        reader.Identity = new(5500, "wales_rally_02_route_4", "fr5");
        reader.Poll(0);
        Assert.False(reader.IsTrackPending);
        Assert.False(reader.IsStageRestart);
        reader.Poll(6); reader.Poll(0);
        Assert.True(reader.IsStageRestart);
    }

    [Fact]
    public void NativeCountdownAndGoAreAnnouncedOnce()
    {
        var reader = new Reader();
        reader.Poll(0);
        Assert.Empty(reader.Numbers);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        reader.Poll(1);
        reader.Poll(2);
        reader.Poll(2);
        reader.Poll(null);
        reader.Poll(2);
        reader.Poll(3);
        reader.Poll(4);
        reader.Poll(5);
        reader.Poll(6);
        Assert.Equal(new[] { 5, 4, 3, 2, 1 }, reader.Numbers);
        var go = Assert.Single(reader.Changes.Where(e => e.NewGameState == GameState.Racing));
        Assert.Equal(GameState.CountingDown, go.LastGameState);
        reader.Poll(6);
        Assert.Equal(5, reader.Numbers.Length);
    }

    [Fact]
    public void AttachmentDuringCountdownOnlyAnnouncesTheCurrentNativeNumber()
    {
        var reader = new Reader();
        reader.Poll(3);
        reader.Poll(3);
        Assert.Equal(new[] { 3 }, reader.Numbers);
    }

    [Fact]
    public void LeavingGridSuppressesStaleMemoryAndNewStageCanCountAgain()
    {
        var reader = new Reader();
        reader.Poll(1);
        reader.Race = new(0x20000, Dr2RaceState.None);
        reader.Poll(2);
        reader.Race = new(0x21000, Dr2RaceState.Racing);
        reader.Poll(0);
        reader.Poll(1);
        Assert.Equal(new[] { 5, 5 }, reader.Numbers);
        reader.Race = null;
        reader.Uninitialize(new DirtRally2());
        reader.Poll(2);
        Assert.Equal(new[] { 5, 5 }, reader.Numbers);
    }

    [Fact]
    public void MissingNativeRaceDoesNotPublishDataOrArmCountdown()
    {
        var reader = new Reader { Race = null };
        var count = 0;
        reader.onNewGameData += (_, _) => count++;
        reader.Poll(1);
        Assert.Equal(0, count);
        Assert.Empty(reader.Numbers);
        Assert.Equal(GameState.Unknown, reader.GameState);
    }

    [Fact]
    public void MemoryDrivesPauseResumeAndFinish()
    {
        var reader = new Reader();
        reader.Poll(0);
        reader.Poll(1);
        reader.Poll(6);
        Assert.Equal(GameState.Racing, reader.GameState);
        reader.Race = new(0x20000, Dr2RaceState.Racing) { Paused = true };
        reader.Poll(6);
        Assert.Equal(GameState.Paused, reader.GameState);
        reader.Race = new(0x20000, Dr2RaceState.Racing) { Paused = false };
        reader.Poll(6);
        Assert.Equal(GameState.Racing, reader.GameState);
        reader.Race = new(0x20000, Dr2RaceState.Finished) { FinishSeconds = 223.96f };
        reader.Poll(null); reader.Poll(null);
        var end = Assert.Single(reader.Changes, e => e.NewGameState == GameState.RaceEnd);
        Assert.Equal(223.96f, end.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Assert.Equal(GameStateRaceEnd.Normal, end.Parameters[GameStateRaceEndProperty.FINISH_STATE]);
    }

    [Fact]
    public void StartLightsWithoutMotionThenFirstPositionFarIntoStageRequireASeek()
    {
        var reader = new Reader();
        reader.Poll(1);
        reader.Race = reader.Race!.Value with { StageSeconds = 30, Progress = new(800, 90, 0, 0, 0) };
        reader.Poll(6);
        Assert.True(reader.IsSeeking);
        reader.Race = reader.Race.Value with { StageSeconds = 30.04f, Progress = new(801, 90, 0, 0, 0) };
        reader.Poll(6);
        Assert.False(reader.IsSeeking);
    }

    [Theory]
    [InlineData(Dr2RaceState.Finished)]
    [InlineData(Dr2RaceState.Racing)]
    public void PostFinishFramesWithoutANewStartCannotCreateAnotherResult(Dr2RaceState state)
    {
        var reader = new Reader();
        reader.Poll(0);
        reader.Poll(6);
        var result = new Dr2RaceStateSnapshot(0x20000, Dr2RaceState.Finished) { FinishSeconds = 212 };
        reader.Race = result;
        reader.Poll(null);
        var samples = 0;
        reader.onNewGameData += (_, _) => samples++;
        reader.Race = new(0x20000, state) { StageSeconds = 5, Progress = new(100, 80, 0, 0, 0) };
        reader.Poll(null);
        reader.Race = result;
        reader.Poll(null);
        Assert.Equal(0, samples);
        Assert.Equal(GameState.RaceEnd, reader.GameState);
        Assert.Single(reader.Changes, evt => evt.NewGameState == GameState.RaceEnd);
    }

    [Theory]
    [InlineData("route_")]
    [InlineData("route_999")]
    public void UnresolvedRouteDuringLoadingCannotBlockLaterValidPacenotes(string loadingRoute)
    {
        var buffers = new byte[128];
        "spain_rally_01"u8.CopyTo(buffers);
        System.Text.Encoding.ASCII.GetBytes(loadingRoute).CopyTo(buffers, 64);
        string? ReadRoute() => Dr2StageIdentityMemory.ReadRouteId((_, _) => buffers, 0x140000000);
        var reader = new Reader { Identity = new(5000, ReadRoute(), "fr5") };
        var ready = new List<string>();
        reader.StageMetadataChanged += () => ready.Add(reader.TrackName);
        reader.Poll(0);
        Assert.True(reader.IsPlaybackPending);
        Assert.Equal("UnknownTrack", reader.TrackName);
        Array.Clear(buffers, 64, 64);
        "route_2"u8.CopyTo(buffers.AsSpan(64));
        reader.Identity = new(5000, ReadRoute(), "fr5");
        reader.Poll(1);
        Assert.False(reader.IsPlaybackPending);
        Assert.Equal("ES_ Ribadelles_ Ascenso por valle el Gualet", Assert.Single(ready));
    }

    [Fact]
    public void GridSubscribersSeeNativeStageAndCarBeforeAnyPacket()
    {
        var reader = new Reader { Identity = new(6681.609863f, "usa_rally_01_route_5", "fr5") };
        string[]? atStart = null;
        reader.onGameStateChanged += e =>
        {
            if (e.NewGameState == GameState.RaceBegin)
                atStart = [reader.TrackName, reader.CarName, reader.CarClass];
        };
        reader.Poll(0);
        Assert.Equal(new[] { "US_ New England_ Fury Lake Depart", "Ford Fiesta R5", "R5" }, atStart);
    }

    [Fact]
    public void ACompleteProvisionalRouteCanChangeBeforeGoWithoutRescanningWhileRacing()
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", "fr5") { StageAddress = 100 } };
        var changes = new List<string>();
        reader.StageMetadataChanged += () => changes.Add(reader.TrackName);
        reader.Poll(0);
        Assert.False(reader.IsPlaybackPending);
        reader.Identity = null;
        reader.Poll(0);
        Assert.Empty(changes);
        reader.Identity = new(5500, "wales_rally_02_route_4", "fr5") { StageAddress = 200 };
        reader.Poll(1);
        reader.Poll(2);
        reader.Poll(6);
        Assert.Equal("UK_ Powys_ Dyffryn Afon", Assert.Single(changes));
        Assert.Equal(5500, reader.CurrentGameData.TrackLength);
        Assert.False(reader.IsStageRestart);
        var reads = reader.IdentityReads;
        reader.Poll(6);
        reader.Poll(6);
        Assert.Equal(reads, reader.IdentityReads);
    }

    [Fact]
    public void LoadingANewSceneCannotCombineTheOldRouteWithTheNewCar()
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", null) { StageAddress = 100 } };
        reader.Poll(0);
        reader.Identity = new(null, null, "fr5") { StageAddress = 200 };
        reader.Poll(0);
        Assert.True(reader.IsTrackPending);
        Assert.Equal(0, reader.CurrentGameData.TrackLength);
        reader.Identity = new(5500, "wales_rally_02_route_4", "fr5") { StageAddress = 200 };
        reader.Poll(0);
        Assert.Equal("UK_ Powys_ Dyffryn Afon", reader.TrackName);
        Assert.Equal("Ford Fiesta R5", reader.CarName);
        Assert.Equal(5500, reader.CurrentGameData.TrackLength);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorrectedGridRouteReplacesTheScriptEvenIfTheOldLoadIsInFlight(bool missingBetweenScenes)
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", null) { StageAddress = 100 } };
        var session = new ExternalPacenoteSession();
        reader.StageMetadataChanged += () => session.InvalidateIfTrackChanged(reader.TrackName);
        reader.Poll(0);
        var previous = session.Ready;
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var queue = new List<string>();
        var first = session.PrepareAsync(reader.TrackName, () =>
        {
            loading.SetResult();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            queue.Add("old load");
        }, () => queue.Add("old start calls"));
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Task<bool> next;
        try
        {
            if (missingBetweenScenes)
            {
                reader.Identity = new(null, null, "fr5") { StageAddress = 200 };
                reader.Poll(0);
                Assert.True(reader.IsPlaybackPending);
                Assert.False(session.IsStarted);
            }
            reader.Identity = new(5500, "wales_rally_02_route_4", "fr5") { StageAddress = 200 };
            reader.Poll(0);
            Assert.False(reader.IsPlaybackPending);
            Assert.False(session.IsStarted);
            Assert.NotSame(previous, session.Ready);
            next = session.PrepareAsync(reader.TrackName, () => queue.Add(reader.TrackName), () => queue.Add("new start calls"));
        }
        finally
        {
            release.Set();
        }
        Assert.False(await first);
        Assert.False(await previous);
        Assert.True(await next);
        Assert.True(await session.Ready);
        Assert.Equal(new[] { "old load", "UK_ Powys_ Dyffryn Afon", "new start calls" }, queue);
    }

    [Fact]
    public async Task CarResolvingOnTheSameGridKeepsThePreparedRoute()
    {
        var reader = new Reader { Identity = new(5000, "usa_rally_01_route_5", null) { StageAddress = 100 } };
        var session = new ExternalPacenoteSession();
        reader.StageMetadataChanged += () => session.InvalidateIfTrackChanged(reader.TrackName);
        reader.Poll(0);
        var ready = session.Ready;
        Assert.True(await session.PrepareAsync(reader.TrackName, () => { }, () => { }));
        reader.Identity = new(5000, "usa_rally_01_route_5", "fr5") { StageAddress = 100 };
        reader.Poll(0);
        Assert.Equal("Ford Fiesta R5", reader.CarName);
        Assert.True(session.IsStarted);
        Assert.Same(ready, session.Ready);
        Assert.False(await session.PrepareAsync(reader.TrackName, () => { }, () => { }));
    }

    [Fact]
    public void NativeIdentityArrivingAfterGoUpdatesSubscribersOnceAndClearsOnStageChange()
    {
        var reader = new Reader();
        var changes = new List<string>();
        reader.StageMetadataChanged += () => changes.Add(reader.TrackName);
        reader.Poll(0);
        reader.Poll(6);
        Assert.True(reader.IsTrackPending);
        reader.Identity = new(6681.61f, "usa_rally_01_route_5", "fr5");
        reader.Poll(6);
        reader.Poll(6);
        Assert.Equal("US_ New England_ Fury Lake Depart", Assert.Single(changes));
        Assert.False(reader.IsTrackPending);
        reader.Race = new(0x21000, Dr2RaceState.Racing);
        reader.Identity = null;
        reader.Poll(0);
        Assert.True(reader.IsTrackPending);
        Assert.Equal("UnknownCar", reader.CarName);
    }

    [Theory]
    [InlineData("wales_rally_02_route_4", "UK_ Powys_ Dyffryn Afon")]
    [InlineData("wales_rally_02_route_3", "UK_ Powys_ Dyffryn Afon Reverse")]
    [InlineData("france_rally_01_route_2", "MC_ Monte Carlo_ Gordolon – Courte montee")]
    [InlineData("france_rally_01_route_5", "MC_ Monte Carlo_ Col de Turini – Descente")]
    public void MidStageAttachUsesRouteIdWithoutLengthOrStartPosition(string id, string name)
    {
        var reader = new Reader { Identity = new(null, id, "fr5") };
        reader.Poll(6);
        Assert.Equal(name, reader.TrackName);
    }

    [Fact]
    public void CarResetUsesConsecutiveRacingFramesAndIgnoresPauseAndLostFrames()
    {
        var reader = new Reader();
        var resets = 0;
        reader.onCarReset += () => resets++;
        void Frame(float time, float distance, float speed, bool paused = false)
        {
            reader.Race = new(0x20000, Dr2RaceState.Racing)
                { StageSeconds = time, Progress = new(distance, speed, 0, 0, 0), Paused = paused };
            reader.Poll(6);
        }
        Frame(5, 200, 75);
        Frame(6, 150, 0);
        Assert.Equal(1, resets);
        Frame(7, 250, 90, true);
        Frame(8, 150, 0);
        Frame(9, 250, 90);
        reader.Race = null;
        reader.Poll(null);
        Frame(10, 150, 0);
        Assert.Equal(1, resets);
    }

    public static IEnumerable<object[]> SupportedRoutes() =>
        DRHelper.Instance.RouteNames_DR2.Select(route => new object[] { route.Key, route.Value });

    [Fact]
    public void TrackLengthOnlyRequiresAStableFirstSegment()
    {
        const ulong image = 0x140000000;
        uint count = 4097;
        byte[] Read(ulong address, int size) => address switch
        {
            image + 0x1588800 => BitConverter.GetBytes(0x20000UL),
            0x20280 or 0x30010 => BitConverter.GetBytes(1U),
            0x200c8 => BitConverter.GetBytes(0x30000UL),
            0x30018 => BitConverter.GetBytes(0x40000UL),
            0x40030 => BitConverter.GetBytes(count),
            0x40020 => BitConverter.GetBytes(0x50000UL),
            0x50000 => BitConverter.GetBytes(0x60000UL),
            0x600c8 => BitConverter.GetBytes(7300f),
            _ => throw new IOException()
        };
        Assert.Equal(7300f, Dr2StageIdentityMemory.Read(Read, image).TrackLength);
        count = 0;
        Assert.Null(Dr2StageIdentityMemory.Read(Read, image).TrackLength);
    }

    [Theory]
    [MemberData(nameof(SupportedRoutes))]
    public void EverySupportedRouteDecodesAndPublishesAtMidStage(string key, string expected)
    {
        const ulong image = 0x140000000;
        var separator = key.LastIndexOf("_route_", StringComparison.Ordinal);
        var buffers = new byte[128];
        System.Text.Encoding.ASCII.GetBytes(key[..separator]).CopyTo(buffers, 0);
        System.Text.Encoding.ASCII.GetBytes(key[(separator + 1)..]).CopyTo(buffers, 64);
        var id = Dr2StageIdentityMemory.ReadRouteId((address, count) =>
        {
            Assert.Equal(image + 0x168cb80, address);
            Assert.Equal(buffers.Length, count);
            return buffers;
        }, image);
        var reader = new Reader { Identity = new(null, id, "fr5") };
        reader.Poll(6);
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Equal(expected.Replace(',', '_'), reader.TrackName);
    }

    [Fact]
    public void NativeRouteCatalogCoversEveryPreviouslySupportedVenue()
    {
        var original = DRHelper.Instance.ItineraryMap_DR2.Values.SelectMany(stages => stages)
            .Select(stage => stage.track_name).ToHashSet(StringComparer.Ordinal);
        Assert.True(original.SetEquals(DRHelper.Instance.RouteNames_DR2.Values));
    }

    [Theory]
    [InlineData(15, 10, 1, 0, 5)]
    [InlineData(15, 10, 0, 0, -5)]
    [InlineData(5, 95, 1, 1, 10)]
    [InlineData(95, 5, 0, 1, 10)]
    [InlineData(105, 0, 1, 0, 100)]
    public void NativeStageDistanceUsesRouteDirectionAndWrap(float point, float start, byte direction, byte closed, float expected)
    {
        byte[] Coordinate(float value)
        {
            var data = new byte[12];
            BitConverter.GetBytes(100f).CopyTo(data, 0);
            data[4] = closed;
            data[5] = direction;
            BitConverter.GetBytes(value).CopyTo(data, 8);
            return data;
        }
        Assert.Equal(expected, Dr2StageProgressMemory.CalculateDistance(Coordinate(point), Coordinate(start)));
    }

    [Fact]
    public void NativePlaybackProgressAdvancesAndSkipsMissingSamples()
    {
        var reader = new Reader { Identity = new(6681.61f, "usa_rally_01_route_5", "fr5") };
        var samples = new List<GameData>();
        reader.onNewGameData += (_, sample) => samples.Add(sample);
        void Advance(float distance, float seconds)
        {
            reader.Race = new(0x20000, Dr2RaceState.Racing)
            { StageSeconds = seconds, Progress = new(distance, 90, 2, 3, 4), Paused = false };
            reader.Poll(6);
        }
        Advance(100, 5);
        Advance(220, 9);
        reader.Race = new(0x20000, Dr2RaceState.Racing);
        reader.Poll(6);
        Assert.Equal(new float[] { 100, 220 }, samples.Select(s => s.LapDistance));
        Advance(315, 12);
        Assert.Equal(315, reader.CurrentGameData.LapDistance);
        Assert.Equal(90, reader.CurrentGameData.Speed);
        Assert.Equal(12, reader.CurrentGameData.LapTime);
        Assert.Equal(6681.61f, reader.CurrentGameData.TrackLength);
    }

}
