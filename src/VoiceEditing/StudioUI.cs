#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
#if AVALONIA_UI
using Avalonia;
using StudioOwner = Avalonia.Controls.Control;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Avalonia.Services;
using static ZTMZ.PacenoteTool.Avalonia.Views.StudioUI;
namespace ZTMZ.PacenoteTool.Avalonia.Views;
#else
using System.Windows;
using StudioOwner = System.Windows.FrameworkElement;
using System.Windows.Controls;
using System.Windows.Media;
using static ZTMZ.PacenoteTool.WpfGUI.Views.StudioUI;
namespace ZTMZ.PacenoteTool.WpfGUI.Views;
#endif

internal static class StudioUI
{
    public static string T(string key) => I18NLoader.Instance["studio." + key];

    public static Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 4) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { await Prompt(button, error.Message, false); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    public static async Task<bool> Prompt(StudioOwner owner, string message, bool confirm = true)
    {
#if AVALONIA_UI
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = T("editor"), Content = message,
            PrimaryButtonText = confirm ? T("confirm") : "",
            CloseButtonText = confirm ? T("cancel") : T("close")
        });
        return await dialog.ShowAsync(TopLevel.GetTopLevel(owner)) == FAContentDialogResult.Primary;
#else
        return await Task.FromResult(MessageBox.Show(message, T("editor"), confirm ?
            MessageBoxButton.OKCancel : MessageBoxButton.OK, confirm ? MessageBoxImage.Question :
            MessageBoxImage.Information) == MessageBoxResult.OK);
#endif
    }

    public static async Task<string[]> Pick(StudioOwner owner, bool many)
    {
#if AVALONIA_UI
        var files = await TopLevel.GetTopLevel(owner)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = many, FileTypeFilter = [new FilePickerFileType(T("audio")) { Patterns = Constants.SupportedAudioTypes.ToArray() }]
        });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
#else
        var picker = new Microsoft.Win32.OpenFileDialog { Multiselect = many,
            Filter = T("audio") + "|" + string.Join(";", Constants.SupportedAudioTypes) };
        return await Task.FromResult(picker.ShowDialog(Window.GetWindow(owner)) == true ? picker.FileNames : []);
#endif
    }

    public static async Task ExportProject(StudioOwner owner, VoiceProject project)
    {
        var name = Path.GetFileName(project.Info.Path) + "-" + project.Info.version + ".zpak";
#if AVALONIA_UI
        var file = await TopLevel.GetTopLevel(owner)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = name, DefaultExtension = "zpak", ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("ZTMZ") { Patterns = ["*.zpak"] }]
        });
        var target = file?.TryGetLocalPath();
#else
        var picker = new Microsoft.Win32.SaveFileDialog { FileName = name, Filter = "ZTMZ|*.zpak" };
        var target = picker.ShowDialog(Window.GetWindow(owner)) == true ? picker.FileName : null;
#endif
        if (target != null) await Task.Run(() => project.ExportAsync(target));
    }
}

public partial class VoiceForm : Window
{
    private CoDriverPackageInfo? _result;

    public VoiceForm()
    {
        InitializeComponent();
        LanguageBox.ItemsSource = new[] { "普通话", "粤语", "English", "Deutsch", "Español", "Français", "Italiano", "日本語", "한국어", "Português", "Русский" };
        Gender.ItemsSource = new[] { T("unspecified"), I18NLoader.Instance["misc.gender_male"], I18NLoader.Instance["misc.gender_female"] };
    }

    internal static async Task<CoDriverPackageInfo?> ShowForm(StudioOwner owner, CoDriverPackageInfo? original = null, bool copy = false)
    {
        bool editing = original != null && !copy;
        var form = new VoiceForm { Title = T(editing ? "info" : "new") };
        form.PackName.Text = copy ? original!.name + " " + T("copyName") : original?.name ?? "";
        form.Author.Text = original?.author ?? "";
        form.Gender.SelectedIndex = original?.gender switch { "M" => 1, "F" => 2, _ => 0 };
        form.LanguageBox.Text = original?.language ?? T("defaultLanguage");
        form.VersionBox.Text = editing ? original!.version : "1.0.0";
        form.Homepage.Text = original?.homepage ?? "";
        form.DescriptionBox.Text = original?.description ?? "";
        form.Submit.Content = T(editing ? "save" : "create");
#if AVALONIA_UI
        await form.ShowDialog((Window)TopLevel.GetTopLevel(owner)!);
#else
        form.Owner = Window.GetWindow(owner) ?? Application.Current?.MainWindow;
        form.ShowDialog();
        await Task.CompletedTask;
#endif
        return form._result;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        var info = new CoDriverPackageInfo
        {
            name = PackName.Text?.Trim() ?? "", language = LanguageBox.Text?.Trim() ?? "",
            gender = Gender.SelectedIndex switch { 1 => "M", 2 => "F", _ => "" },
            author = Author.Text?.Trim() ?? "", version = VersionBox.Text?.Trim() ?? "",
            homepage = Homepage.Text?.Trim() ?? "", description = DescriptionBox.Text?.Trim() ?? ""
        };
        try
        {
            VoiceProjects.Validate(info);
            _result = info;
            Close();
        }
        catch (Exception ex) { Validation.Text = ex.Message; }
    }
}
