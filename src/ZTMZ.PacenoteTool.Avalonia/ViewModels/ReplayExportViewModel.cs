using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.ViewModels;

internal sealed record ReplayExportChoice(int Id, DateTime Date, string Stage, string Car, float FinishTime);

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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private ReplayExportChoice? selectedReplay;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport))] private bool isBusy;
    public bool CanExport => !IsBusy && SelectedReplay != null;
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
                .Select(row => new ReplayExportChoice(row.id, row.date, row.track ?? "", row.car ?? "", row.finish_time))
                .ToArray();
            FilterReplays();
            Message = allReplays.Length == 0 ? AvaloniaLocalization.Get("replayTelemetry.empty") : string.Empty;
        }
        catch (Exception ex) { if (version == loadVersion) Message = ex.Message; }
    }

    internal async Task ExportAsync(string directory)
    {
        if (IsBusy || SelectedReplay == null) return;
        var id = SelectedReplay.Id;
        IsBusy = true;
        Message = string.Empty;
        try
        {
            var result = await Task.Run(() => catalog.Value.ExportMotecAsync(id, directory));
            Message = AvaloniaLocalization.Format("replay.motecExported", result.LogPath, result.Frequency);
        }
        catch (Exception ex) { Message = ex.Message; }
        finally { IsBusy = false; }
    }
}
