using Microsoft.Data.Sqlite;
using Dapper;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Tests.Base;

[CollectionDefinition("ReplayManager", DisableParallelization = true)]
public sealed class ReplayManagerCollection : ICollectionFixture<ReplayManagerFixture>
{
}

public sealed class ReplayManagerFixture
{
}

[Collection("ReplayManager")]
public class ReplayManagerTest
{
    [Fact]
    public async Task SavingLockedReplayDoesNotEvictUnlockedReplayOrVideo()
    {
        var database = GetTempDatabasePath();
        var video = Path.Combine(Path.GetDirectoryName(database)!, "best.mp4");
        var config = Config.Instance;
        var limit = config.ReplayStoredCountLimit;
        var deleteVideo = config.ReplayDeleteRelatedVideo;
        try
        {
            config.ReplayStoredCountLimit = 1;
            config.ReplayDeleteRelatedVideo = true;
            var manager = ReplayManager.Instance;
            manager.Init(database);
            File.WriteAllText(video, "test");
            var game = new TestGame("Locked replay");
            var first = CreateReplay(DateTime.UtcNow);
            first.video_path = video;
            var next = CreateReplay(first.date.AddMinutes(3));
            next.locked = true;
            await manager.SaveReplayAsync(game, first, [new() { time = 1, distance = 10 }], []);
            await manager.SaveReplayAsync(game, next, [new() { time = 2, distance = 20 }], []);
            Assert.Equal(2, (await manager.getReplays(game)).Count());
            Assert.True(File.Exists(video));
        }
        finally
        {
            config.ReplayStoredCountLimit = limit;
            config.ReplayDeleteRelatedVideo = deleteVideo;
            TryDelete(database);
        }
    }

    [Fact]
    public async Task BusyRecordingDoesNotFailTheNextReplaySave()
    {
        var database = GetTempDatabasePath();
        var video = Path.Combine(Path.GetDirectoryName(database)!, "busy.mp4");
        var config = Config.Instance;
        var limit = config.ReplayStoredCountLimit;
        var deleteVideo = config.ReplayDeleteRelatedVideo;
        try
        {
            config.ReplayStoredCountLimit = 1;
            config.ReplayDeleteRelatedVideo = true;
            var manager = ReplayManager.Instance;
            manager.Init(database);
            using var locked = File.Open(video, FileMode.Create, FileAccess.Write, FileShare.Read);
            var game = new TestGame("Busy recording");
            var first = CreateReplay(DateTime.UtcNow);
            first.video_path = video;
            var next = CreateReplay(first.date.AddMinutes(3));
            await manager.SaveReplayAsync(game, first, [new() { time = 1, distance = 10 }], []);
            await manager.SaveReplayAsync(game, next, [new() { time = 2, distance = 20 }], []);
            Assert.Equal(next.id, Assert.Single(await manager.getReplays(game)).id);
            Assert.True(File.Exists(video));
        }
        finally
        {
            config.ReplayStoredCountLimit = limit;
            config.ReplayDeleteRelatedVideo = deleteVideo;
            TryDelete(database);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedVideoSurvivesUntilLastReplayIsDeleted(bool automaticCleanup)
    {
        var database = GetTempDatabasePath();
        var video = Path.Combine(Path.GetDirectoryName(database)!, "shared.mp4");
        var config = Config.Instance;
        var limit = config.ReplayStoredCountLimit;
        var deleteVideo = config.ReplayDeleteRelatedVideo;
        try
        {
            config.ReplayStoredCountLimit = automaticCleanup ? 1 : 2;
            config.ReplayDeleteRelatedVideo = true;
            var manager = ReplayManager.Instance;
            manager.Init(database);
            await File.WriteAllTextAsync(video, "test recording");
            var game = new TestGame("Shared recording");
            var first = CreateReplay(DateTime.UtcNow);
            var second = CreateReplay(first.date.AddMinutes(3));
            first.video_path = video;
            second.video_path = Path.Combine(Path.GetDirectoryName(database)!, ".", "shared.mp4");
            second.finish_time += 1;
            await manager.SaveReplayAsync(game, first, [new() { time = 1, distance = 10 }], []);
            await manager.SaveReplayAsync(game, second, [new() { time = 2, distance = 20 }], []);
            if (!automaticCleanup) await manager.deleteReplay(first.id);
            Assert.Equal(second.id, Assert.Single(await manager.getReplays(game)).id);
            Assert.True(File.Exists(video));
            await manager.deleteReplay(second.id);
            Assert.False(File.Exists(video));
        }
        finally
        {
            config.ReplayStoredCountLimit = limit;
            config.ReplayDeleteRelatedVideo = deleteVideo;
            TryDelete(database);
        }
    }

    [Fact]
    public async Task AudioExportRejectsMissingRecordingBeforeWritingTelemetry()
    {
        var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var replay = new Replay { video_path = Path.Combine(destination, "missing.mp4") };
        var error = await Assert.ThrowsAsync<FileNotFoundException>(() =>
            ReplayManager.Instance.ExportReplayWithAudio(new TestGame("Audio"), replay, destination));
        Assert.Equal(replay.video_path, error.FileName);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void TimelineLookupHandlesDuplicateAndReverseDistanceSamples()
    {
        var details = new List<ReplayDetailsPerTime>
        {
            new() { time = 0, distance = 0, timestamp = 100 },
            new() { time = 1, distance = 100, timestamp = 200 },
            new() { time = 1, distance = 101, timestamp = 200 },
            new() { time = 2, distance = 90, timestamp = 300 },
            new() { time = 3, distance = 150, timestamp = 400 }
        };

        var lookup = ReplayTimelineLookup.From(details);

        Assert.Equal(1, lookup.GetTimeByDistance(100));
        Assert.Equal(100, lookup.GetDistanceByTime(1));
        Assert.Equal(200, lookup.GetTimestampByDistance(100));
        Assert.Equal(3, lookup.GetByTimestamp(400).time);
        Assert.Equal(90, lookup.GetByTime(2).distance);
    }

    [Fact]
    public async Task InitializationReportsDatabaseAndLegacyImportProgress()
    {
        var databasePath = GetTempDatabasePath();
        var progress = new List<string>();
        var game = new TestGame("Missing Legacy Replay " + Guid.NewGuid().ToString("N"));

        try
        {
            ReplayManager.Instance.Init(databasePath, progress.Add);
            await ReplayManager.Instance.ImportLegacyReplaysAsync(new[] { game }, progress.Add);

            Assert.Contains("Replay manager: initializing replay database.", progress);
            Assert.Contains(progress, message => message.StartsWith("Replay manager: database ready after ", StringComparison.Ordinal));
            Assert.Contains("Replay manager: scanning 0 legacy replay database(s).", progress);
            Assert.Contains(progress, message => message.StartsWith("Replay manager: no legacy replay import needed after ", StringComparison.Ordinal));
        }
        finally
        {
            TryDelete(databasePath);
        }
    }

    [Fact]
    public async Task LegacyImportSkipsUnchangedSourcesAndRescansModifiedSource()
    {
        var databasePath = GetTempDatabasePath();
        var game = new TestGame("Legacy Replay " + Guid.NewGuid().ToString("N"));
        var legacyDatabasePath = Path.Combine(Path.GetDirectoryName(databasePath)!, $"{game.Name}{Constants.FILEEXT_REPLAYS}");
        var progress = new List<string>();

        try
        {
            await CreateLegacyReplayDatabaseAsync(legacyDatabasePath, "Stage One");
            ReplayManager.Instance.Init(databasePath);

            await ReplayManager.Instance.ImportLegacyReplaysAsync(new[] { game }, _ => legacyDatabasePath, progress.Add);
            Assert.Contains(progress, message => message.Contains("checking 1 legacy replay database(s); scanning 1, skipped 0 unchanged.", StringComparison.Ordinal));
            Assert.Single(await ReplayManager.Instance.getReplays(game));

            progress.Clear();
            await ReplayManager.Instance.ImportLegacyReplaysAsync(new[] { game }, _ => legacyDatabasePath, progress.Add);
            Assert.Contains(progress, message => message.Contains("checking 1 legacy replay database(s); scanning 0, skipped 1 unchanged.", StringComparison.Ordinal));
            Assert.Single(await ReplayManager.Instance.getReplays(game));

            await AppendLegacyReplayAsync(legacyDatabasePath, "Stage Two");
            progress.Clear();
            await ReplayManager.Instance.ImportLegacyReplaysAsync(new[] { game }, _ => legacyDatabasePath, progress.Add);
            Assert.Contains(progress, message => message.Contains("checking 1 legacy replay database(s); scanning 1, skipped 0 unchanged.", StringComparison.Ordinal));
            Assert.Equal(2, (await ReplayManager.Instance.getReplays(game)).Count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDelete(databasePath);
        }
    }

    [Fact]
    public void ReplayComparisonNormalizesProgressAndUsesTheRecordedFinish()
    {
        var replay = new Replay
        {
            finish_time = 100,
            track_length = 1000
        };
        var lookup = ReplayTimelineLookup.From(
            new List<ReplayDetailsPerTime>
            {
                new() { time = 0, distance = 0 },
                new() { time = 50, distance = 500 },
                new() { time = 90, distance = 900 }
            },
            ReplayComparisonCalculator.CreateTerminalSample(replay));
        var current = new GameData
        {
            LapTime = 52,
            LapDistance = 400,
            CompletionRate = 0.5f,
            TrackLength = 800
        };

        var comparison = ReplayComparisonCalculator.Create(current, replay, lookup);

        Assert.True(comparison.Valid);
        Assert.InRange(comparison.CurrentCompletionRate, 0.499f, 0.501f);
        Assert.InRange(comparison.BestTimeAtCurrentProgress, 49.999f, 50.001f);
        Assert.InRange(comparison.DeltaAtCurrentProgress, 1.999f, 2.001f);
        Assert.InRange(comparison.BestCompletionRateAtCurrentTime, 0.519f, 0.521f);
        Assert.InRange(comparison.BestDistanceAtCurrentTime, 415.9f, 416.1f);
        Assert.InRange(lookup.GetTimeByDistance(1000), 99.999f, 100.001f);
    }

    [Fact]
    public void ReplayComparisonFallsBackToDistanceWhenProgressIsNotReported()
    {
        var replay = new Replay
        {
            finish_time = 100,
            track_length = 1000
        };
        var lookup = ReplayTimelineLookup.From(
            new List<ReplayDetailsPerTime>
            {
                new() { time = 0, distance = 0 },
                new() { time = 100, distance = 1000 }
            });
        var current = new GameData
        {
            LapTime = 55,
            LapDistance = 400,
            CompletionRate = 0,
            TrackLength = 800
        };

        var comparison = ReplayComparisonCalculator.Create(current, replay, lookup);

        Assert.True(comparison.Valid);
        Assert.InRange(comparison.CurrentCompletionRate, 0.499f, 0.501f);
        Assert.InRange(comparison.BestTimeAtCurrentProgress, 49.999f, 50.001f);
        Assert.InRange(comparison.DeltaAtCurrentProgress, 4.999f, 5.001f);
    }

    [Fact]
    public void TimelineLookupAddsTheRecordedFinishWhenTelemetryContainsNonFiniteValues()
    {
        var replay = new Replay
        {
            finish_time = 100,
            track_length = 1000
        };

        var lookup = ReplayTimelineLookup.From(
            new List<ReplayDetailsPerTime>
            {
                new() { time = 0, distance = 0 },
                new() { time = float.NaN, distance = float.NaN },
                new() { time = 90, distance = 900 }
            },
            ReplayComparisonCalculator.CreateTerminalSample(replay));

        Assert.InRange(lookup.GetTimeByDistance(1000), 99.999f, 100.001f);
        Assert.InRange(lookup.GetDistanceByTime(100), 999.999f, 1000.001f);
    }

    [Fact]
    public async Task SaveReplayAsyncPersistsDuplicateTimeSamples()
    {
        var databasePath = GetTempDatabasePath();
        var game = new TestGame("Replay Test Game");

        try
        {
            ReplayManager.Instance.Init(databasePath);

            var replay = new Replay
            {
                track = "Stage",
                car = "Car",
                car_class = "Class",
                finish_time = 123.45f,
                track_length = 1000,
                checkpoints = 2,
                date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)
            };
            var details = new List<ReplayDetailsPerTime>
            {
                new() { time = 0, distance = 0, timestamp = 100 },
                new() { time = 1, distance = 100, timestamp = 200 },
                new() { time = 1, distance = 101, timestamp = 201 },
                new() { time = 2, distance = 200, timestamp = 300 }
            };
            var checkpoints = new List<ReplayDetailsPerCheckpoint>
            {
                new() { checkpoint = 0, time = 0, distance = 0 },
                new() { checkpoint = 1, time = 1, distance = 100 }
            };

            await ReplayManager.Instance.SaveReplayAsync(game, replay, details, checkpoints);
            await ReplayManager.Instance.FlushPendingSavesAsync();

            var saved = await ReplayManager.Instance.getReplay(replay.id);
            var savedDetails = await ReplayManager.Instance.getReplayDetailsPerTime(replay.id);

            Assert.True(saved.available);
            Assert.False(string.IsNullOrWhiteSpace(saved.fingerprint));
            Assert.Equal(4, savedDetails.Count);
            Assert.Equal(2, savedDetails.Count(d => d.time == 1));
        }
        finally
        {
            TryDelete(databasePath);
        }
    }

    [Fact]
    public async Task ReplayFingerprintIgnoresReplayDate()
    {
        var databasePath = GetTempDatabasePath();
        var game = new TestGame("Replay Test Game");

        try
        {
            ReplayManager.Instance.Init(databasePath);

            var details = new List<ReplayDetailsPerTime>
            {
                new() { time = 0, distance = 0, timestamp = 100 },
                new() { time = 1, distance = 100, timestamp = 200 }
            };
            var checkpoints = new List<ReplayDetailsPerCheckpoint>
            {
                new() { checkpoint = 0, time = 0, distance = 0 }
            };
            var first = CreateReplay(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            var second = CreateReplay(new DateTime(2026, 6, 7, 8, 9, 10, DateTimeKind.Utc));

            await ReplayManager.Instance.SaveReplayAsync(game, first, details, checkpoints);
            await ReplayManager.Instance.SaveReplayAsync(game, second, details, checkpoints);
            await ReplayManager.Instance.FlushPendingSavesAsync();

            Assert.False(string.IsNullOrWhiteSpace(first.fingerprint));
            Assert.Equal(first.fingerprint, second.fingerprint);
        }
        finally
        {
            TryDelete(databasePath);
        }
    }

    [Fact]
    public async Task UntimedReplayCannotDisplaceAPersonalBestInAnyFilter()
    {
        var database = GetTempDatabasePath();
        var game = new TestGame("Replay finish times");
        try
        {
            var manager = ReplayManager.Instance;
            manager.Init(database);
            var valid = CreateReplay(DateTime.UtcNow);
            valid.locked = true;
            await manager.SaveReplayAsync(game, valid, [new() { time = 1, distance = 10 }], []);
            var untimed = CreateReplay(valid.date.AddMinutes(1));
            untimed.finish_time = 0;
            await manager.SaveReplayAsync(game, untimed, [new() { time = 2, distance = 20 }], []);
            Assert.Equal(2, (await manager.getReplays(game)).Count);
            Assert.Equal(valid.id, (await manager.getBestReplayByTrack(game, valid.track)).id);
            Assert.Equal(valid.id, (await manager.getBestReplayByTrackAndCarClass(game, valid.track, valid.car_class)).id);
            Assert.Equal(valid.id, (await manager.getBestReplayByTrackAndCarName(game, valid.track, valid.car)).id);
        }
        finally
        {
            TryDelete(database);
        }
    }

    [Fact]
    public async Task HeaderOnlyReplayIsUnavailableAndExcludedFromBestReplay()
    {
        var databasePath = GetTempDatabasePath();
        var game = new TestGame("Replay Test Game");

        try
        {
            ReplayManager.Instance.Init(databasePath);
            await using (var connection = new SqliteConnection($"Data Source={databasePath}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO replay (game, track, car, car_class, finish_time, track_length, retired, checkpoints, date, comment, video_path, locked, video_begin_timestamp, video_end_timestamp)
                    VALUES ('Replay Test Game', 'Stage', 'Car', 'Class', 10, 1000, 0, 2, '', '', '', 0, 0, 0);";
                await command.ExecuteNonQueryAsync();
                command.CommandText = @"
                    UPDATE replay_manager_state
                    SET value = '0'
                    WHERE state_key = 'replay_metadata_version';";
                await command.ExecuteNonQueryAsync();
            }

            ReplayManager.Instance.Init(databasePath);

            var replays = await ReplayManager.Instance.getReplays(game);
            var best = await ReplayManager.Instance.GetBestReplay(game, "Stage", "Class", "Car");

            var replay = Assert.Single(replays);
            Assert.False(replay.available);
            Assert.Null(best);
        }
        finally
        {
            TryDelete(databasePath);
        }
    }

    private static Replay CreateReplay(DateTime date)
    {
        return new Replay
        {
            track = "Stage",
            car = "Car",
            car_class = "Class",
            finish_time = 123.45f,
            track_length = 1000,
            checkpoints = 2,
            date = date
        };
    }

    private static string GetTempDatabasePath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ZTMZReplayManagerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "replays.zdb");
    }

    private static void TryDelete(string databasePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static async Task CreateLegacyReplayDatabaseAsync(string databasePath, string track)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = @"
            CREATE TABLE replay (
                id INTEGER PRIMARY KEY,
                track TEXT NOT NULL,
                car TEXT NOT NULL,
                car_class TEXT NOT NULL,
                finish_time REAL NOT NULL,
                track_length REAL NOT NULL,
                retired INTEGER NOT NULL,
                locked INTEGER NOT NULL,
                checkpoints INTEGER NOT NULL,
                date TEXT NOT NULL,
                comment TEXT NOT NULL,
                video_path TEXT NOT NULL,
                video_begin_timestamp INTEGER NOT NULL,
                video_end_timestamp INTEGER NOT NULL
            );
            CREATE TABLE replay_details_per_time (
                id INTEGER NOT NULL,
                time REAL NOT NULL,
                distance REAL NOT NULL,
                timestamp INTEGER NOT NULL
            );
            CREATE TABLE replay_details_per_checkpoint (
                id INTEGER NOT NULL,
                checkpoint INTEGER NOT NULL,
                time REAL NOT NULL,
                distance REAL NOT NULL
            );";
        await command.ExecuteNonQueryAsync();
        await InsertLegacyReplayAsync(connection, track);
    }

    private static async Task AppendLegacyReplayAsync(string databasePath, string track)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await InsertLegacyReplayAsync(connection, track);
    }

    private static async Task InsertLegacyReplayAsync(SqliteConnection connection, string track)
    {
        var replayId = await connection.ExecuteScalarAsync<long>("SELECT COALESCE(MAX(id), 0) + 1 FROM replay");
        await connection.ExecuteAsync(
            @"INSERT INTO replay (
                   id, track, car, car_class, finish_time, track_length, retired, locked,
                   checkpoints, date, comment, video_path, video_begin_timestamp, video_end_timestamp)
               VALUES (
                   @id, @track, 'Car', 'Class', 100, 1000, 0, 0,
                   1, '2026-01-01 00:00:00', '', '', 0, 0);",
            new { id = replayId, track });
        await connection.ExecuteAsync(
            "INSERT INTO replay_details_per_time (id, time, distance, timestamp) VALUES (@id, 0, 0, 1);",
            new { id = replayId });
    }

    private sealed class TestGame : IGame
    {
        public TestGame(string name)
        {
            Name = name;
        }

        public string WindowTitle => string.Empty;
        public string Name { get; }
        public string Description => string.Empty;
        public string ImageUri => string.Empty;
        public string Executable => string.Empty;
        public IGamePacenoteReader GamePacenoteReader => null!;
        public IGameDataReader GameDataReader => null!;
        public IGamePrerequisiteChecker GamePrerequisiteChecker => null!;
        public Dictionary<string, IGameConfig> GameConfigurations { get; set; } = new();
        public Dictionary<string, IGameConfig> DefaultGameConfigurations => GameConfigurations;
        public event Action<int, string>? onCustomMessage;
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }
        public int Order => 0;

        public void OnCustomMessage(int level, string message)
        {
            onCustomMessage?.Invoke(level, message);
        }
    }
}
