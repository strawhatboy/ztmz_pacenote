using System;
using System.Threading;
using System.Threading.Tasks;
using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WpfGUI.Views.Dialog;

public partial class DownloadFileDialog : ContentDialog
{
    private readonly TemporaryFileDownloadService _downloadService;
    private bool _downloading;

    public DownloadFileDialog(
        ContentDialogHost dialogHost,
        TemporaryFileDownloadService downloadService)
        : base(dialogHost)
    {
        InitializeComponent();
        _downloadService = downloadService;
    }

    public Task<string> DownloadAsync(string url) =>
        DownloadAsync(url, "ztmz-update", ".exe",
            string.Format(I18NLoader.Instance["dialog.downloadFile.file"], "(1/1)", url),
            CancellationToken.None);

    public async Task<string> DownloadAsync(string url, string prefix, string extension,
        string label, CancellationToken cancellationToken)
    {
        tb_file.Text = label;
        pb.IsIndeterminate = true;
        _downloading = true;

        var progress = new Progress<FileDownloadProgress>(value =>
        {
            if (!_downloading) return;
            pb.IsIndeterminate = value.Percentage == null;
            if (value.Percentage is double percentage)
            {
                pb.Value = percentage;
            }

            var total = value.TotalBytes is long totalBytes
                ? $"{totalBytes / 1024d / 1024d:0.00} MB"
                : "? MB";
            tb_speed.Text = string.Format(
                "{0}, {1:0.00} KB/s, {2:0.00} MB / {3}",
                value.Percentage is double percent ? $"{percent:0}%" : "...",
                value.BytesPerSecond / 1024d,
                value.BytesReceived / 1024d / 1024d,
                total);
        });

        try { return await _downloadService.DownloadAsync(url, prefix, extension, progress, cancellationToken); }
        finally { _downloading = false; }
    }

    public void ShowSetup(string label)
    {
        tb_file.Text = label;
        tb_speed.Text = "";
        pb.IsIndeterminate = true;
    }

    public void ShowResult(string label, string detail, bool success)
    {
        tb_file.Text = label;
        tb_speed.Text = detail;
        pb.IsIndeterminate = false;
        pb.Value = success ? 100 : 0;
        pb.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
        CloseButtonText = I18NLoader.Instance["studio.close"];
        IsFooterVisible = true;
    }

    public void CloseAfterDownload()
    {
        OnButtonClick(ContentDialogButton.Close);
    }
}
