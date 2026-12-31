using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using FFMpegCore;
using FFMpegCore.Enums;
using Microsoft.Data.Sqlite;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Base;

public class Replay {
    public int id;
    public string track = "";
    public string car = "";
    public string car_class = "";
    public float finish_time;
    public float track_length;
    public bool retired;
    public bool locked;
    public int checkpoints;
    public string comment = "";
    public string video_path = "";
    public Int64 video_begin_timestamp;
    public Int64 video_end_timestamp;
    public DateTime date;
    public bool available = true;
    public string fingerprint = "";

    public static readonly string CREATION_SQL = @"
        CREATE TABLE IF NOT EXISTS replay (
            id INTEGER PRIMARY KEY AUTOINCREMENT
        );
    ";

    public static readonly List<string> CREATION_ADDITIONAL_COLUMNS_SQL = new List<string> {
        "ALTER TABLE replay ADD COLUMN game TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN track TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN car TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN car_class TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN finish_time REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN track_length REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN retired INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN locked INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN checkpoints INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN date TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN comment TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN video_path TEXT NOT NULL DEFAULT '';",
        "ALTER TABLE replay ADD COLUMN video_begin_timestamp INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN video_end_timestamp INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay ADD COLUMN available INTEGER NOT NULL DEFAULT 1;",
        "ALTER TABLE replay ADD COLUMN fingerprint TEXT NOT NULL DEFAULT '';"
    };

    public string ExportToCSV(IGame game) {
        return ExportToCSVAsync(game).GetAwaiter().GetResult();
    }

    public async Task<string> ExportToCSVAsync(IGame game) {
        var sb = new StringBuilder();
        sb.AppendLine("timestamp,time,distance,completion_rate,speed,clutch,brake,throttle,handbrake,steering,gear,max_gears,rpm,max_rpm,pos_x,pos_y,pos_z");
        var detailsPerTime = await ReplayManager.Instance.getReplayDetailsPerTime(id);
        foreach (var d in detailsPerTime) {
            sb.AppendLine(string.Join(",",
                d.timestamp.ToString(CultureInfo.InvariantCulture),
                d.time.ToString(CultureInfo.InvariantCulture),
                d.distance.ToString(CultureInfo.InvariantCulture),
                d.completion_rate.ToString(CultureInfo.InvariantCulture),
                d.speed.ToString(CultureInfo.InvariantCulture),
                d.clutch.ToString(CultureInfo.InvariantCulture),
                d.brake.ToString(CultureInfo.InvariantCulture),
                d.throttle.ToString(CultureInfo.InvariantCulture),
                d.handbrake.ToString(CultureInfo.InvariantCulture),
                d.steering.ToString(CultureInfo.InvariantCulture),
                d.gear.ToString(CultureInfo.InvariantCulture),
                d.max_gears.ToString(CultureInfo.InvariantCulture),
                d.rpm.ToString(CultureInfo.InvariantCulture),
                d.max_rpm.ToString(CultureInfo.InvariantCulture),
                d.pos_x.ToString(CultureInfo.InvariantCulture),
                d.pos_y.ToString(CultureInfo.InvariantCulture),
                d.pos_z.ToString(CultureInfo.InvariantCulture)));
        }
        return sb.ToString();
    }
}

public class ReplayDetailsPerTime {
    public int id;
    public float time;
    public float distance;
    public Int64 timestamp;
    public float completion_rate;
    public float speed;
    public float clutch;
    public float brake;
    public float throttle;
    public float handbrake;
    public float steering;
    public float gear;
    public float max_gears;
    public float rpm;
    public float max_rpm;
    public float pos_x;
    public float pos_y;
    public float pos_z;
    public float g_long;
    public float g_lat;
    public float brake_temp_rear_left;
    public float brake_temp_rear_right;
    public float brake_temp_front_left;
    public float brake_temp_front_right;
    public float suspension_rear_left;
    public float suspension_rear_right;
    public float suspension_front_left;
    public float suspension_front_right;
    public float suspension_speed_rear_left;
    public float suspension_speed_rear_right;
    public float suspension_speed_front_left;
    public float suspension_speed_front_right;

    public static ReplayDetailsPerTime linearInterpolation(ReplayDetailsPerTime a, ReplayDetailsPerTime b, Int64 timestamp) {
        if (a.timestamp == b.timestamp) {
            return Clone(a);
        }

        var ratio = (float)(timestamp - a.timestamp) / (b.timestamp - a.timestamp);
        var result = Interpolate(a, b, ratio);
        result.timestamp = timestamp;
        return result;
    }

    public static ReplayDetailsPerTime Clone(ReplayDetailsPerTime source) {
        return new ReplayDetailsPerTime {
            id = source.id,
            time = source.time,
            distance = source.distance,
            timestamp = source.timestamp,
            completion_rate = source.completion_rate,
            speed = source.speed,
            clutch = source.clutch,
            brake = source.brake,
            throttle = source.throttle,
            handbrake = source.handbrake,
            steering = source.steering,
            gear = source.gear,
            max_gears = source.max_gears,
            rpm = source.rpm,
            max_rpm = source.max_rpm,
            pos_x = source.pos_x,
            pos_y = source.pos_y,
            pos_z = source.pos_z,
            g_long = source.g_long,
            g_lat = source.g_lat,
            brake_temp_rear_left = source.brake_temp_rear_left,
            brake_temp_rear_right = source.brake_temp_rear_right,
            brake_temp_front_left = source.brake_temp_front_left,
            brake_temp_front_right = source.brake_temp_front_right,
            suspension_rear_left = source.suspension_rear_left,
            suspension_rear_right = source.suspension_rear_right,
            suspension_front_left = source.suspension_front_left,
            suspension_front_right = source.suspension_front_right,
            suspension_speed_rear_left = source.suspension_speed_rear_left,
            suspension_speed_rear_right = source.suspension_speed_rear_right,
            suspension_speed_front_left = source.suspension_speed_front_left,
            suspension_speed_front_right = source.suspension_speed_front_right
        };
    }

    internal static ReplayDetailsPerTime Interpolate(ReplayDetailsPerTime a, ReplayDetailsPerTime b, double ratio) {
        return new ReplayDetailsPerTime {
            id = a.id,
            time = Lerp(a.time, b.time, ratio),
            distance = Lerp(a.distance, b.distance, ratio),
            timestamp = (long)Math.Round(Lerp(a.timestamp, b.timestamp, ratio)),
            completion_rate = Lerp(a.completion_rate, b.completion_rate, ratio),
            speed = Lerp(a.speed, b.speed, ratio),
            clutch = Lerp(a.clutch, b.clutch, ratio),
            brake = Lerp(a.brake, b.brake, ratio),
            throttle = Lerp(a.throttle, b.throttle, ratio),
            handbrake = Lerp(a.handbrake, b.handbrake, ratio),
            steering = Lerp(a.steering, b.steering, ratio),
            gear = Lerp(a.gear, b.gear, ratio),
            max_gears = Lerp(a.max_gears, b.max_gears, ratio),
            rpm = Lerp(a.rpm, b.rpm, ratio),
            max_rpm = Lerp(a.max_rpm, b.max_rpm, ratio),
            pos_x = Lerp(a.pos_x, b.pos_x, ratio),
            pos_y = Lerp(a.pos_y, b.pos_y, ratio),
            pos_z = Lerp(a.pos_z, b.pos_z, ratio),
            g_long = Lerp(a.g_long, b.g_long, ratio),
            g_lat = Lerp(a.g_lat, b.g_lat, ratio),
            brake_temp_rear_left = Lerp(a.brake_temp_rear_left, b.brake_temp_rear_left, ratio),
            brake_temp_rear_right = Lerp(a.brake_temp_rear_right, b.brake_temp_rear_right, ratio),
            brake_temp_front_left = Lerp(a.brake_temp_front_left, b.brake_temp_front_left, ratio),
            brake_temp_front_right = Lerp(a.brake_temp_front_right, b.brake_temp_front_right, ratio),
            suspension_rear_left = Lerp(a.suspension_rear_left, b.suspension_rear_left, ratio),
            suspension_rear_right = Lerp(a.suspension_rear_right, b.suspension_rear_right, ratio),
            suspension_front_left = Lerp(a.suspension_front_left, b.suspension_front_left, ratio),
            suspension_front_right = Lerp(a.suspension_front_right, b.suspension_front_right, ratio),
            suspension_speed_rear_left = Lerp(a.suspension_speed_rear_left, b.suspension_speed_rear_left, ratio),
            suspension_speed_rear_right = Lerp(a.suspension_speed_rear_right, b.suspension_speed_rear_right, ratio),
            suspension_speed_front_left = Lerp(a.suspension_speed_front_left, b.suspension_speed_front_left, ratio),
            suspension_speed_front_right = Lerp(a.suspension_speed_front_right, b.suspension_speed_front_right, ratio)
        };
    }

    private static float Lerp(float a, float b, double ratio) {
        return (float)(a + (b - a) * ratio);
    }

    private static double Lerp(long a, long b, double ratio) {
        return a + (b - a) * ratio;
    }

    public static readonly string CREATION_SQL = @"
        CREATE TABLE IF NOT EXISTS replay_details_per_time (
            id INTEGER
        );
    ";
    public static readonly List<string> CREATION_ADDITIONAL_COLUMNS_SQL = new List<string> {
        "ALTER TABLE replay_details_per_time ADD COLUMN time REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN distance REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN timestamp INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN completion_rate REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN speed REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN clutch REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN brake REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN throttle REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN handbrake REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN steering REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN gear REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN max_gears REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN rpm REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN max_rpm REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN pos_x REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN pos_y REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN pos_z REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN g_long REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN g_lat REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN brake_temp_rear_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN brake_temp_rear_right REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN brake_temp_front_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN brake_temp_front_right REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_rear_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_rear_right REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_front_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_front_right REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_speed_rear_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_speed_rear_right REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_speed_front_left REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_time ADD COLUMN suspension_speed_front_right REAL NOT NULL DEFAULT 0;"
    };
}

public class ReplayDetailsPerCheckpoint {
    public int id;
    public int checkpoint;
    public float time;
    public float distance;

    public static readonly string CREATION_SQL = @"
        CREATE TABLE IF NOT EXISTS replay_details_per_checkpoint (
            id INTEGER
        );
    ";
    public static readonly List<string> CREATION_ADDITIONAL_COLUMNS_SQL = new List<string> {
        "ALTER TABLE replay_details_per_checkpoint ADD COLUMN checkpoint INTEGER NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_checkpoint ADD COLUMN time REAL NOT NULL DEFAULT 0;",
        "ALTER TABLE replay_details_per_checkpoint ADD COLUMN distance REAL NOT NULL DEFAULT 0;"
    };
}

public sealed class ReplayTimelineLookup {
    private readonly List<ReplayDetailsPerTime> _byTimestamp;
    private readonly List<ReplayDetailsPerTime> _byTime;
    private readonly List<ReplayDetailsPerTime> _byDistance;

    public IReadOnlyList<ReplayDetailsPerTime> OrderedByTime => _byTime;
    public IReadOnlyList<ReplayDetailsPerTime> OrderedByDistance => _byDistance;
    public bool HasSamples => _byTime.Count > 0 && _byDistance.Count > 0;
    public float MaximumTime => _byTime.Count == 0 ? 0 : _byTime[^1].time;
    public float MaximumDistance => _byDistance.Count == 0 ? 0 : _byDistance[^1].distance;

    public ReplayTimelineLookup(
        IEnumerable<ReplayDetailsPerTime> details,
        ReplayDetailsPerTime terminalSample = null) {
        var raw = details?
            .Where(d => d != null)
            .Select(ReplayDetailsPerTime.Clone)
            .ToList() ?? new List<ReplayDetailsPerTime>();

        if (ShouldAppendTerminalSample(raw, terminalSample)) {
            raw.Add(ReplayDetailsPerTime.Clone(terminalSample));
        }

        _byTimestamp = BuildMonotonic(raw, d => d.timestamp, d => d.timestamp > 0);
        _byTime = BuildMonotonic(raw, d => d.time, d => !float.IsNaN(d.time));
        _byDistance = BuildMonotonic(raw, d => d.distance, d => !float.IsNaN(d.distance));
    }

    public static ReplayTimelineLookup From(
        IEnumerable<ReplayDetailsPerTime> details,
        ReplayDetailsPerTime terminalSample = null) {
        return new ReplayTimelineLookup(details, terminalSample);
    }

    public ReplayDetailsPerTime GetByTimestamp(long timestamp) {
        return InterpolateBy(_byTimestamp, timestamp, d => d.timestamp, (a, b, ratio) => {
            var result = ReplayDetailsPerTime.Interpolate(a, b, ratio);
            result.timestamp = timestamp;
            return result;
        });
    }

    public ReplayDetailsPerTime GetByTime(float time) {
        return InterpolateBy(_byTime, time, d => d.time, (a, b, ratio) => {
            var result = ReplayDetailsPerTime.Interpolate(a, b, ratio);
            result.time = time;
            return result;
        });
    }

    public long GetTimestampByDistance(float distance) {
        var sample = InterpolateBy(_byDistance, distance, d => d.distance, (a, b, ratio) => {
            var result = ReplayDetailsPerTime.Interpolate(a, b, ratio);
            result.distance = distance;
            return result;
        });
        return sample?.timestamp ?? 0;
    }

    public float GetTimeByDistance(float distance) {
        var sample = InterpolateBy(_byDistance, distance, d => d.distance, (a, b, ratio) => {
            var result = ReplayDetailsPerTime.Interpolate(a, b, ratio);
            result.distance = distance;
            return result;
        });
        return sample?.time ?? 0;
    }

    public float GetDistanceByTime(float time) {
        var sample = InterpolateBy(_byTime, time, d => d.time, (a, b, ratio) => {
            var result = ReplayDetailsPerTime.Interpolate(a, b, ratio);
            result.time = time;
            return result;
        });
        return sample?.distance ?? 0;
    }

    private static List<ReplayDetailsPerTime> BuildMonotonic<T>(
        IEnumerable<ReplayDetailsPerTime> raw,
        Func<ReplayDetailsPerTime, T> selector,
        Func<ReplayDetailsPerTime, bool> predicate)
        where T : IComparable<T> {
        var ordered = raw
            .Where(predicate)
            .OrderBy(selector)
            .ThenBy(d => d.time)
            .ToList();
        var result = new List<ReplayDetailsPerTime>();
        foreach (var detail in ordered) {
            if (result.Count == 0 || selector(detail).CompareTo(selector(result[^1])) > 0) {
                result.Add(detail);
            }
        }

        if (result.Count == 0 && raw.Any()) {
            result.Add(raw.First());
        }

        return result;
    }

    private static bool ShouldAppendTerminalSample(
        IReadOnlyCollection<ReplayDetailsPerTime> details,
        ReplayDetailsPerTime terminalSample) {
        if (details == null || details.Count == 0 || terminalSample == null
            || !float.IsFinite(terminalSample.time)
            || !float.IsFinite(terminalSample.distance)
            || terminalSample.time < 0
            || terminalSample.distance < 0) {
            return false;
        }

        var validDetails = details
            .Where(detail => detail != null
                && float.IsFinite(detail.time)
                && float.IsFinite(detail.distance))
            .ToList();
        if (validDetails.Count == 0) {
            return false;
        }

        var maximumTime = validDetails.Max(detail => detail.time);
        var maximumDistance = validDetails.Max(detail => detail.distance);
        const float tolerance = 0.001f;
        return terminalSample.time >= maximumTime - tolerance
               && terminalSample.distance >= maximumDistance - tolerance
               && (terminalSample.time > maximumTime + tolerance
                   || terminalSample.distance > maximumDistance + tolerance);
    }

    private static ReplayDetailsPerTime InterpolateBy<T>(
        IReadOnlyList<ReplayDetailsPerTime> details,
        T value,
        Func<ReplayDetailsPerTime, T> selector,
        Func<ReplayDetailsPerTime, ReplayDetailsPerTime, double, ReplayDetailsPerTime> interpolate)
        where T : struct, IComparable<T>, IConvertible {
        if (details.Count == 0) {
            return null;
        }

        if (value.CompareTo(selector(details[0])) <= 0) {
            return ReplayDetailsPerTime.Clone(details[0]);
        }

        if (value.CompareTo(selector(details[^1])) >= 0) {
            return ReplayDetailsPerTime.Clone(details[^1]);
        }

        var low = 0;
        var high = details.Count - 1;
        while (low <= high) {
            var mid = low + ((high - low) / 2);
            var comparison = selector(details[mid]).CompareTo(value);
            if (comparison == 0) {
                return ReplayDetailsPerTime.Clone(details[mid]);
            }

            if (comparison < 0) {
                low = mid + 1;
            } else {
                high = mid - 1;
            }
        }

        var upper = Math.Clamp(low, 1, details.Count - 1);
        var lower = upper - 1;
        var lowerValue = Convert.ToDouble(selector(details[lower]), CultureInfo.InvariantCulture);
        var upperValue = Convert.ToDouble(selector(details[upper]), CultureInfo.InvariantCulture);
        if (Math.Abs(upperValue - lowerValue) < double.Epsilon) {
            return ReplayDetailsPerTime.Clone(details[lower]);
        }

        var ratio = (Convert.ToDouble(value, CultureInfo.InvariantCulture) - lowerValue) / (upperValue - lowerValue);
        return interpolate(details[lower], details[upper], ratio);
    }
}

/// <summary>
/// Immutable comparison values for one live telemetry sample against the selected replay.
/// All positions are normalized to stage completion rate so replay metadata from a stage
/// length correction cannot shift the comparison along the route.
/// </summary>
public sealed class ReplayComparisonSnapshot {
    public static ReplayComparisonSnapshot Unavailable { get; } = new(
        valid: false,
        currentCompletionRate: 0,
        bestTimeAtCurrentProgress: 0,
        deltaAtCurrentProgress: 0,
        bestCompletionRateAtCurrentTime: 0,
        bestDistanceAtCurrentTime: 0);

    public ReplayComparisonSnapshot(
        bool valid,
        float currentCompletionRate,
        float bestTimeAtCurrentProgress,
        float deltaAtCurrentProgress,
        float bestCompletionRateAtCurrentTime,
        float bestDistanceAtCurrentTime) {
        Valid = valid;
        CurrentCompletionRate = currentCompletionRate;
        BestTimeAtCurrentProgress = bestTimeAtCurrentProgress;
        DeltaAtCurrentProgress = deltaAtCurrentProgress;
        BestCompletionRateAtCurrentTime = bestCompletionRateAtCurrentTime;
        BestDistanceAtCurrentTime = bestDistanceAtCurrentTime;
    }

    public bool Valid { get; }
    public float CurrentCompletionRate { get; }
    public float BestTimeAtCurrentProgress { get; }
    public float DeltaAtCurrentProgress { get; }
    public float BestCompletionRateAtCurrentTime { get; }
    public float BestDistanceAtCurrentTime { get; }
}

public static class ReplayComparisonCalculator {
    private const float MinimumTrackLength = 0.01f;

    public static ReplayComparisonSnapshot Create(
        GameData currentData,
        Replay referenceReplay,
        ReplayTimelineLookup referenceTimeline) {
        if (referenceReplay == null || referenceTimeline == null || !referenceTimeline.HasSamples
            || !float.IsFinite(currentData.LapTime)
            || currentData.LapTime < 0) {
            return ReplayComparisonSnapshot.Unavailable;
        }

        var referenceTrackLength = GetReferenceTrackLength(referenceReplay, referenceTimeline);
        if (referenceTrackLength < MinimumTrackLength) {
            return ReplayComparisonSnapshot.Unavailable;
        }

        var currentCompletionRate = GetCurrentCompletionRate(currentData);
        var referenceDistanceAtCurrentProgress = currentCompletionRate * referenceTrackLength;
        var bestTimeAtCurrentProgress = referenceTimeline.GetTimeByDistance(referenceDistanceAtCurrentProgress);
        var bestReferenceDistanceAtCurrentTime = referenceTimeline.GetDistanceByTime(currentData.LapTime);
        var bestCompletionRateAtCurrentTime = ClampCompletionRate(
            bestReferenceDistanceAtCurrentTime / referenceTrackLength);
        var bestDistanceAtCurrentTime = MapReferenceDistanceToCurrentDistance(
            bestReferenceDistanceAtCurrentTime,
            currentData.TrackLength,
            referenceTrackLength);

        if (!float.IsFinite(bestTimeAtCurrentProgress)
            || !float.IsFinite(bestCompletionRateAtCurrentTime)
            || !float.IsFinite(bestDistanceAtCurrentTime)) {
            return ReplayComparisonSnapshot.Unavailable;
        }

        return new ReplayComparisonSnapshot(
            valid: true,
            currentCompletionRate,
            bestTimeAtCurrentProgress,
            currentData.LapTime - bestTimeAtCurrentProgress,
            bestCompletionRateAtCurrentTime,
            bestDistanceAtCurrentTime);
    }

    public static ReplayDetailsPerTime CreateTerminalSample(Replay replay) {
        if (replay == null
            || !float.IsFinite(replay.finish_time)
            || !float.IsFinite(replay.track_length)
            || replay.finish_time < 0
            || replay.track_length < MinimumTrackLength) {
            return null;
        }

        return new ReplayDetailsPerTime {
            time = replay.finish_time,
            distance = replay.track_length
        };
    }

    public static float GetCurrentCompletionRate(GameData data) {
        if (float.IsFinite(data.CompletionRate)
            && data.CompletionRate >= 0
            && data.CompletionRate <= 1
            && (data.CompletionRate > 0 || Math.Abs(data.LapDistance) < MinimumTrackLength)) {
            return ClampCompletionRate(data.CompletionRate);
        }

        if (!float.IsFinite(data.LapDistance)
            || !float.IsFinite(data.TrackLength)
            || data.TrackLength < MinimumTrackLength) {
            return 0;
        }

        return ClampCompletionRate(data.LapDistance / data.TrackLength);
    }

    public static float GetReferenceTrackLength(Replay replay, ReplayTimelineLookup timeline) {
        if (replay != null && float.IsFinite(replay.track_length) && replay.track_length >= MinimumTrackLength) {
            return replay.track_length;
        }

        return timeline?.MaximumDistance >= MinimumTrackLength
            ? timeline.MaximumDistance
            : 0;
    }

    public static float MapCurrentDistanceToReferenceDistance(
        float currentDistance,
        float currentTrackLength,
        float referenceTrackLength) {
        if (!float.IsFinite(currentDistance)
            || !float.IsFinite(currentTrackLength)
            || !float.IsFinite(referenceTrackLength)
            || currentTrackLength < MinimumTrackLength
            || referenceTrackLength < MinimumTrackLength) {
            return float.IsFinite(currentDistance) ? currentDistance : 0;
        }

        return ClampCompletionRate(currentDistance / currentTrackLength) * referenceTrackLength;
    }

    public static float MapReferenceDistanceToCurrentDistance(
        float referenceDistance,
        float currentTrackLength,
        float referenceTrackLength) {
        if (!float.IsFinite(referenceDistance)
            || !float.IsFinite(currentTrackLength)
            || !float.IsFinite(referenceTrackLength)
            || currentTrackLength < MinimumTrackLength
            || referenceTrackLength < MinimumTrackLength) {
            return float.IsFinite(referenceDistance) ? referenceDistance : 0;
        }

        return ClampCompletionRate(referenceDistance / referenceTrackLength) * currentTrackLength;
    }

    private static float ClampCompletionRate(float value) {
        return float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    }
}

[DapperAot]
public class ReplayManager {
    private static readonly NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    private const string ReplayMetadataVersionKey = "replay_metadata_version";
    private const string ReplayMetadataVersion = "1";
    private static ReplayManager instance;
    private static readonly object lockObject = new object();
    private readonly SemaphoreSlim _databaseWriteSemaphore = new(1, 1);
    private readonly object _pendingSavesLock = new();
    private readonly List<Task> _pendingSaves = new();
    private string _databasePathOverride = "";

    public static ReplayManager Instance {
        get {
            if (instance == null) {
                lock (lockObject) {
                    if (instance == null) {
                        instance = new ReplayManager();
                    }
                }
            }
            return instance;
        }
    }

    private ReplayManager() {
    }

    public void Init(Action<string>? progressReporter = null) {
        InitializeDatabase(progressReporter);
    }

    public void Init(string databasePath, Action<string>? progressReporter = null) {
        if (!string.IsNullOrWhiteSpace(databasePath)) {
            _databasePathOverride = databasePath;
        }

        InitializeDatabase(progressReporter);
    }

    private void InitializeDatabase(Action<string>? progressReporter) {
        var stopwatch = Stopwatch.StartNew();
        ReportInitializationProgress(progressReporter, "Replay manager: initializing replay database.");
        var initialization = initDB();
        var metadataMessage = initialization.MetadataWasRefreshed
            ? $"Checked {initialization.Metadata.ReplayCount} replay(s); refreshed {initialization.Metadata.UpdatedReplayCount}."
            : "Replay metadata already current.";
        ReportInitializationProgress(progressReporter, $"Replay manager: database ready after {stopwatch.ElapsedMilliseconds} ms. {metadataMessage}");
    }

    public async Task ImportLegacyReplaysAsync(IEnumerable<IGame> games, Action<string>? progressReporter = null) {
        await ImportLegacyReplaysAsync(games, GetLegacyReplayDatabasePath, progressReporter);
    }

    internal async Task ImportLegacyReplaysAsync(
        IEnumerable<IGame> games,
        Func<IGame, string> legacyReplayPathResolver,
        Action<string>? progressReporter = null) {
        var stopwatch = Stopwatch.StartNew();
        var gameList = games?.Where(g => g != null).ToList() ?? new List<IGame>();
        if (gameList.Count == 0) {
            ReportInitializationProgress(progressReporter, "Replay manager: no games available for legacy replay import.");
            return;
        }

        var legacyDatabases = gameList
            .Select(game => new
            {
                Game = game,
                Path = legacyReplayPathResolver(game)
            })
            .Select(candidate => TryCreateLegacyReplayDatabase(candidate.Game, candidate.Path))
            .Where(candidate => candidate != null)
            .Select(candidate => candidate!)
            .ToList();

        if (legacyDatabases.Count == 0) {
            ReportInitializationProgress(progressReporter, "Replay manager: scanning 0 legacy replay database(s).");
            ReportInitializationProgress(progressReporter, $"Replay manager: no legacy replay import needed after {stopwatch.ElapsedMilliseconds} ms.");
            return;
        }

        await _databaseWriteSemaphore.WaitAsync();
        try {
            using var connection = new SqliteConnection(getConnectionString());
            await connection.OpenAsync();
            var databasesToScan = new List<LegacyReplayDatabase>();
            var skippedDatabaseCount = 0;
            foreach (var legacyDatabase in legacyDatabases) {
                if (await IsLegacyReplayDatabaseUnchangedAsync(connection, legacyDatabase)) {
                    skippedDatabaseCount++;
                    _logger.Info("Replay manager: skipped unchanged legacy replay database for {0}.", legacyDatabase.Game.Name);
                    continue;
                }

                databasesToScan.Add(legacyDatabase);
            }

            ReportInitializationProgress(
                progressReporter,
                $"Replay manager: checking {legacyDatabases.Count} legacy replay database(s); scanning {databasesToScan.Count}, skipped {skippedDatabaseCount} unchanged.");

            var pending = new List<LegacyReplayImport>();
            var pendingSourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pendingAvailableFingerprints = new HashSet<string>(StringComparer.Ordinal);
            var scannedReplayCount = 0;
            var duplicateReplayCount = 0;
            var alreadyImportedCount = 0;
            for (var databaseIndex = 0; databaseIndex < databasesToScan.Count; databaseIndex++) {
                var legacyDatabase = databasesToScan[databaseIndex];
                ReportInitializationProgress(
                    progressReporter,
                    $"Replay manager: scanning legacy replays for {legacyDatabase.Game.Name} ({databaseIndex + 1}/{databasesToScan.Count}).");

                var scanStopwatch = Stopwatch.StartNew();
                var imports = await ReadLegacyReplayDatabaseAsync(legacyDatabase.Game.Name, legacyDatabase.SourceFile);
                scannedReplayCount += imports.Count;
                _logger.Info(
                    "Replay manager: scanned {0} legacy replay(s) for {1} in {2} ms.",
                    imports.Count,
                    legacyDatabase.Game.Name,
                    scanStopwatch.ElapsedMilliseconds);
                foreach (var import in imports) {
                    if (!pendingSourceKeys.Add(GetImportSourceKey(import))) {
                        duplicateReplayCount++;
                        continue;
                    }

                    if (import.Replay.available && !pendingAvailableFingerprints.Add(import.Fingerprint)) {
                        duplicateReplayCount++;
                        continue;
                    }

                    if (await IsReplayAlreadyImportedAsync(connection, import)) {
                        alreadyImportedCount++;
                        continue;
                    }

                    pending.Add(import);
                }
            }

            ReportInitializationProgress(
                progressReporter,
                $"Replay manager: legacy scan completed. Checked {legacyDatabases.Count} database(s); found {scannedReplayCount} replay(s); {alreadyImportedCount} already imported, {duplicateReplayCount} duplicate, {pending.Count} pending.");

            if (pending.Count == 0) {
                await SaveLegacyReplayDatabaseStatesAsync(connection, databasesToScan);
                ReportInitializationProgress(progressReporter, $"Replay manager: no legacy replay import needed after {stopwatch.ElapsedMilliseconds} ms.");
                return;
            }

            CreateDatabaseBackup();
            ReportInitializationProgress(progressReporter, $"Replay manager: importing {pending.Count} legacy replay(s).");
            for (var importIndex = 0; importIndex < pending.Count; importIndex++) {
                var import = pending[importIndex];
                await SaveReplayCoreAsync(connection, import.GameName, import.Replay, import.DetailsPerTime, import.DetailsPerCheckpoint, false, import);
                if ((importIndex + 1) % 25 == 0 || importIndex + 1 == pending.Count) {
                    ReportInitializationProgress(progressReporter, $"Replay manager: imported {importIndex + 1}/{pending.Count} legacy replay(s).");
                }
            }

            await SaveLegacyReplayDatabaseStatesAsync(connection, databasesToScan);
            ReportInitializationProgress(progressReporter, $"Replay manager: legacy replay import completed in {stopwatch.ElapsedMilliseconds} ms.");
        } finally {
            _databaseWriteSemaphore.Release();
        }
    }

    public Task saveReplay(IGame game, Replay replay, List<ReplayDetailsPerTime> detailsPerTime, List<ReplayDetailsPerCheckpoint> detailsPerCheckpoint) {
        return SaveReplayAsync(game, replay, detailsPerTime, detailsPerCheckpoint);
    }

    public Task SaveReplayAsync(IGame game, Replay replay, IEnumerable<ReplayDetailsPerTime> detailsPerTime, IEnumerable<ReplayDetailsPerCheckpoint> detailsPerCheckpoint) {
        var snapshot = CreateSaveSnapshot(game.Name, replay, detailsPerTime, detailsPerCheckpoint);
        var task = SaveReplaySnapshotAndUpdateOriginalAsync(snapshot, replay);
        TrackPendingSave(task);
        return task;
    }

    public async Task FlushPendingSavesAsync() {
        while (true) {
            Task[] pending;
            lock (_pendingSavesLock) {
                pending = _pendingSaves.Where(t => !t.IsCompleted).ToArray();
            }

            if (pending.Length == 0) {
                return;
            }

            await Task.WhenAll(pending);
        }
    }

    public async Task<List<Replay>> getReplays(IGame game) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        var sql = await BuildReplaySelectSqlAsync(connection, "WHERE game = @game ORDER BY date DESC, id DESC");
        return (await connection.QueryAsync<Replay>(
            sql,
            new { game = game.Name })).AsList();
    }

    public async Task<Replay> getReplay(int id) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        var sql = await BuildReplaySelectSqlAsync(connection, "WHERE id = @id");
        return await connection.QueryFirstOrDefaultAsync<Replay>(sql, new { id });
    }

    public async Task<List<ReplayDetailsPerTime>> getReplayDetailsPerTime(int id) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        return (await connection.QueryAsync<ReplayDetailsPerTime>(@"SELECT *
            FROM replay_details_per_time
            WHERE id = @id
            ORDER BY CASE WHEN timestamp > 0 THEN timestamp ELSE CAST(time * 10000000 AS INTEGER) END ASC, time ASC, rowid ASC", new { id })).AsList();
    }

    public async Task<List<ReplayDetailsPerCheckpoint>> getReplayDetailsPerCheckpoint(int id) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        return (await connection.QueryAsync<ReplayDetailsPerCheckpoint>(
            "SELECT * FROM replay_details_per_checkpoint WHERE id = @id ORDER BY checkpoint ASC",
            new { id })).AsList();
    }

    public async Task deleteReplay(int id) {
        await _databaseWriteSemaphore.WaitAsync();
        try {
            using var connection = new SqliteConnection(getConnectionString());
            await connection.OpenAsync();
            var replaySql = await BuildReplaySelectSqlAsync(connection, "WHERE id = @id");
            var replay = await connection.QueryFirstOrDefaultAsync<Replay>(replaySql, new { id });
            await DeleteReplayRowsAsync(connection, id);
            if (replay != null) await DeleteUnreferencedVideoAsync(connection, replay.video_path);
        } finally {
            _databaseWriteSemaphore.Release();
        }
    }

    // Legacy rows can have telemetry and a default finish_time of zero. Keep them
    // available for playback without using them as the reference for a personal best.
    private const string BestFinish = " AND retired = 0 AND available = 1 AND finish_time > 0 ORDER BY finish_time ASC LIMIT 1";

    public async Task<Replay> getBestReplayByTrackAndCarClass(IGame game, string track, string car_class) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        var sql = await BuildReplaySelectSqlAsync(connection, "WHERE game = @game AND track = @track AND car_class = @car_class" + BestFinish);
        return await connection.QueryFirstOrDefaultAsync<Replay>(
            sql,
            new { game = game.Name, track, car_class });
    }

    public async Task<Replay> getBestReplayByTrack(IGame game, string track) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        var sql = await BuildReplaySelectSqlAsync(connection, "WHERE game = @game AND track = @track" + BestFinish);
        return await connection.QueryFirstOrDefaultAsync<Replay>(
            sql,
            new { game = game.Name, track });
    }

    public async Task<Replay> getBestReplayByTrackAndCarName(IGame game, string track, string car_name) {
        using var connection = new SqliteConnection(getConnectionString());
        await connection.OpenAsync();
        var sql = await BuildReplaySelectSqlAsync(connection, "WHERE game = @game AND track = @track AND car = @car_name" + BestFinish);
        return await connection.QueryFirstOrDefaultAsync<Replay>(
            sql,
            new { game = game.Name, track, car_name });
    }

    public async Task<Replay> GetBestReplay(IGame game, string track, string car_class, string car_name) {
        if (Config.Instance.ReplayPreferredFilter == 0) {
            return await getBestReplayByTrack(game, track);
        } else if (Config.Instance.ReplayPreferredFilter == 1) {
            return await getBestReplayByTrackAndCarClass(game, track, car_class);
        } else {
            return await getBestReplayByTrackAndCarName(game, track, car_name);
        }
    }

    public Task LockReplay(int id) {
        return LockReplayAsync(id);
    }

    public Task UnlockReplay(int id) {
        return UnlockReplayAsync(id);
    }

    public Task LockReplayAsync(int id) {
        return SetReplayLockedAsync(id, true);
    }

    public Task UnlockReplayAsync(int id) {
        return SetReplayLockedAsync(id, false);
    }

    public async Task SetReplayLockedAsync(int id, bool locked) {
        await _databaseWriteSemaphore.WaitAsync();
        try {
            using var connection = new SqliteConnection(getConnectionString());
            await connection.OpenAsync();
            await connection.ExecuteAsync("UPDATE replay SET locked = @locked WHERE id = @id", new { id, locked = locked ? 1 : 0 });
        } finally {
            _databaseWriteSemaphore.Release();
        }
    }

    public async Task ExportReplay(IGame game, Replay replay, string dirPath) {
        var folder = await ExportStageDetails(game, replay, dirPath);
        if (!string.IsNullOrEmpty(replay.video_path) && File.Exists(replay.video_path)) {
            var videoPath = Path.Combine(folder, $"{replay.video_begin_timestamp}{Path.GetExtension(replay.video_path)}");
            await Task.Run(() => File.Copy(replay.video_path, videoPath, overwrite: true));
            _logger.Info($"video exported: {videoPath}");
        }
    }

    public async Task ExportReplayWithAudio(IGame game, Replay replay, string dirPath) {
        EnsureReplayAvailable(replay);
        if (!File.Exists(replay.video_path))
            throw new FileNotFoundException("The video for this replay is missing.", replay.video_path);

        var folder = await ExportStageDetails(game, replay, dirPath);
        var videoPath = Path.Combine(folder, $"{replay.video_begin_timestamp}{Path.GetExtension(replay.video_path)}");
        var audioPath = Path.ChangeExtension(videoPath, ".wav");
        await FFMpegArguments
            .FromFileInput(replay.video_path)
            .OutputToFile(audioPath, overwrite: true, options => options
                .DisableChannel(Channel.Video)
                .WithAudioCodec("pcm_s16le")
                .WithAudioBitrate(16)
                .WithAudioSamplingRate(48000)
                .WithCustomArgument("-ac 1"))
            .ProcessAsynchronously();
        _logger.Info($"audio exported: {audioPath}");
    }

    public static ReplayDetailsPerTime getReplayDetailsPerTimeWithTimeStamp(List<ReplayDetailsPerTime> details, Int64 timestamp) {
        return ReplayTimelineLookup.From(details).GetByTimestamp(timestamp);
    }

    public static Int64 getTimeStampWithDistance(List<ReplayDetailsPerTime> details, float distance) {
        return ReplayTimelineLookup.From(details).GetTimestampByDistance(distance);
    }

    public static float getTimeByDistance(List<ReplayDetailsPerTime> details, float distance) {
        return ReplayTimelineLookup.From(details).GetTimeByDistance(distance);
    }

    public static float getDistanceByTime(List<ReplayDetailsPerTime> details, float time) {
        return ReplayTimelineLookup.From(details).GetDistanceByTime(time);
    }

    private void createDataBase(SqliteCommand cmd, string tableName, string tableSql, List<string> columnsSql) {
        cmd.CommandText = tableSql;
        cmd.ExecuteNonQuery();
        var existingColumns = getColumnNames(cmd, tableName);
        foreach (var columnSql in columnsSql) {
            var columnName = getAlterTableColumnName(columnSql);
            if (string.IsNullOrEmpty(columnName) || existingColumns.Contains(columnName)) {
                continue;
            }

            cmd.CommandText = columnSql;
            cmd.ExecuteNonQuery();
            existingColumns.Add(columnName);
        }
    }

    private ReplayDatabaseInitializationResult initDB() {
        var databaseDirectory = Path.GetDirectoryName(getDatabasePath());
        if (!string.IsNullOrEmpty(databaseDirectory)) {
            Directory.CreateDirectory(databaseDirectory);
        }

        using var connection = new SqliteConnection(getConnectionString());
        connection.Open();
        using var command = connection.CreateCommand();
        createDataBase(command, "replay", Replay.CREATION_SQL, Replay.CREATION_ADDITIONAL_COLUMNS_SQL);
        createDataBase(command, "replay_details_per_time", ReplayDetailsPerTime.CREATION_SQL, ReplayDetailsPerTime.CREATION_ADDITIONAL_COLUMNS_SQL);
        createDataBase(command, "replay_details_per_checkpoint", ReplayDetailsPerCheckpoint.CREATION_SQL, ReplayDetailsPerCheckpoint.CREATION_ADDITIONAL_COLUMNS_SQL);
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS replay_import_ledger (
                fingerprint TEXT NOT NULL,
                source_file TEXT NOT NULL,
                source_game TEXT NOT NULL,
                source_replay_id INTEGER NOT NULL,
                imported_replay_id INTEGER NOT NULL,
                imported_at TEXT NOT NULL
            );";
        command.ExecuteNonQuery();
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS replay_import_source (
                source_file TEXT NOT NULL,
                source_game TEXT NOT NULL,
                source_size INTEGER NOT NULL,
                source_last_write_ticks INTEGER NOT NULL,
                source_wal_size INTEGER NOT NULL,
                source_wal_last_write_ticks INTEGER NOT NULL,
                scanned_at TEXT NOT NULL,
                PRIMARY KEY (source_file, source_game)
            );";
        command.ExecuteNonQuery();
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS replay_manager_state (
                state_key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );";
        command.ExecuteNonQuery();
        foreach (var sql in new[] {
            "CREATE INDEX IF NOT EXISTS idx_replay_game_track_available ON replay(game, track, available, retired, finish_time);",
            "CREATE INDEX IF NOT EXISTS idx_replay_game_track_car_available ON replay(game, track, car, available, retired, finish_time);",
            "CREATE INDEX IF NOT EXISTS idx_replay_game_track_carclass_available ON replay(game, track, car_class, available, retired, finish_time);",
            "CREATE INDEX IF NOT EXISTS idx_replay_fingerprint ON replay(fingerprint);",
            "CREATE INDEX IF NOT EXISTS idx_replay_details_time_id_time ON replay_details_per_time(id, time);",
            "CREATE INDEX IF NOT EXISTS idx_replay_details_time_id_timestamp ON replay_details_per_time(id, timestamp);",
            "CREATE INDEX IF NOT EXISTS idx_replay_details_checkpoint_id_checkpoint ON replay_details_per_checkpoint(id, checkpoint);",
            "CREATE INDEX IF NOT EXISTS idx_replay_import_ledger_fingerprint ON replay_import_ledger(fingerprint);",
            "CREATE UNIQUE INDEX IF NOT EXISTS idx_replay_import_ledger_source ON replay_import_ledger(source_file, source_game, source_replay_id);"
        }) {
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        var metadataVersion = connection.ExecuteScalar<string>(
            "SELECT value FROM replay_manager_state WHERE state_key = @key",
            new { key = ReplayMetadataVersionKey });
        if (metadataVersion == ReplayMetadataVersion) {
            return new ReplayDatabaseInitializationResult(default, false);
        }

        var metadata = EnsureExistingReplayMetadataAsync(connection).GetAwaiter().GetResult();
        connection.Execute(
            @"INSERT INTO replay_manager_state (state_key, value)
              VALUES (@key, @value)
              ON CONFLICT(state_key) DO UPDATE SET value = excluded.value;",
            new { key = ReplayMetadataVersionKey, value = ReplayMetadataVersion });
        return new ReplayDatabaseInitializationResult(metadata, true);
    }

    private string getDatabasePath() {
        return string.IsNullOrWhiteSpace(_databasePathOverride)
            ? AppLevelVariables.Instance.GetPath(Constants.FILE_REPLAYS)
            : _databasePathOverride;
    }

    private string getConnectionString() {
        return new SqliteConnectionStringBuilder { DataSource = getDatabasePath() }.ToString();
    }

    private static string GetLegacyReplayDatabasePath(IGame game) {
        return AppLevelVariables.Instance.GetPath(Path.Combine(Constants.PATH_GAMES, $"{game.Name}{Constants.FILEEXT_REPLAYS}"));
    }

    private static LegacyReplayDatabase? TryCreateLegacyReplayDatabase(IGame game, string path) {
        var sourceFile = Path.GetFullPath(path);
        return TryGetLegacyReplaySourceState(sourceFile, out var sourceState)
            ? new LegacyReplayDatabase(game, sourceFile, sourceState)
            : null;
    }

    private static bool TryGetLegacyReplaySourceState(string sourceFile, out LegacyReplaySourceState sourceState) {
        sourceState = default;
        try {
            var databaseFile = new FileInfo(sourceFile);
            databaseFile.Refresh();
            if (!databaseFile.Exists) {
                return false;
            }

            var walFile = new FileInfo(sourceFile + "-wal");
            walFile.Refresh();
            sourceState = new LegacyReplaySourceState(
                databaseFile.Length,
                databaseFile.LastWriteTimeUtc.Ticks,
                walFile.Exists ? walFile.Length : 0,
                walFile.Exists ? walFile.LastWriteTimeUtc.Ticks : 0);
            return true;
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            _logger.Warn(ex, "Replay manager: could not read legacy replay database state for {0}.", sourceFile);
            return false;
        }
    }

    private static async Task<bool> IsLegacyReplayDatabaseUnchangedAsync(SqliteConnection connection, LegacyReplayDatabase database) {
        var state = database.SourceState;
        var count = await connection.ExecuteScalarAsync<long>(
            @"SELECT COUNT(1)
              FROM replay_import_source
              WHERE source_file = @sourceFile
                AND source_game = @sourceGame
                AND source_size = @sourceSize
                AND source_last_write_ticks = @sourceLastWriteTicks
                AND source_wal_size = @sourceWalSize
                AND source_wal_last_write_ticks = @sourceWalLastWriteTicks;",
            new {
                sourceFile = database.SourceFile,
                sourceGame = database.Game.Name,
                sourceSize = state.SourceSize,
                sourceLastWriteTicks = state.SourceLastWriteTicks,
                sourceWalSize = state.SourceWalSize,
                sourceWalLastWriteTicks = state.SourceWalLastWriteTicks
            });
        return count > 0;
    }

    private static async Task SaveLegacyReplayDatabaseStatesAsync(SqliteConnection connection, IEnumerable<LegacyReplayDatabase> databases) {
        foreach (var database in databases) {
            if (!TryGetLegacyReplaySourceState(database.SourceFile, out var currentState)
                || currentState != database.SourceState) {
                _logger.Warn("Replay manager: legacy replay database changed while it was being scanned; it will be scanned again next startup: {0}.", database.SourceFile);
                continue;
            }

            await connection.ExecuteAsync(
                @"INSERT INTO replay_import_source (
                      source_file, source_game, source_size, source_last_write_ticks,
                      source_wal_size, source_wal_last_write_ticks, scanned_at)
                  VALUES (
                      @sourceFile, @sourceGame, @sourceSize, @sourceLastWriteTicks,
                      @sourceWalSize, @sourceWalLastWriteTicks, @scannedAt)
                  ON CONFLICT(source_file, source_game) DO UPDATE SET
                      source_size = excluded.source_size,
                      source_last_write_ticks = excluded.source_last_write_ticks,
                      source_wal_size = excluded.source_wal_size,
                      source_wal_last_write_ticks = excluded.source_wal_last_write_ticks,
                      scanned_at = excluded.scanned_at;",
                new {
                    sourceFile = database.SourceFile,
                    sourceGame = database.Game.Name,
                    sourceSize = currentState.SourceSize,
                    sourceLastWriteTicks = currentState.SourceLastWriteTicks,
                    sourceWalSize = currentState.SourceWalSize,
                    sourceWalLastWriteTicks = currentState.SourceWalLastWriteTicks,
                    scannedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                });
        }
    }

    private async Task SaveReplaySnapshotAsync(ReplaySaveSnapshot snapshot) {
        _logger.Info($"Saving replay: {snapshot.Replay.track} {snapshot.Replay.car} {snapshot.Replay.car_class} {snapshot.Replay.finish_time} {snapshot.Replay.retired} {snapshot.Replay.checkpoints} {snapshot.Replay.date}");
        await _databaseWriteSemaphore.WaitAsync();
        try {
            using var connection = new SqliteConnection(getConnectionString());
            await connection.OpenAsync();
            await SaveReplayCoreAsync(connection, snapshot.GameName, snapshot.Replay, snapshot.DetailsPerTime, snapshot.DetailsPerCheckpoint, true, null);
        } finally {
            _databaseWriteSemaphore.Release();
        }
        _logger.Info($"Replay saved: {snapshot.Replay.id}");
    }

    private async Task SaveReplaySnapshotAndUpdateOriginalAsync(ReplaySaveSnapshot snapshot, Replay originalReplay) {
        await SaveReplaySnapshotAsync(snapshot);
        if (originalReplay != null) {
            originalReplay.id = snapshot.Replay.id;
            originalReplay.available = snapshot.Replay.available;
            originalReplay.fingerprint = snapshot.Replay.fingerprint;
        }
    }

    private async Task SaveReplayCoreAsync(
        SqliteConnection connection,
        string gameName,
        Replay replay,
        List<ReplayDetailsPerTime> detailsPerTime,
        List<ReplayDetailsPerCheckpoint> detailsPerCheckpoint,
        bool enforceRetention,
        LegacyReplayImport importSource) {
        replay.date = replay.date == default ? DateTime.UtcNow : replay.date;
        replay.available = detailsPerTime.Count > 0;
        replay.fingerprint = ComputeReplayFingerprint(gameName, replay, detailsPerTime, detailsPerCheckpoint);
        var uniqueDetailsPerTime = NormalizeDetailsPerTime(detailsPerTime);
        var uniqueDetailsPerCheckpoint = NormalizeDetailsPerCheckpoint(detailsPerCheckpoint);

        var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        try {
            using (var command = connection.CreateCommand()) {
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT INTO replay (game, track, car, car_class, finish_time, track_length, retired, checkpoints, date, comment, video_path, locked, video_begin_timestamp, video_end_timestamp, available, fingerprint)
                    VALUES (@game, @track, @car, @car_class, @finish_time, @track_length, @retired, @checkpoints, @date, @comment, @video_path, @locked, @video_begin_timestamp, @video_end_timestamp, @available, @fingerprint);";
                command.Parameters.AddWithValue("@game", gameName);
                command.Parameters.AddWithValue("@track", replay.track ?? "");
                command.Parameters.AddWithValue("@car", replay.car ?? "");
                command.Parameters.AddWithValue("@car_class", replay.car_class ?? "");
                command.Parameters.AddWithValue("@finish_time", replay.finish_time);
                command.Parameters.AddWithValue("@track_length", replay.track_length);
                command.Parameters.AddWithValue("@retired", replay.retired ? 1 : 0);
                command.Parameters.AddWithValue("@locked", replay.locked ? 1 : 0);
                command.Parameters.AddWithValue("@checkpoints", replay.checkpoints);
                command.Parameters.AddWithValue("@date", replay.date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@comment", replay.comment ?? "");
                command.Parameters.AddWithValue("@video_path", replay.video_path ?? "");
                command.Parameters.AddWithValue("@video_begin_timestamp", replay.video_begin_timestamp);
                command.Parameters.AddWithValue("@video_end_timestamp", replay.video_end_timestamp);
                command.Parameters.AddWithValue("@available", replay.available ? 1 : 0);
                command.Parameters.AddWithValue("@fingerprint", replay.fingerprint);
                await command.ExecuteNonQueryAsync();

                command.Parameters.Clear();
                command.CommandText = "SELECT last_insert_rowid()";
                replay.id = Convert.ToInt32(await command.ExecuteScalarAsync());
            }

            foreach (var d in uniqueDetailsPerTime) {
                d.id = replay.id;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT INTO replay_details_per_time (id, time, distance, timestamp, completion_rate, speed, clutch, brake, throttle, handbrake, steering, gear, max_gears, rpm, max_rpm, pos_x, pos_y, pos_z, g_long, g_lat, brake_temp_rear_left, brake_temp_rear_right, brake_temp_front_left, brake_temp_front_right, suspension_rear_left, suspension_rear_right, suspension_front_left, suspension_front_right, suspension_speed_rear_left, suspension_speed_rear_right, suspension_speed_front_left, suspension_speed_front_right)
                    VALUES (@id, @time, @distance, @timestamp, @completion_rate, @speed, @clutch, @brake, @throttle, @handbrake, @steering, @gear, @max_gears, @rpm, @max_rpm, @pos_x, @pos_y, @pos_z, @g_long, @g_lat, @brake_temp_rear_left, @brake_temp_rear_right, @brake_temp_front_left, @brake_temp_front_right, @suspension_rear_left, @suspension_rear_right, @suspension_front_left, @suspension_front_right, @suspension_speed_rear_left, @suspension_speed_rear_right, @suspension_speed_front_left, @suspension_speed_front_right);";
                AddReplayDetailsPerTimeParameters(command, d);
                await command.ExecuteNonQueryAsync();
            }

            foreach (var d in uniqueDetailsPerCheckpoint) {
                d.id = replay.id;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT INTO replay_details_per_checkpoint (id, checkpoint, time, distance)
                    VALUES (@id, @checkpoint, @time, @distance);";
                command.Parameters.AddWithValue("@id", d.id);
                command.Parameters.AddWithValue("@checkpoint", d.checkpoint);
                command.Parameters.AddWithValue("@time", d.time);
                command.Parameters.AddWithValue("@distance", d.distance);
                await command.ExecuteNonQueryAsync();
            }

            if (importSource != null) {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"
                    INSERT OR IGNORE INTO replay_import_ledger (fingerprint, source_file, source_game, source_replay_id, imported_replay_id, imported_at)
                    VALUES (@fingerprint, @source_file, @source_game, @source_replay_id, @imported_replay_id, @imported_at);";
                command.Parameters.AddWithValue("@fingerprint", replay.fingerprint);
                command.Parameters.AddWithValue("@source_file", importSource.SourceFile);
                command.Parameters.AddWithValue("@source_game", importSource.GameName);
                command.Parameters.AddWithValue("@source_replay_id", importSource.SourceReplayId);
                command.Parameters.AddWithValue("@imported_replay_id", replay.id);
                command.Parameters.AddWithValue("@imported_at", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                await command.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        } catch {
            await transaction.RollbackAsync();
            throw;
        }

        // Locked records are outside the quota, including when saved already locked.
        if (enforceRetention && replay.available && !replay.locked) {
            await EnforceRetentionAsync(connection, gameName, replay);
        }
    }

    private static ReplaySaveSnapshot CreateSaveSnapshot(
        string gameName,
        Replay replay,
        IEnumerable<ReplayDetailsPerTime> detailsPerTime,
        IEnumerable<ReplayDetailsPerCheckpoint> detailsPerCheckpoint) {
        return new ReplaySaveSnapshot(
            gameName,
            CloneReplay(replay),
            detailsPerTime?.Select(ReplayDetailsPerTime.Clone).ToList() ?? new List<ReplayDetailsPerTime>(),
            detailsPerCheckpoint?.Select(CloneReplayDetailsPerCheckpoint).ToList() ?? new List<ReplayDetailsPerCheckpoint>());
    }

    private void TrackPendingSave(Task task) {
        lock (_pendingSavesLock) {
            _pendingSaves.Add(task);
        }

        _ = task.ContinueWith(t => {
            lock (_pendingSavesLock) {
                _pendingSaves.Remove(task);
            }

            if (t.Exception != null) {
                _logger.Error(t.Exception, "Replay save failed.");
            }
        }, TaskScheduler.Default);
    }

    private static HashSet<string> getColumnNames(SqliteCommand command, string tableName) {
        command.CommandText = $"PRAGMA table_info({tableName});";
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static string getAlterTableColumnName(string alterTableSql) {
        var marker = "ADD COLUMN";
        var index = alterTableSql.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) {
            return "";
        }

        var rest = alterTableSql[(index + marker.Length)..].Trim();
        return rest.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim('"', '\'', '`', '[', ']') ?? "";
    }

    private async Task<ReplayMetadataScanResult> EnsureExistingReplayMetadataAsync(SqliteConnection connection) {
        var replaySql = await BuildReplaySelectSqlAsync(connection, "");
        var replays = (await connection.QueryAsync<Replay>(replaySql)).AsList();
        var updatedReplayCount = 0;
        foreach (var replay in replays) {
            var detailsPerTime = (await connection.QueryAsync<ReplayDetailsPerTime>("SELECT * FROM replay_details_per_time WHERE id = @id", new { replay.id })).AsList();
            var detailsPerCheckpoint = (await connection.QueryAsync<ReplayDetailsPerCheckpoint>("SELECT * FROM replay_details_per_checkpoint WHERE id = @id", new { replay.id })).AsList();
            var available = detailsPerTime.Count > 0;
            var gameName = await connection.ExecuteScalarAsync<string>("SELECT game FROM replay WHERE id = @id", new { replay.id }) ?? "";
            var fingerprint = ComputeReplayFingerprint(gameName, replay, detailsPerTime, detailsPerCheckpoint);
            if (replay.available != available || replay.fingerprint != fingerprint) {
                await connection.ExecuteAsync(
                    "UPDATE replay SET available = @available, fingerprint = @fingerprint WHERE id = @id",
                    new { id = replay.id, available = available ? 1 : 0, fingerprint });
                updatedReplayCount++;
            }
        }

        return new ReplayMetadataScanResult(replays.Count, updatedReplayCount);
    }

    private async Task EnforceRetentionAsync(SqliteConnection connection, string gameName, Replay replay) {
        var limit = Math.Max(1, Config.Instance.ReplayStoredCountLimit);
        var replaySql = await BuildReplaySelectSqlAsync(connection, @"
            WHERE game = @game AND track = @track AND car = @car AND locked = 0 AND available = 1 AND id <> @id
            ORDER BY finish_time ASC, id DESC");
        var candidates = (await connection.QueryAsync<Replay>(replaySql,
            new { game = gameName, track = replay.track, car = replay.car, id = replay.id })).AsList();
        var deleteList = candidates
            .Skip(Math.Max(0, limit - 1))
            .ToList();

        foreach (var r in deleteList) {
            _logger.Info($"Deleting replay due to retention: {r.id} with finish time: {r.finish_time}");
            await DeleteReplayRowsAsync(connection, r.id);
            await DeleteUnreferencedVideoAsync(connection, r.video_path);
        }
    }

    // Called under the database write semaphore after removing the replay.
    // Other stages, including locked and imported replays, may share the video.
    private static async Task DeleteUnreferencedVideoAsync(SqliteConnection connection, string path) {
        if (!Config.Instance.ReplayDeleteRelatedVideo || !File.Exists(path)) return;
        try {
            var fullPath = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var references = await connection.QueryAsync<string>(
                "SELECT DISTINCT video_path FROM replay WHERE video_path IS NOT NULL AND video_path <> ''");
            foreach (var other in references) {
                if (string.IsNullOrWhiteSpace(other)) continue;
                if (Path.GetFullPath(other).Equals(fullPath, comparison)) return;
            }
            await Task.Run(() => File.Delete(fullPath));
            _logger.Info($"Video deleted: {fullPath}");
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            // The replay change has already committed. A locked file must not
            // turn a successful save into a failure or abort the retention pass.
            _logger.Warn(error, "Could not safely remove replay video {0}.", path);
        }
    }

    private static async Task DeleteReplayRowsAsync(SqliteConnection connection, int id) {
        var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        try {
            await connection.ExecuteAsync("DELETE FROM replay WHERE id = @id", new { id }, transaction);
            await connection.ExecuteAsync("DELETE FROM replay_details_per_time WHERE id = @id", new { id }, transaction);
            await connection.ExecuteAsync("DELETE FROM replay_details_per_checkpoint WHERE id = @id", new { id }, transaction);
            await transaction.CommitAsync();
            _logger.Info($"Replay deleted: {id}");
        } catch {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private static List<ReplayDetailsPerTime> NormalizeDetailsPerTime(IEnumerable<ReplayDetailsPerTime> details) {
        return details
            .Where(d => d != null)
            .Select(ReplayDetailsPerTime.Clone)
            .OrderBy(d => d.timestamp > 0 ? d.timestamp : (long)(d.time * 10000000))
            .ThenBy(d => d.time)
            .ToList();
    }

    private static List<ReplayDetailsPerCheckpoint> NormalizeDetailsPerCheckpoint(IEnumerable<ReplayDetailsPerCheckpoint> details) {
        return details
            .Where(d => d != null)
            .GroupBy(d => d.checkpoint)
            .Select(g => CloneReplayDetailsPerCheckpoint(g.First()))
            .OrderBy(d => d.checkpoint)
            .ToList();
    }

    private static void AddReplayDetailsPerTimeParameters(SqliteCommand command, ReplayDetailsPerTime d) {
        command.Parameters.AddWithValue("@id", d.id);
        command.Parameters.AddWithValue("@time", d.time);
        command.Parameters.AddWithValue("@distance", d.distance);
        command.Parameters.AddWithValue("@timestamp", d.timestamp);
        command.Parameters.AddWithValue("@completion_rate", d.completion_rate);
        command.Parameters.AddWithValue("@speed", d.speed);
        command.Parameters.AddWithValue("@clutch", d.clutch);
        command.Parameters.AddWithValue("@brake", d.brake);
        command.Parameters.AddWithValue("@throttle", d.throttle);
        command.Parameters.AddWithValue("@handbrake", d.handbrake);
        command.Parameters.AddWithValue("@steering", d.steering);
        command.Parameters.AddWithValue("@gear", d.gear);
        command.Parameters.AddWithValue("@max_gears", d.max_gears);
        command.Parameters.AddWithValue("@rpm", d.rpm);
        command.Parameters.AddWithValue("@max_rpm", d.max_rpm);
        command.Parameters.AddWithValue("@pos_x", d.pos_x);
        command.Parameters.AddWithValue("@pos_y", d.pos_y);
        command.Parameters.AddWithValue("@pos_z", d.pos_z);
        command.Parameters.AddWithValue("@g_long", d.g_long);
        command.Parameters.AddWithValue("@g_lat", d.g_lat);
        command.Parameters.AddWithValue("@brake_temp_rear_left", d.brake_temp_rear_left);
        command.Parameters.AddWithValue("@brake_temp_rear_right", d.brake_temp_rear_right);
        command.Parameters.AddWithValue("@brake_temp_front_left", d.brake_temp_front_left);
        command.Parameters.AddWithValue("@brake_temp_front_right", d.brake_temp_front_right);
        command.Parameters.AddWithValue("@suspension_rear_left", d.suspension_rear_left);
        command.Parameters.AddWithValue("@suspension_rear_right", d.suspension_rear_right);
        command.Parameters.AddWithValue("@suspension_front_left", d.suspension_front_left);
        command.Parameters.AddWithValue("@suspension_front_right", d.suspension_front_right);
        command.Parameters.AddWithValue("@suspension_speed_rear_left", d.suspension_speed_rear_left);
        command.Parameters.AddWithValue("@suspension_speed_rear_right", d.suspension_speed_rear_right);
        command.Parameters.AddWithValue("@suspension_speed_front_left", d.suspension_speed_front_left);
        command.Parameters.AddWithValue("@suspension_speed_front_right", d.suspension_speed_front_right);
    }

    private async Task<bool> IsReplayAlreadyImportedAsync(SqliteConnection connection, LegacyReplayImport import) {
        var ledgerSql = import.Replay.available
            ? "SELECT COUNT(1) FROM replay_import_ledger WHERE fingerprint = @fingerprint OR (source_file = @source_file AND source_game = @source_game AND source_replay_id = @source_replay_id)"
            : "SELECT COUNT(1) FROM replay_import_ledger WHERE source_file = @source_file AND source_game = @source_game AND source_replay_id = @source_replay_id";
        var ledgerCount = await connection.ExecuteScalarAsync<long>(
            ledgerSql,
            new { fingerprint = import.Fingerprint, source_file = import.SourceFile, source_game = import.GameName, source_replay_id = import.SourceReplayId });
        if (ledgerCount > 0) {
            return true;
        }

        if (!import.Replay.available) {
            return false;
        }

        var replayCount = await connection.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM replay WHERE fingerprint = @fingerprint",
            new { fingerprint = import.Fingerprint });
        return replayCount > 0;
    }

    private static async Task<List<LegacyReplayImport>> ReadLegacyReplayDatabaseAsync(string gameName, string legacyPath) {
        var imports = new List<LegacyReplayImport>();
        var connectionString = new SqliteConnectionStringBuilder {
            DataSource = legacyPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        if (!await TableExistsAsync(connection, "replay")) {
            return imports;
        }

        var replaySql = await BuildReplaySelectSqlAsync(connection, "");
        var replays = (await connection.QueryAsync<Replay>(replaySql)).AsList();
        var detailsPerTime = await TableExistsAsync(connection, "replay_details_per_time")
            ? (await connection.QueryAsync<ReplayDetailsPerTime>("SELECT * FROM replay_details_per_time")).AsList()
            : new List<ReplayDetailsPerTime>();
        var detailsPerCheckpoint = await TableExistsAsync(connection, "replay_details_per_checkpoint")
            ? (await connection.QueryAsync<ReplayDetailsPerCheckpoint>("SELECT * FROM replay_details_per_checkpoint")).AsList()
            : new List<ReplayDetailsPerCheckpoint>();

        var detailsByReplay = detailsPerTime.GroupBy(d => d.id).ToDictionary(g => g.Key, g => g.ToList());
        var checkpointsByReplay = detailsPerCheckpoint.GroupBy(d => d.id).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var replay in replays) {
            var sourceId = replay.id;
            var replayDetails = detailsByReplay.TryGetValue(sourceId, out var detailList) ? detailList : new List<ReplayDetailsPerTime>();
            var checkpointDetails = checkpointsByReplay.TryGetValue(sourceId, out var checkpointList) ? checkpointList : new List<ReplayDetailsPerCheckpoint>();
            var replaySnapshot = CloneReplay(replay);
            replaySnapshot.id = 0;
            replaySnapshot.available = replayDetails.Count > 0;
            replaySnapshot.fingerprint = ComputeReplayFingerprint(gameName, replaySnapshot, replayDetails, checkpointDetails);
            imports.Add(new LegacyReplayImport(
                gameName,
                legacyPath,
                sourceId,
                replaySnapshot.fingerprint,
                replaySnapshot,
                replayDetails.Select(ReplayDetailsPerTime.Clone).ToList(),
                checkpointDetails.Select(CloneReplayDetailsPerCheckpoint).ToList()));
        }

        return imports;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string tableName) {
        var result = await connection.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = @tableName",
            new { tableName });
        return result > 0;
    }

    private static async Task<string> BuildReplaySelectSqlAsync(SqliteConnection connection, string suffix) {
        var columns = await GetTableColumnsAsync(connection, "replay");
        string column(string name, string fallback) => columns.Contains(name) ? name : fallback;

        var dateColumn = column("date", "''");
        var dateExpression = $"CASE WHEN {dateColumn} IS NULL OR {dateColumn} = '' THEN '1970-01-01 00:00:00' ELSE {dateColumn} END";

        return $@"SELECT
            {column("id", "0")} AS id,
            {column("track", "''")} AS track,
            {column("car", "''")} AS car,
            {column("car_class", "''")} AS car_class,
            {column("finish_time", "0")} AS finish_time,
            {column("track_length", "0")} AS track_length,
            {column("retired", "0")} AS retired,
            {column("locked", "0")} AS locked,
            {column("checkpoints", "0")} AS checkpoints,
            {column("comment", "''")} AS comment,
            {column("video_path", "''")} AS video_path,
            {column("video_begin_timestamp", "0")} AS video_begin_timestamp,
            {column("video_end_timestamp", "0")} AS video_end_timestamp,
            {dateExpression} AS date,
            {column("available", "1")} AS available,
            {column("fingerprint", "''")} AS fingerprint
            FROM replay {suffix}";
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(SqliteConnection connection, string tableName) {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName});";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private void CreateDatabaseBackup() {
        var dbPath = getDatabasePath();
        if (!File.Exists(dbPath)) {
            return;
        }

        var backupDirectory = AppLevelVariables.Instance.GetPath(Path.Combine("backups", "replays"));
        Directory.CreateDirectory(backupDirectory);
        var backupPath = Path.Combine(backupDirectory, $"replays-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.zdb");
        using var source = new SqliteConnection(getConnectionString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath }.ToString());
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
        _logger.Info("Replay database backup created: {0}", backupPath);
    }

    private async Task<string> ExportStageDetails(IGame game, Replay replay, string dirPath) {
        EnsureReplayAvailable(replay);
        var folderName = string.Join("_", new[] {
            SanitizePathSegment(game.Name),
            replay.id.ToString(CultureInfo.InvariantCulture),
            SanitizePathSegment(replay.track),
            SanitizePathSegment(replay.car),
            SanitizePathSegment(replay.car_class),
            replay.finish_time.ToString(CultureInfo.InvariantCulture)
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var folder = Path.Combine(dirPath, folderName);
        _logger.Info($"Exporting replay to: {folder}");
        Directory.CreateDirectory(folder);
        var replayPath = Path.Combine(folder, "stage_details.csv");
        await File.WriteAllTextAsync(replayPath, await replay.ExportToCSVAsync(game), Encoding.UTF8);
        _logger.Info($"stage details exported: {replayPath}");
        return folder;
    }

    private static Replay CloneReplay(Replay replay) {
        return new Replay {
            id = replay.id,
            track = replay.track ?? "",
            car = replay.car ?? "",
            car_class = replay.car_class ?? "",
            finish_time = replay.finish_time,
            track_length = replay.track_length,
            retired = replay.retired,
            locked = replay.locked,
            checkpoints = replay.checkpoints,
            comment = replay.comment ?? "",
            video_path = replay.video_path ?? "",
            video_begin_timestamp = replay.video_begin_timestamp,
            video_end_timestamp = replay.video_end_timestamp,
            date = replay.date,
            available = replay.available,
            fingerprint = replay.fingerprint ?? ""
        };
    }

    private static ReplayDetailsPerCheckpoint CloneReplayDetailsPerCheckpoint(ReplayDetailsPerCheckpoint source) {
        return new ReplayDetailsPerCheckpoint {
            id = source.id,
            checkpoint = source.checkpoint,
            time = source.time,
            distance = source.distance
        };
    }

    private static string ComputeReplayFingerprint(
        string gameName,
        Replay replay,
        IEnumerable<ReplayDetailsPerTime> detailsPerTime,
        IEnumerable<ReplayDetailsPerCheckpoint> detailsPerCheckpoint) {
        var builder = new StringBuilder();
        AppendFingerprintPart(builder, gameName);
        AppendFingerprintPart(builder, replay.track);
        AppendFingerprintPart(builder, replay.car);
        AppendFingerprintPart(builder, replay.car_class);
        AppendFingerprintPart(builder, replay.finish_time.ToString("R", CultureInfo.InvariantCulture));
        AppendFingerprintPart(builder, replay.track_length.ToString("R", CultureInfo.InvariantCulture));
        AppendFingerprintPart(builder, replay.retired ? "1" : "0");
        AppendFingerprintPart(builder, replay.checkpoints.ToString(CultureInfo.InvariantCulture));
        foreach (var detail in NormalizeDetailsPerTime(detailsPerTime)) {
            AppendFingerprintPart(builder, detail.time.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.distance.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.timestamp.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.completion_rate.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.speed.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.throttle.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, detail.brake.ToString("R", CultureInfo.InvariantCulture));
        }

        foreach (var checkpoint in NormalizeDetailsPerCheckpoint(detailsPerCheckpoint)) {
            AppendFingerprintPart(builder, checkpoint.checkpoint.ToString(CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, checkpoint.time.ToString("R", CultureInfo.InvariantCulture));
            AppendFingerprintPart(builder, checkpoint.distance.ToString("R", CultureInfo.InvariantCulture));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendFingerprintPart(StringBuilder builder, string value) {
        builder.Append(value?.Replace("\\", "\\\\").Replace("|", "\\|") ?? "");
        builder.Append('|');
    }

    private static string GetImportSourceKey(LegacyReplayImport import) {
        return string.Join("\u001f", import.SourceFile, import.GameName, import.SourceReplayId.ToString(CultureInfo.InvariantCulture));
    }

    private static void ReportInitializationProgress(Action<string>? progressReporter, string message) {
        _logger.Info("{0}", message);
        progressReporter?.Invoke(message);
    }

    private static string SanitizePathSegment(string value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return "";
        }

        var invalid = Path.GetInvalidFileNameChars().Concat(AppLevelVariables.InvalidCharsForWindowsPath).Distinct().ToArray();
        var result = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return result.Length == 0 ? "_" : result;
    }

    private static void EnsureReplayAvailable(Replay replay) {
        if (replay == null) {
            throw new InvalidOperationException("Replay does not exist.");
        }

        if (!replay.available) {
            throw new InvalidOperationException("Replay data is incomplete and cannot be played or exported.");
        }
    }

    private sealed record ReplaySaveSnapshot(
        string GameName,
        Replay Replay,
        List<ReplayDetailsPerTime> DetailsPerTime,
        List<ReplayDetailsPerCheckpoint> DetailsPerCheckpoint);

    private readonly record struct ReplayMetadataScanResult(int ReplayCount, int UpdatedReplayCount);

    private readonly record struct ReplayDatabaseInitializationResult(
        ReplayMetadataScanResult Metadata,
        bool MetadataWasRefreshed);

    private readonly record struct LegacyReplaySourceState(
        long SourceSize,
        long SourceLastWriteTicks,
        long SourceWalSize,
        long SourceWalLastWriteTicks);

    private sealed record LegacyReplayDatabase(
        IGame Game,
        string SourceFile,
        LegacyReplaySourceState SourceState);

    private sealed record LegacyReplayImport(
        string GameName,
        string SourceFile,
        int SourceReplayId,
        string Fingerprint,
        Replay Replay,
        List<ReplayDetailsPerTime> DetailsPerTime,
        List<ReplayDetailsPerCheckpoint> DetailsPerCheckpoint);
}
