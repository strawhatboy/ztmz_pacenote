using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Views;

public sealed partial class MainWindow
{
    private static readonly AvaloniaUpdateService Updates = new(new HttpClient { Timeout = TimeSpan.FromMinutes(15) });
    private readonly CancellationTokenSource _updateLifetime = new();
    private bool _checkingUpdate;
    private bool _manualUpdate;

    internal async void CheckUpdateOnStartup(object? sender, EventArgs e)
    {
        Opened -= CheckUpdateOnStartup;
        if (Config.Instance.CheckUpdateWhenStartup || ToolUtils.GetToolVersion() != ToolVersion.STANDARD)
            await CheckApplicationUpdateAsync(false);
    }

    internal async Task CheckApplicationUpdateAsync(bool manual)
    {
        _manualUpdate |= manual;
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        var token = _updateLifetime.Token;
        var about = (AboutView)_pages["about"];
        about.SetUpdateCheckBusy(true);
        bool accepted = false;
        try
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
                throw new PlatformNotSupportedException(RuntimeInformation.RuntimeIdentifier);
            var platform = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";

            var installed = typeof(MainWindow).Assembly.GetName().Version!;
            var update = await Updates.CheckAsync(installed, ToolUtils.GetToolVersion() != ToolVersion.STANDARD, platform, token);
            if (update == null)
            {
                if (_manualUpdate) await ShowUpdateMessageAsync(AvaloniaLocalization.Get("aboutVersion.current"));
                return;
            }

            var message = AvaloniaLocalization.Format("dialog.newUpdate.content", update.Version, installed);
            try { message += Environment.NewLine + Environment.NewLine + await Updates.ReadNotesAsync(update, token); }
            catch (Exception ex) when (!token.IsCancellationRequested) { Logger.Warn(ex, "Could not load Avalonia release notes."); }
            token.ThrowIfCancellationRequested();
            if (!IsVisible)
            {
                var visible = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnActivated(object? s, EventArgs args) => visible.TrySetResult();
                Activated += OnActivated;
                try { await visible.Task.WaitAsync(token); }
                finally { Activated -= OnActivated; }
            }

            var confirm = FaContentDialogFactory.Create(new FAContentDialog
            {
                Title = AvaloniaLocalization.Get("dialog.newUpdate.title"),
                Content = new ScrollViewer { MaxHeight = 300, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } },
                PrimaryButtonText = AvaloniaLocalization.Get("misc.update"),
                CloseButtonText = AvaloniaLocalization.Get("dialog.newUpdate.btn_cancel")
            });
            if (await confirm.ShowAsync(this) != FAContentDialogResult.Primary) return;
            accepted = true;
            if (OperatingSystem.IsWindows() && _pages.TryGetValue("scriptEditor", out var page) &&
                page is ScriptEditorView editor && !await editor.ConfirmDiscardChangesAsync()) return;
            await InstallApplicationUpdateAsync(update, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Avalonia application update failed.");
            if ((_manualUpdate || accepted) && !token.IsCancellationRequested)
                await ShowUpdateMessageAsync(AvaloniaLocalization.Format("aboutVersion.failed", ex.Message));
        }
        finally
        {
            about.SetUpdateCheckBusy(false);
            _checkingUpdate = false;
            _manualUpdate = false;
        }
    }

    private async Task InstallApplicationUpdateAsync(AvaloniaUpdate update, CancellationToken token)
    {
        var directory = Path.GetTempPath();
        string? imagePath = null;
        if (OperatingSystem.IsLinux())
        {
            imagePath = Environment.GetEnvironmentVariable("APPIMAGE");
            if (string.IsNullOrEmpty(imagePath) || !Path.IsPathFullyQualified(imagePath) || !File.Exists(imagePath))
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = AvaloniaLocalization.Get("misc.download"), SuggestedFileName = Path.GetFileName(update.Package.AbsolutePath)
                });
                imagePath = file?.TryGetLocalPath();
                if (imagePath == null) return;
            }
            else
            {
                imagePath = File.ResolveLinkTarget(imagePath, true)?.FullName ?? imagePath;
            }
            directory = Path.GetDirectoryName(imagePath)!;
        }

        var bar = new ProgressBar { Minimum = 0, Maximum = 100, MinWidth = 280 };
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = AvaloniaLocalization.Get("dialog.downloadFile.title"), Content = bar,
            CloseButtonText = AvaloniaLocalization.Get("dialog.downloadFile.btn_cancel")
        });
        using var download = CancellationTokenSource.CreateLinkedTokenSource(token);
        var shown = dialog.ShowAsync(this);
        var transfer = Updates.DownloadAsync(update, directory, imagePath == null ? ".exe" : ".AppImage",
            new Progress<double>(value => bar.Value = value), download.Token);
        string? staged = null;
        try
        {
            if (await Task.WhenAny(transfer, shown) == shown) download.Cancel();
            staged = await transfer;
            download.Token.ThrowIfCancellationRequested();
            dialog.Hide();
            await shown;
            token.ThrowIfCancellationRequested();
            if (OperatingSystem.IsLinux())
            {
                AvaloniaUpdateService.ReplaceAppImage(staged, imagePath!);
                await ShowUpdateMessageAsync(AvaloniaLocalization.Format("aboutVersion.installedImage", update.Version, imagePath));
            }
            else
            {
                using var installer = Process.Start(new ProcessStartInfo(staged) { UseShellExecute = true })
                    ?? throw new IOException("Windows could not start the update installer.");
                staged = null;
                _skipClosePrompt = true;
                Close();
            }
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested) { }
        finally
        {
            if (!shown.IsCompleted) dialog.Hide();
            await shown;
            if (staged != null) TemporaryFileDownloadService.TryDelete(staged);
        }
    }

    private async Task ShowUpdateMessageAsync(string text)
    {
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = AvaloniaLocalization.Get("aboutVersion.check"),
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = AvaloniaLocalization.Get("dialog.newUpdate.btn_ok")
        });
        await dialog.ShowAsync(this);
    }
}
