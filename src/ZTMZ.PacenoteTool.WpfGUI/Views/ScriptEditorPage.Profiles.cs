#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class ScriptEditorPage
{
    private ComboBox? _profileBox;
    private bool _changingProfile;

    private static string ProfileText(string key) => I18NLoader.Instance["scriptEditor.profiles." + key];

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
        var input = new Wpf.Ui.Controls.TextBox { Text = suggestion, MaxLength = 64, Margin = new Thickness(0, 8, 0, 8) };
        var dialog = new Wpf.Ui.Controls.MessageBox
        {
            Title = ProfileText(action),
            Content = new StackPanel { Children = {
                new TextBlock { Text = ProfileText("name") }, input,
                new TextBlock { Text = ProfileText("hint"), TextWrapping = TextWrapping.Wrap }
            } },
            PrimaryButtonText = ProfileText("apply"),
            CloseButtonText = I18NLoader.Instance["dialog.common.btn_cancel"]
        };
        var result = await dialog.ShowDialogAsync();
        return result == Wpf.Ui.Controls.MessageBoxResult.Primary ? input.Text.Trim() : null;
    }

    private async void NewProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            var name = await AskProfileNameAsync("create", "");
            if (name == null) return;
            _profiles.Create(name);
            await ActivateProfileAsync(name);
        });

    private static string ProfileFilter => ProfileText("title") + " (*.ztmzprofile)|*.ztmzprofile";

    private async void ImportProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            var picker = new OpenFileDialog { Title = ProfileText("import"), Filter = ProfileFilter };
            if (picker.ShowDialog() != true) return;
            var path = picker.FileName;
            var name = await AskProfileNameAsync("import", _profiles.SuggestImportName(path));
            if (name == null) return;
            await ActivateProfileAsync(await _profiles.ImportAsync(path, name));
        });

    private async void ExportProfile_Click(object? sender, RoutedEventArgs e) =>
        await RunProfileActionAsync(async () =>
        {
            if (_isDirty) { await ShowErrorAsync(ProfileText("saveFirst")); return; }
            var name = _profileBox!.SelectedItem as string ?? _profiles.Active;
            var picker = new SaveFileDialog { Title = ProfileText("export"), Filter = ProfileFilter,
                DefaultExt = ".ztmzprofile", FileName = name + ".ztmzprofile" };
            if (picker.ShowDialog() != true) return;
            var path = picker.FileName;
            await _profiles.ExportAsync(name, path);
        });
}
