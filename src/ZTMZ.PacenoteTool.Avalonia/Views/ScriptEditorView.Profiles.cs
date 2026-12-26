#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Avalonia.Views;

public sealed partial class ScriptEditorView
{
    private ComboBox? _profileBox;
    private bool _changingProfile;

    private static string ProfileText(string key) => AvaloniaLocalization.Get("scriptEditor.profiles." + key);

    private void ProfileBox_Loaded(object? sender, RoutedEventArgs e)
    {
        _profileBox = (ComboBox)sender!;
        RefreshProfiles();
    }

    private void ProfileBox_Opened(object? sender, EventArgs e) => RefreshProfiles();

    private void RefreshProfiles()
    {
        if (_profileBox == null || _changingProfile) return;
        _changingProfile = true;
        try
        {
            _profileBox.ItemsSource = _profiles.Names();
            _profileBox.SelectedItem = _profiles.Active;
        }
        catch (Exception error) { Logger.Warn(error, "Could not list pacenote profiles."); }
        finally { _changingProfile = false; }
    }

    private async Task RunProfileActionAsync(Func<Task> action)
    {
        if (_changingProfile || _profileBox == null) return;
        _changingProfile = true;
        _profileBox.IsEnabled = false;
        try { await action(); }
        catch (Exception error) { await ShowErrorAsync(error.Message); }
        finally
        {
            _changingProfile = false;
            _profileBox.IsEnabled = true;
            RefreshProfiles();
        }
    }

    private async void ProfileBox_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_changingProfile && _profileBox?.SelectedItem is string name)
            await RunProfileActionAsync(() => ActivateProfileAsync(name));
    }

    private async Task<string?> AskProfileNameAsync(string action, string suggestion)
    {
        var input = new TextBox { Text = suggestion, PlaceholderText = ProfileText("name"), MaxLength = 64 };
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = ProfileText(action),
            Content = new StackPanel { Spacing = 10, Children = {
                new TextBlock { Text = ProfileText("name") }, input,
                new TextBlock { Text = ProfileText("hint"), TextWrapping = global::Avalonia.Media.TextWrapping.Wrap }
            } },
            PrimaryButtonText = ProfileText("apply"),
            CloseButtonText = AvaloniaLocalization.Get("dialog.common.btn_cancel")
        });
        _webView.IsVisible = false;
        try
        {
            var result = await dialog.ShowAsync(TopLevel.GetTopLevel(this));
            return result == FAContentDialogResult.Primary ? input.Text?.Trim() ?? "" : null;
        }
        finally { _webView.IsVisible = true; }
    }

    private async void NewProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            var name = await AskProfileNameAsync("create", "");
            if (name == null) return;
            _profiles.Create(name);
            await ActivateProfileAsync(name);
        });

    private static FilePickerFileType ProfileFileType => new(ProfileText("title")) { Patterns = ["*.ztmzprofile"] };

    private async void ImportProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null) return;
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = ProfileText("import"), FileTypeFilter = [ProfileFileType], AllowMultiple = false
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            var name = await AskProfileNameAsync("import", _profiles.SuggestImportName(path));
            if (name == null) return;
            await ActivateProfileAsync(await _profiles.ImportAsync(path, name));
        });

    private async void ExportProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            if (_isDirty) { await ShowErrorAsync(ProfileText("saveFirst")); return; }
            var name = _profileBox!.SelectedItem as string ?? _profiles.Active;
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage == null) return;
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = ProfileText("export"), DefaultExtension = "ztmzprofile",
                FileTypeChoices = [ProfileFileType], SuggestedFileName = name + ".ztmzprofile"
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            await _profiles.ExportAsync(name, path);
        });
}
