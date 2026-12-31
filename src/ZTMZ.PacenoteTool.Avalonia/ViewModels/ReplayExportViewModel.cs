using System.IO;
using FFMpegCore;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.ViewModels;

internal sealed record ReplayExportChoice(int Id, DateTime Date, string Stage, string Car, float FinishTime, string? VideoPath = null, bool Available = true)
{
    // The recorder writes UTC and SQLite can return the timestamp with Kind.Unspecified.
    // Display and search the same local calendar day, including around midnight.
    internal static ReplayExportChoice FromReplay(Replay row) =>
        new(row.id, row.date.ToLocalTime(), row.track ?? "", row.car ?? "", row.finish_time, row.video_path, row.available);
}

internal enum ReplayExportFormat { Motec, Video, Audio }

internal sealed partial class ReplayExportViewModel(IDesktopRuntime runtime) : ObservableObject
{
    private readonly Lazy<ReplayCatalogService> catalog = new(() => new ReplayCatalogService());
    private int loadVersion;
    public ObservableCollection<IGame> Games { get; } = [];
    private ReplayExportChoice[] allReplays = [];
    [ObservableProperty] private IReadOnlyList<ReplayExportChoice> replays = [];
    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private bool noMatches;

    partial void OnSearchChanged(string value) => FilterReplays();

    private void FilterReplays()
    {
        var id = SelectedReplay?.Id;
        var term = Search.Trim();
        Replays = allReplays.Where(row =>
            row.Stage.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            row.Car.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            row.Date.ToString("g").Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            row.Date.ToString("yyyy-MM-dd").Contains(term, StringComparison.Ordinal)).ToArray();
        SelectedReplay = Replays.FirstOrDefault(row => row.Id == id) ?? Replays.FirstOrDefault();
        NoMatches = allReplays.Length > 0 && Replays.Count == 0;
    }
    [ObservableProperty] private IGame? selectedGame;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport), nameof(CanExportAudio), nameof(ReplayUnavailable))] private ReplayExportChoice? selectedReplay;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport), nameof(CanExportAudio))] private bool isBusy;
    public bool ReplayUnavailable => SelectedReplay is { Available: false };
    public bool CanExportAudio => CanExport && File.Exists(SelectedReplay?.VideoPath);
    public bool CanExport => !IsBusy && SelectedReplay is { Available: true };
    [ObservableProperty] private string message = string.Empty;
    public bool RecordTelemetry
    {
        get => Config.Instance.ReplaySave;
        set { Config.Instance.ReplaySave = value; Config.Instance.SaveUserConfig(); OnPropertyChanged(); }
    }

    partial void OnSelectedGameChanged(IGame? value) => _ = LoadReplaysAsync();

    [RelayCommand]
    internal async Task RefreshAsync()
    {
        var selected = SelectedGame;
        Games.Clear();
        foreach (var game in runtime.Games) Games.Add(game);
        var next = Games.FirstOrDefault(g => g == selected) ?? runtime.CurrentGame ?? Games.FirstOrDefault();
        if (SelectedGame != next) SelectedGame = next;
        else await LoadReplaysAsync();
    }

    private async Task LoadReplaysAsync()
    {
        var version = ++loadVersion;
        var game = SelectedGame;
        allReplays = [];
        FilterReplays();
        Message = string.Empty;
        if (game == null) return;
        try
        {
            var rows = await Task.Run(() => catalog.Value.GetReplaysAsync(game));
            if (version != loadVersion) return;
            allReplays = rows.OrderByDescending(row => row.date)
                .Select(ReplayExportChoice.FromReplay)
                .ToArray();
            FilterReplays();
            Message = allReplays.Length == 0 ? AvaloniaLocalization.Get("replayTelemetry.empty") : string.Empty;
        }
        catch (Exception ex) { if (version == loadVersion) Message = ex.Message; }
    }

    internal async Task ExportAsync(string directory, ReplayExportFormat format = ReplayExportFormat.Motec)
    {
        if (IsBusy || SelectedReplay is not { Available: true } replay) return;
        var id = replay.Id;
        var game = SelectedGame;
        if (game == null) return;
        IsBusy = true;
        Message = string.Empty;
        try
        {
            if (format == ReplayExportFormat.Audio)
            {
                if (!File.Exists(replay.VideoPath))
                {
                    Message = AvaloniaLocalization.Get("replayTelemetry.missingVideo");
                    return;
                }
                if (!IsFFmpegConfigured)
                {
                    Message = AvaloniaLocalization.Get("replaySetup.missing") + " — FFmpeg";
                    return;
                }
                var folder = FFmpegFolder;
                GlobalFFOptions.Configure(options => options.BinaryFolder = folder);
                await Task.Run(() => catalog.Value.ExportAudioAsync(game, id, directory));
                Message = AvaloniaLocalization.Format("replayTelemetry.exported", directory);
                return;
            }
            if (format == ReplayExportFormat.Video)
            {
                await Task.Run(() => catalog.Value.ExportAsync(game, id, directory));
                Message = AvaloniaLocalization.Format("replayTelemetry.exported", directory);
                if (!string.IsNullOrEmpty(replay.VideoPath) && !File.Exists(replay.VideoPath))
                    Message += " " + AvaloniaLocalization.Get("replayTelemetry.missingVideo");
                return;
            }
            var result = await Task.Run(() => catalog.Value.ExportMotecAsync(id, directory));
            Message = AvaloniaLocalization.Format("replay.motecExported", result.LogPath, result.Frequency);
        }
        catch (Exception ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }
}
