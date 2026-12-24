using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WpfGUI.ViewModels;

public enum ReplayAnalysisMetric
{
    Inputs,
    Speed,
    Engine,
    Gear,
    GForce,
    BrakeTemperatures,
    SuspensionTravel,
    SuspensionVelocity,
    Position
}

public sealed class ReplayAnalysisMetricOption
{
    public ReplayAnalysisMetricOption(ReplayAnalysisMetric metric, string label)
    {
        Metric = metric;
        Label = label;
    }

    public ReplayAnalysisMetric Metric { get; }
    public string Label { get; }
}

public partial class ReplayPlayingPageVM : ObservableObject, INavigationAware
{
    private static readonly NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly TimeProvider _clock;
    private readonly ReplayCatalogService _replayCatalog;
    private readonly Dictionary<ReplayAnalysisMetric, ReplayAnalysisPlotData> _analysisCache = new();

    private Replay? _replay;
    private ReplayTimelineLookup? _replayTimelineLookup;
    private ReplayTimelineLookup? _bestReplayTimelineLookup;
    private CancellationTokenSource? _analysisCancellation;
    private CancellationTokenSource? _overviewCancellation;
    private int _playbackGeneration;
    private long _lastTick;
    private long _videoOrigin;
    private bool _dragging;
    private bool _isApplyingReplayLocked;
    private bool _isResetting;
    private int _analysisGeneration;

    internal IGame? ReplayGame { get; set; }
    internal MediaElement? Player { get; set; }

    [ObservableProperty]
    private string _headerContent = string.Empty;

    [ObservableProperty]
    private int _replayId = -1;

    partial void OnReplayIdChanged(int value)
    {
        HeaderContent = $"Replay: {value}";
    }

    [ObservableProperty]
    private Uri? _videoPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SliderPosition))]
    private double _playPosition;

    public double SliderPosition
    {
        get => PlayPosition;
        set
        {
            if (_dragging) PlayPosition = value;
            else if (value != PlayPosition) SeekTo(value);
        }
    }

    partial void OnPlayPositionChanged(double value)
    {
        UpdatePlaybackTelemetry(value);
    }

    [ObservableProperty]
    private double _videoLength;

    [ObservableProperty]
    private double _volume = 1;

    [ObservableProperty]
    private double _playSpeed = 1;

    partial void OnPlaySpeedChanging(double value)
    {
        if (_timer.IsEnabled && !HasVideo) UpdatePosition();
    }

    partial void OnPlaySpeedChanged(double value)
    {
        if (HasVideo && Player != null) Player.SpeedRatio = value;
    }

    [ObservableProperty]
    private bool _isPaused = true;

    [ObservableProperty]
    private bool _hasVideo;

    [ObservableProperty]
    private string _track = string.Empty;

    [ObservableProperty]
    private string _car = string.Empty;

    [ObservableProperty]
    private string _carClass = string.Empty;

    [ObservableProperty]
    private float _finishTime;

    [ObservableProperty]
    private double _lapTime;

    [ObservableProperty]
    private float _lapDistance;

    [ObservableProperty]
    private float _gotoLapDistance;

    partial void OnGotoLapDistanceChanged(float value)
    {
        if (_isResetting || _replayTimelineLookup == null || !IsPaused || !float.IsFinite(value))
        {
            return;
        }

        SeekTo(_videoOrigin > 0
            ? (_replayTimelineLookup.GetTimestampByDistance(value) - _videoOrigin) / (double)TimeSpan.TicksPerSecond
            : _replayTimelineLookup.GetTimeByDistance(value) - TimeOrigin);
    }

    [ObservableProperty]
    private float _currentSpeed;

    [ObservableProperty]
    private float _currentGear;

    [ObservableProperty]
    private float _currentThrottlePercent;

    [ObservableProperty]
    private float _currentBrakePercent;

    [ObservableProperty]
    private IReadOnlyList<ReplayPlotPoint> _overviewThrottlePoints = Array.Empty<ReplayPlotPoint>();

    [ObservableProperty]
    private IReadOnlyList<ReplayPlotPoint> _overviewBrakePoints = Array.Empty<ReplayPlotPoint>();

    [ObservableProperty]
    private IReadOnlyList<ReplayPlotPoint> _overviewSpeedPoints = Array.Empty<ReplayPlotPoint>();

    [ObservableProperty]
    private float _overviewCursorDistance;

    [ObservableProperty]
    private float _overviewMaximumDistance;

    [ObservableProperty]
    private bool _replayLocked;

    partial void OnReplayLockedChanged(bool value)
    {
        if (_isApplyingReplayLocked || _replay == null)
        {
            return;
        }

        _ = SetReplayLockedFromUiAsync(value);
    }

    [ObservableProperty]
    private bool _hasBestReplay;

    [ObservableProperty]
    private bool _showBestReplayComparison;

    partial void OnShowBestReplayComparisonChanged(bool value)
    {
        if (SelectedViewIndex == 1)
        {
            _ = EnsureAnalysisChartAsync();
        }
    }

    [ObservableProperty]
    private int _selectedViewIndex = Config.Instance.ReplayShowDiagrams ? 1 : 0;

    partial void OnSelectedViewIndexChanged(int value)
    {
        if (_isResetting)
        {
            return;
        }

        var showAnalysis = value == 1;
        Config.Instance.ReplayShowDiagrams = showAnalysis;
        Config.Instance.SaveUserConfig();
        if (showAnalysis)
        {
            _ = EnsureAnalysisChartAsync();
        }
        else
        {
            ClearAnalysisChart();
        }
    }

    public ObservableCollection<ReplayAnalysisMetricOption> AnalysisMetrics { get; } = new();

    [ObservableProperty]
    private ReplayAnalysisMetricOption? _selectedAnalysisMetric;

    partial void OnSelectedAnalysisMetricChanged(ReplayAnalysisMetricOption? value)
    {
        if (value != null && SelectedViewIndex == 1)
        {
            _ = EnsureAnalysisChartAsync();
        }
    }

    [ObservableProperty]
    private IReadOnlyList<ReplayAnalysisSeries> _analysisSeries = Array.Empty<ReplayAnalysisSeries>();

    [ObservableProperty]
    private bool _analysisUsesInputScale;

    public ReplayPlayingPageVM(ReplayCatalogService replayCatalog) : this(replayCatalog, TimeProvider.System) { }

    internal ReplayPlayingPageVM(ReplayCatalogService replayCatalog, TimeProvider clock)
    {
        _clock = clock;
        _replayCatalog = replayCatalog;
        _timer.Interval = TimeSpan.FromMilliseconds(33);
        _timer.Tick += (_, _) => UpdatePosition();

        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.Inputs, I18NLoader.Instance["replay.analysisInputs"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.Speed, I18NLoader.Instance["replay.analysisSpeed"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.Engine, I18NLoader.Instance["replay.analysisEngine"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.Gear, I18NLoader.Instance["replay.analysisGear"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.GForce, I18NLoader.Instance["replay.analysisGForce"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.BrakeTemperatures, I18NLoader.Instance["replay.analysisBrakeTemperatures"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.SuspensionTravel, I18NLoader.Instance["replay.analysisSuspensionTravel"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.SuspensionVelocity, I18NLoader.Instance["replay.analysisSuspensionVelocity"]));
        AnalysisMetrics.Add(new ReplayAnalysisMetricOption(ReplayAnalysisMetric.Position, I18NLoader.Instance["replay.analysisPosition"]));
        SelectedAnalysisMetric = AnalysisMetrics.First();
    }

    public async Task OnNavigatedToAsync()
    {
        ResetPlaybackState();

        var generation = _playbackGeneration;
        var id = ReplayId;
        HeaderContent = $"Replay: {id}";
        var game = ReplayGame;
        var replay = await _replayCatalog.GetReplayAsync(id);
        if (generation != _playbackGeneration || replay?.available != true) return;

        var details = await _replayCatalog.GetDetailsPerTimeAsync(id);
        if (generation != _playbackGeneration || details.Count == 0) return;

        ReplayTimelineLookup? bestTimeline = null;
        if (game != null)
        {
            var best = await _replayCatalog.GetBestReplayAsync(game, replay.track, replay.car_class, replay.car);
            if (generation != _playbackGeneration) return;
            if (best?.available == true && best.id != replay.id)
            {
                var bestDetails = await _replayCatalog.GetDetailsPerTimeAsync(best.id);
                if (generation != _playbackGeneration) return;
                if (bestDetails.Count > 0) bestTimeline = ReplayTimelineLookup.From(bestDetails);
            }
        }

        _replay = replay;
        _replayTimelineLookup = ReplayTimelineLookup.From(details);
        _bestReplayTimelineLookup = bestTimeline;
        HasBestReplay = bestTimeline != null;
        Track = _replay.track;
        Car = _replay.car;
        CarClass = _replay.car_class;
        FinishTime = _replay.finish_time;
        HeaderContent = $"{Track} - {Car}";

        _isApplyingReplayLocked = true;
        ReplayLocked = _replay.locked;
        _isApplyingReplayLocked = false;

        await PrepareOverviewDataAsync();
        if (generation != _playbackGeneration) return;
        if (SelectedViewIndex == 1)
        {
            await EnsureAnalysisChartAsync();
            if (generation != _playbackGeneration) return;
        }

        if (Player != null && File.Exists(replay.video_path))
        {
            var first = details.FirstOrDefault(sample => sample.timestamp > 0);
            if (first != null)
                _videoOrigin = replay.video_begin_timestamp > 0 ? replay.video_begin_timestamp : first.timestamp;
            HasVideo = true;
            IsPaused = false;
            VideoPath = new Uri(Path.GetFullPath(replay.video_path));
            Player.SpeedRatio = PlaySpeed;
            Player.Play();
            UpdatePlaybackTelemetry(0);
        }
        else
        {
            StartTelemetry(0, true);
        }
    }

    public Task OnNavigatedFromAsync()
    {
        ResetPlaybackState();
        return Task.CompletedTask;
    }

    private async Task PrepareOverviewDataAsync()
    {
        if (_replayTimelineLookup == null)
        {
            return;
        }

        _overviewCancellation?.Cancel();
        _overviewCancellation?.Dispose();
        _overviewCancellation = new CancellationTokenSource();
        var cancellationToken = _overviewCancellation.Token;
        var details = _replayTimelineLookup.OrderedByDistance.ToList();
        var maximumDistance = Math.Max(_replay?.track_length ?? 0, details.LastOrDefault()?.distance ?? 0);

        ReplayOverviewData overview;
        try
        {
            overview = await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new ReplayOverviewData(
                    ReplayPlotSampler.DownsampleByDistance(details, detail => detail.throttle),
                    ReplayPlotSampler.DownsampleByDistance(details, detail => detail.brake),
                    ReplayPlotSampler.DownsampleByDistance(details, detail => detail.speed),
                    maximumDistance);
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        OverviewThrottlePoints = overview.Throttle;
        OverviewBrakePoints = overview.Brake;
        OverviewSpeedPoints = overview.Speed;
        OverviewMaximumDistance = overview.MaximumDistance;
    }

    // Only video sync uses wall time. Game pauses must not add dead time to a data-only replay.
    private double TimeOrigin => HasVideo ? 0 : _replayTimelineLookup!.OrderedByTime[0].time;

    private void StartTelemetry(double position, bool play)
    {
        if (HasVideo)
        {
            HasVideo = false;
            Player?.Close();
            VideoPath = null;
        }
        _videoOrigin = 0;
        VideoLength = Math.Max(0, _replayTimelineLookup!.MaximumTime - TimeOrigin);
        SeekTo(position);
        UpdatePlaybackTelemetry(PlayPosition);
        SetPlaying(play && PlayPosition < VideoLength);
    }

    internal void MediaFailed()
    {
        if (!HasVideo || _replayTimelineLookup == null) return;
        var firstTime = _replayTimelineLookup.OrderedByTime[0].time;
        StartTelemetry(PlayPosition == 0 ? 0 : LapTime - firstTime, !IsPaused);
    }

    internal void MediaOpened()
    {
        if (!HasVideo || Player == null) return;
        if (!Player.NaturalDuration.HasTimeSpan || Player.NaturalDuration.TimeSpan <= TimeSpan.Zero)
        {
            MediaFailed();
            return;
        }
        VideoLength = Player.NaturalDuration.TimeSpan.TotalSeconds;
        SetPlaying(!IsPaused);
    }

    internal void MediaEnded()
    {
        if (!HasVideo) return;
        SetPlaying(false);
        PlayPosition = VideoLength;
    }

    internal void UpdatePosition()
    {
        if (IsPaused || _dragging) return;
        if (HasVideo)
        {
            if (Player != null) PlayPosition = Player.Position.TotalSeconds;
            return;
        }

        var now = _clock.GetTimestamp();
        var elapsed = _clock.GetElapsedTime(_lastTick, now).TotalSeconds;
        _lastTick = now;
        PlayPosition = Math.Min(VideoLength, PlayPosition + elapsed * PlaySpeed);
        if (PlayPosition >= VideoLength) SetPlaying(false);
    }

    private void UpdatePlaybackTelemetry(double position)
    {
        if (_replayTimelineLookup == null) return;
        var detail = _videoOrigin > 0
            ? _replayTimelineLookup.GetByTimestamp(_videoOrigin + (long)(position * TimeSpan.TicksPerSecond))
            : _replayTimelineLookup.GetByTime((float)(TimeOrigin + position));

        if (detail == null)
        {
            return;
        }

        LapTime = detail.time;
        LapDistance = detail.distance;
        CurrentSpeed = detail.speed;
        CurrentGear = detail.gear;
        CurrentThrottlePercent = Math.Clamp(detail.throttle * 100, 0, 100);
        CurrentBrakePercent = Math.Clamp(detail.brake * 100, 0, 100);
        OverviewCursorDistance = detail.distance;
    }

    internal void BeginDrag()
    {
        _dragging = true;
        _timer.Stop();
        if (HasVideo) Player?.Pause();
    }

    internal void EndDrag(double position)
    {
        _dragging = false;
        SeekTo(position);
        SetPlaying(!IsPaused);
    }

    private void SetPlaying(bool play)
    {
        IsPaused = !play;
        if (play && !_dragging)
        {
            _lastTick = _clock.GetTimestamp();
            if (HasVideo) Player?.Play();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            if (HasVideo) Player?.Pause();
        }
    }

    [RelayCommand]
    private void SpaceKey()
    {
        if (_replayTimelineLookup == null || _dragging || (!HasVideo && VideoLength <= 0)) return;
        if (IsPaused && VideoLength > 0 && PlayPosition >= VideoLength) SeekTo(0);
        SetPlaying(IsPaused);
    }

    [RelayCommand]
    private void LeftKey() => SeekTo(PlayPosition - 5);

    [RelayCommand]
    private void RightKey() => SeekTo(PlayPosition + 5);

    private void SeekTo(double position)
    {
        if (_replayTimelineLookup == null || !double.IsFinite(position)) return;
        var target = Math.Clamp(position, 0, VideoLength);
        _lastTick = _clock.GetTimestamp();
        if (HasVideo && Player != null) Player.Position = TimeSpan.FromSeconds(target);
        PlayPosition = target;
        if (target >= VideoLength) SetPlaying(false);
    }

    private async Task SetReplayLockedFromUiAsync(bool value)
    {
        var replay = _replay;
        if (replay == null)
        {
            return;
        }

        try
        {
            await _replayCatalog.SetLockedAsync(replay.id, value);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to update replay lock state.");
            if (replay != _replay || ReplayLocked != value) return;
            _isApplyingReplayLocked = true;
            ReplayLocked = !value;
            _isApplyingReplayLocked = false;
        }
    }

    private async Task EnsureAnalysisChartAsync()
    {
        if (SelectedViewIndex != 1 || SelectedAnalysisMetric == null || _replayTimelineLookup == null)
        {
            return;
        }

        var metric = SelectedAnalysisMetric.Metric;
        if (!_analysisCache.TryGetValue(metric, out var plotData))
        {
            _analysisCancellation?.Cancel();
            _analysisCancellation?.Dispose();
            _analysisCancellation = new CancellationTokenSource();
            var cancellationToken = _analysisCancellation.Token;
            var generation = ++_analysisGeneration;
            var traces = GetAnalysisTraces(metric).ToList();
            var currentDetails = _replayTimelineLookup.OrderedByDistance.ToList();
            var bestDetails = _bestReplayTimelineLookup?.OrderedByDistance.ToList();

            try
            {
                plotData = await Task.Run(
                    () => CreateAnalysisPlotData(traces, currentDetails, bestDetails, cancellationToken),
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested || generation != _analysisGeneration || SelectedViewIndex != 1 || SelectedAnalysisMetric?.Metric != metric)
            {
                return;
            }

            _analysisCache[metric] = plotData;
        }

        ApplyAnalysisChart(plotData);
    }

    private static ReplayAnalysisPlotData CreateAnalysisPlotData(
        IReadOnlyList<ReplayAnalysisTrace> traces,
        IReadOnlyList<ReplayDetailsPerTime> currentDetails,
        IReadOnlyList<ReplayDetailsPerTime>? bestDetails,
        CancellationToken cancellationToken)
    {
        var plots = new List<ReplayAnalysisTraceData>(traces.Count);
        foreach (var trace in traces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = ReplayPlotSampler.DownsampleByDistance(currentDetails, trace.ValueSelector);
            var best = bestDetails == null
                ? Array.Empty<ReplayPlotPoint>()
                : ReplayPlotSampler.DownsampleByDistance(bestDetails, trace.ValueSelector);
            plots.Add(new ReplayAnalysisTraceData(trace, current, best));
        }

        return new ReplayAnalysisPlotData(plots);
    }

    private void ApplyAnalysisChart(ReplayAnalysisPlotData plotData)
    {
        if (SelectedAnalysisMetric == null)
        {
            return;
        }

        AnalysisSeries = plotData.Traces
            .Where(traceData => traceData.Current.Count > 0)
            .Select(traceData => new ReplayAnalysisSeries(
                traceData.Trace.Label,
                traceData.Trace.Color,
                traceData.Trace.IsStep,
                traceData.Current,
                traceData.Best,
                I18NLoader.Instance["dashboard.current"],
                I18NLoader.Instance["dashboard.best"]))
            .ToArray();
        AnalysisUsesInputScale = SelectedAnalysisMetric.Metric == ReplayAnalysisMetric.Inputs;
    }

    private IEnumerable<ReplayAnalysisTrace> GetAnalysisTraces(ReplayAnalysisMetric metric)
    {
        var green = Colors.LimeGreen;
        var red = Colors.OrangeRed;
        var blue = Colors.DeepSkyBlue;
        var orange = Colors.Orange;
        var purple = Colors.MediumPurple;

        switch (metric)
        {
            case ReplayAnalysisMetric.Inputs:
                var inputs = new List<ReplayAnalysisTrace>
                {
                    new(detail => detail.throttle, green, I18NLoader.Instance["dashboard.throttle"]),
                    new(detail => detail.brake, red, I18NLoader.Instance["dashboard.brake"]),
                    new(detail => detail.clutch, blue, I18NLoader.Instance["dashboard.clutch"]),
                    new(detail => detail.handbrake, orange, I18NLoader.Instance["dashboard.handbrake"]),
                    new(detail => detail.steering, purple, I18NLoader.Instance["dashboard.steering"])
                };
                return FilterConfiguredInputs(inputs);
            case ReplayAnalysisMetric.Speed:
                return new[] { new ReplayAnalysisTrace(detail => detail.speed, blue, I18NLoader.Instance["dashboard.speed"]) };
            case ReplayAnalysisMetric.Engine:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.rpm, red, I18NLoader.Instance["dashboard.rpm"]),
                    new ReplayAnalysisTrace(detail => detail.max_rpm, Color.FromRgb(130, 130, 130), I18NLoader.Instance["replay.maximumRpm"])
                };
            case ReplayAnalysisMetric.Gear:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.gear, blue, I18NLoader.Instance["dashboard.gear"], true),
                    new ReplayAnalysisTrace(detail => detail.max_gears, Color.FromRgb(130, 130, 130), I18NLoader.Instance["replay.maximumGear"], true)
                };
            case ReplayAnalysisMetric.GForce:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.g_lat, blue, I18NLoader.Instance["dashboard.g_lat"]),
                    new ReplayAnalysisTrace(detail => detail.g_long, red, I18NLoader.Instance["dashboard.g_long"])
                };
            case ReplayAnalysisMetric.BrakeTemperatures:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.brake_temp_front_left, green, I18NLoader.Instance["dashboard.brake_temp_front_left"]),
                    new ReplayAnalysisTrace(detail => detail.brake_temp_front_right, red, I18NLoader.Instance["dashboard.brake_temp_front_right"]),
                    new ReplayAnalysisTrace(detail => detail.brake_temp_rear_left, blue, I18NLoader.Instance["dashboard.brake_temp_rear_left"]),
                    new ReplayAnalysisTrace(detail => detail.brake_temp_rear_right, orange, I18NLoader.Instance["dashboard.brake_temp_rear_right"])
                };
            case ReplayAnalysisMetric.SuspensionTravel:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.suspension_front_left, green, I18NLoader.Instance["dashboard.suspension_front_left"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_front_right, red, I18NLoader.Instance["dashboard.suspension_front_right"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_rear_left, blue, I18NLoader.Instance["dashboard.suspension_rear_left"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_rear_right, orange, I18NLoader.Instance["dashboard.suspension_rear_right"])
                };
            case ReplayAnalysisMetric.SuspensionVelocity:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.suspension_speed_front_left, green, I18NLoader.Instance["dashboard.suspension_speed_front_left"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_speed_front_right, red, I18NLoader.Instance["dashboard.suspension_speed_front_right"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_speed_rear_left, blue, I18NLoader.Instance["dashboard.suspension_speed_rear_left"]),
                    new ReplayAnalysisTrace(detail => detail.suspension_speed_rear_right, orange, I18NLoader.Instance["dashboard.suspension_speed_rear_right"])
                };
            case ReplayAnalysisMetric.Position:
                return new[]
                {
                    new ReplayAnalysisTrace(detail => detail.pos_x, red, I18NLoader.Instance["replay.positionX"]),
                    new ReplayAnalysisTrace(detail => detail.pos_y, green, I18NLoader.Instance["replay.positionY"]),
                    new ReplayAnalysisTrace(detail => detail.pos_z, blue, I18NLoader.Instance["replay.positionZ"])
                };
            default:
                return Array.Empty<ReplayAnalysisTrace>();
        }
    }

    private static IEnumerable<ReplayAnalysisTrace> FilterConfiguredInputs(IReadOnlyList<ReplayAnalysisTrace> inputs)
    {
        return Config.Instance.ReplayPlayPedalsMode switch
        {
            1 => new[] { inputs[0] },
            2 => new[] { inputs[1] },
            3 => new[] { inputs[2] },
            4 => new[] { inputs[3] },
            _ => inputs
        };
    }

    private void ClearAnalysisChart()
    {
        AnalysisSeries = Array.Empty<ReplayAnalysisSeries>();
        AnalysisUsesInputScale = false;
    }

    private void ResetPlaybackState()
    {
        _isResetting = true;
        _playbackGeneration++;
        _timer.Stop();
        HasVideo = false;
        _dragging = false;
        _analysisCancellation?.Cancel();
        _analysisCancellation?.Dispose();
        _analysisCancellation = null;
        _overviewCancellation?.Cancel();
        _overviewCancellation?.Dispose();
        _overviewCancellation = null;
        _analysisGeneration++;
        _analysisCache.Clear();

        try
        {
            Player?.Close();
        }
        catch (Exception ex)
        {
            _logger.Warn(ex, "Failed to stop replay media element during reset.");
        }

        VideoPath = null;
        _replay = null;
        _replayTimelineLookup = null;
        _bestReplayTimelineLookup = null;
        _videoOrigin = 0;
        HasBestReplay = false;
        ShowBestReplayComparison = false;
        IsPaused = true;
        PlayPosition = 0;
        VideoLength = 0;
        LapTime = 0;
        LapDistance = 0;
        GotoLapDistance = 0;
        Track = string.Empty;
        Car = string.Empty;
        CarClass = string.Empty;
        FinishTime = 0;
        CurrentSpeed = 0;
        CurrentGear = 0;
        CurrentThrottlePercent = 0;
        CurrentBrakePercent = 0;
        OverviewThrottlePoints = Array.Empty<ReplayPlotPoint>();
        OverviewBrakePoints = Array.Empty<ReplayPlotPoint>();
        OverviewSpeedPoints = Array.Empty<ReplayPlotPoint>();
        OverviewCursorDistance = 0;
        OverviewMaximumDistance = 0;
        ClearAnalysisChart();
        _isResetting = false;
    }

    private sealed record ReplayAnalysisTrace(
        Func<ReplayDetailsPerTime, float> ValueSelector,
        Color Color,
        string Label,
        bool IsStep = false);

    private sealed record ReplayAnalysisTraceData(
        ReplayAnalysisTrace Trace,
        IReadOnlyList<ReplayPlotPoint> Current,
        IReadOnlyList<ReplayPlotPoint> Best);

    private sealed record ReplayAnalysisPlotData(IReadOnlyList<ReplayAnalysisTraceData> Traces);

    private sealed record ReplayOverviewData(
        IReadOnlyList<ReplayPlotPoint> Throttle,
        IReadOnlyList<ReplayPlotPoint> Brake,
        IReadOnlyList<ReplayPlotPoint> Speed,
        float MaximumDistance);
}

public sealed record ReplayAnalysisSeries(
    string Label,
    Color Color,
    bool IsStep,
    IReadOnlyList<ReplayPlotPoint> Current,
    IReadOnlyList<ReplayPlotPoint> Best,
    string CurrentLabel,
    string BestLabel);
