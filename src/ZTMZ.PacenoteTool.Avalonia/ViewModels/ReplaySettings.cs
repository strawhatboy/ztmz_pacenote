using System.IO;
using System.Net.Http;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.ViewModels;

internal sealed partial class ReplayExportViewModel
{
    private static Config Settings => Config.Instance;
    private static ObsManager Obs => ObsManager.Instance;
    private static readonly HttpClient Downloads = new();

    public bool RecordVideo
    {
        get => Settings.ReplayOBSSave;
        set
        {
            if (value == RecordVideo) return;
            Settings.ReplayOBSSave = value;
            SaveConnection();
            OnPropertyChanged();
            if (value) TestObsCommand.Execute(null);
        }
    }

    public string ObsUrl
    {
        get => Settings.ReplayOBSWebsocketUrl;
        set
        {
            var url = value?.Trim() ?? "";
            if (url == ObsUrl) return;
            Settings.ReplayOBSWebsocketUrl = url;
            SaveConnection();
        }
    }

    public string ObsPassword
    {
        get => Settings.ReplayOBSWebsocketPassword;
        set
        {
            if (value == ObsPassword) return;
            Settings.ReplayOBSWebsocketPassword = value ?? "";
            SaveConnection();
        }
    }

    public int ObsTimeout
    {
        get => Settings.ReplayOBSWebsocketTimeout;
        set { Settings.ReplayOBSWebsocketTimeout = Math.Max(1, value); Settings.SaveUserConfig(); }
    }

    public int SaveInterval
    {
        get => Settings.ReplaySaveInterval;
        set { Settings.ReplaySaveInterval = Math.Max(1, value); Settings.SaveUserConfig(); }
    }

    public bool SaveEveryFrame
    {
        get => Settings.ReplaySaveWithoutInterval;
        set { Settings.ReplaySaveWithoutInterval = value; Settings.SaveUserConfig(); OnPropertyChanged(); }
    }

    public bool CleanUpAbnormalVideo
    {
        get => Settings.ReplayCleanUpAbnormalVideo;
        set { Settings.ReplayCleanUpAbnormalVideo = value; Settings.SaveUserConfig(); }
    }

    private static void SaveConnection()
    {
        Settings.SaveUserConfig();
        Obs.RefreshConnectionStatus();
    }

    [ObservableProperty] private string _obsStatus = string.Empty;
    [ObservableProperty] private bool _showObsHelp;

    public void WatchConnection()
    {
        Obs.ConnectionStatusChanged += UpdateConnection;
        UpdateConnection(Obs.ConnectionStatus);
    }

    public void StopWatchingConnection()
    {
        Obs.ConnectionStatusChanged -= UpdateConnection;
        DownloadFFmpegCommand.Cancel();
    }

    private void UpdateConnection(ObsConnectionStatus status)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => UpdateConnection(Obs.ConnectionStatus));
            return;
        }
        ObsStatus = status.State == ObsConnectionState.Failed
            ? AvaloniaLocalization.Format("settings.obsConnectionFailed", status.ErrorMessage)
            : AvaloniaLocalization.Get("settings.obsConnection" + status.State);
        ShowObsHelp = RecordVideo && status.State is ObsConnectionState.Failed or ObsConnectionState.Disconnected;
    }

    [RelayCommand]
    private async Task TestObsAsync()
    {
        await Obs.Connect();
        UpdateConnection(Obs.ConnectionStatus);
    }

    public bool CanDownloadFFmpeg => OperatingSystem.IsWindows();
    public string FFmpegFolder
    {
        get => Settings.ReplayFFmpegPath;
        set
        {
            Settings.ReplayFFmpegPath = value?.Trim() ?? "";
            Settings.SaveUserConfig();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFFmpegConfigured));
            SetupStatus = string.Empty;
        }
    }
    public bool IsFFmpegConfigured => ReplayFFmpegInstaller.IsConfigured(FFmpegFolder);
    [ObservableProperty] private string _setupStatus = string.Empty;
    [ObservableProperty] private double _downloadPercent;
    [ObservableProperty] private bool _isSettingUp;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task DownloadFFmpegAsync(CancellationToken token)
    {
        if (!CanDownloadFFmpeg) return;
        IsSettingUp = true;
        DownloadPercent = 0;
        SetupStatus = AvaloniaLocalization.Get("dialog.ffmpeg.downloading");
        string? archive = null;
        try
        {
            var progress = new Progress<FileDownloadProgress>(p =>
            {
                if (IsSettingUp && !token.IsCancellationRequested) DownloadPercent = p.Percentage ?? 0;
            });
            archive = await new TemporaryFileDownloadService(Downloads).DownloadAsync(
                ReplayFFmpegInstaller.Url, "ztmz-ffmpeg", ".7z", progress, token);
            token.ThrowIfCancellationRequested();
            SetupStatus = AvaloniaLocalization.Get("dialog.ffmpeg.configuring");
            var folder = AppLevelVariables.Instance.GetPath("tools");
            var path = await Task.Run(() => ReplayFFmpegInstaller.Install(archive, folder, token), token);
            token.ThrowIfCancellationRequested();
            FFmpegFolder = path;
            SetupStatus = AvaloniaLocalization.Get("dialog.ffmpeg.ready");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { SetupStatus = string.Empty; }
        catch (Exception error)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(error, "FFmpeg setup failed");
            SetupStatus = AvaloniaLocalization.Get("dialog.ffmpeg.failed") + " " + AvaloniaLocalization.Get("dialog.ffmpeg.retry");
        }
        finally
        {
            if (archive != null) TemporaryFileDownloadService.TryDelete(archive);
            IsSettingUp = false;
        }
    }
}
