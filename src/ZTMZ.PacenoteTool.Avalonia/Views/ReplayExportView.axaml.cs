using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Avalonia.ViewModels;

namespace ZTMZ.PacenoteTool.Avalonia.Views;

public partial class ReplayExportView : UserControl
{
    public ReplayExportView()
    {
        AvaloniaXamlLoader.Load(this);
        AttachedToVisualTree += (_, _) => (DataContext as ReplayExportViewModel)?.WatchConnection();
        DetachedFromVisualTree += (_, _) => (DataContext as ReplayExportViewModel)?.StopWatchingConnection();
        var columns = this.FindControl<DataGrid>("ReplayGrid")!.Columns;
        columns[0].SetSortKey((ReplayExportChoice replay) => replay.Stage);
        columns[1].SetSortKey((ReplayExportChoice replay) => replay.Car);
        columns[2].SetSortKey((ReplayExportChoice replay) => replay.FinishTime);
        columns[3].SetSortKey((ReplayExportChoice replay) => replay.Date);
    }

    private async void ChooseFFmpegFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReplayExportViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        try
        {
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = AvaloniaLocalization.Get("settings.replayFFmpegPath"), AllowMultiple = false
            });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) vm.FFmpegFolder = path;
        }
        catch (Exception ex) { vm.SetupStatus = ex.Message; }
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReplayExportViewModel vm || !vm.CanExport) return;
        var replay = vm.SelectedReplay;
        var game = vm.SelectedGame;
        var format = (sender as Button)?.Tag switch
        {
            "audio" => ReplayExportFormat.Audio,
            "video" => ReplayExportFormat.Video,
            _ => ReplayExportFormat.Motec
        };
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = (sender as Button)?.Content?.ToString(), AllowMultiple = false
            });
            // A refresh while the picker was open may have selected a different replay.
            if (DataContext != vm || vm.SelectedGame != game || vm.SelectedReplay?.Id != replay?.Id) return;
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) await vm.ExportAsync(path, format);
        }
        catch (Exception ex) { vm.Message = ex.Message; }
    }
}
