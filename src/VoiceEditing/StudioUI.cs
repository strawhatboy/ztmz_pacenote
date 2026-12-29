#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
#if AVALONIA_UI
using Avalonia;
using ActionControl = Avalonia.Controls.Button;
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
using ActionControl = System.Windows.Controls.Primitives.ButtonBase;
using StudioOwner = System.Windows.FrameworkElement;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Extensions;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;
using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;
using static ZTMZ.PacenoteTool.WpfGUI.Views.StudioUI;
namespace ZTMZ.PacenoteTool.WpfGUI.Views;
#endif

internal enum VoiceUsageAction { View, Copy, Move }

internal static class StudioUI
{
    public static string T(string key) => I18NLoader.Instance["studio." + key];

    public static Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 4) };
        BindAction(button, action);
        return button;
    }

    public static void BindAction(ActionControl button, Func<Task> action)
    {
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { await Prompt(button, error.Message, false); }
            finally { button.IsEnabled = true; }
        };
    }

    public static Task<bool> ShowUsageNoticeAsync(StudioOwner owner, VoiceUsageAction action = VoiceUsageAction.View)
    {
        var (question, primary) = action switch
        {
            VoiceUsageAction.Copy => (T("copyAsk"), T("copy")),
            VoiceUsageAction.Move => (T("moveAsk"), T("move")),
            _ => ("", "")
        };
        var notice = T("usageNotice");
        var content = WrappedText(question.Length == 0 ? notice : notice + "\n\n" + question);
        return ShowDialogAsync(owner, T("usageTitle"), content, primary);
    }

    private static TextBlock WrappedText(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 448 };

    public static async Task UninstallAsync(
        StudioOwner owner, string name, string path, string? selectedPath, Func<Task> uninstall)
    {
        static string Text(string key) => I18NLoader.Instance["voiceCatalog." + key];
        var title = Text("uninstall");
        Task ShowMessage(string key) => ShowDialogAsync(owner, title, WrappedText(Text(key)), "");
        if (!string.IsNullOrWhiteSpace(selectedPath) &&
            string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedPath)),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            await ShowMessage("switchFirst");
            return;
        }

        var question = string.Format(Text("uninstallAsk"), name);
        if (!await ShowDialogAsync(owner, title, WrappedText(question), title)) return;
        owner.IsEnabled = false;
        try { await uninstall(); }
        catch (CoDriverInUseException)
        {
            // The tray can change the active voice while the confirmation is open.
            await ShowMessage("switchFirst");
        }
        catch (Exception error)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(error, "Could not uninstall voice package {0}", name);
            await ShowMessage("uninstallFailed");
        }
        finally { owner.IsEnabled = true; }
    }

    public static Task<bool> Prompt(StudioOwner owner, string message, bool confirm = true) =>
        ShowDialogAsync(owner, T("editor"), message, confirm ? T("confirm") : "");

    private static async Task<bool> ShowDialogAsync(StudioOwner owner, string title, object content, string primary)
    {
        var close = T(primary.Length == 0 ? "close" : "cancel");
#if AVALONIA_UI
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = title, Content = content,
            PrimaryButtonText = primary,
            CloseButtonText = close,
            DefaultButton = FAContentDialogButton.Close
        });
        return await dialog.ShowAsync(TopLevel.GetTopLevel(owner)) == FAContentDialogResult.Primary;
#else
        return await App.GetService<IContentDialogService>().ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions
        {
            Title = title, Content = content,
            PrimaryButtonText = primary,
            CloseButtonText = close,
            DefaultButton = Wpf.Ui.Controls.ContentDialogButton.Close
        }) == ContentDialogResult.Primary;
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

public partial class VoiceForm : UserControl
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
        var form = new VoiceForm();
        form.PackName.Text = copy ? original!.name + " " + T("copyName") : original?.name ?? "";
        form.Author.Text = original?.author ?? "";
        form.Gender.SelectedIndex = original?.gender switch { "M" => 1, "F" => 2, _ => 0 };
        form.LanguageBox.Text = original?.language ?? T("defaultLanguage");
        form.VersionBox.Text = editing ? original!.version : "1.0.0";
        form.Homepage.Text = original?.homepage ?? "";
        form.DescriptionBox.Text = original?.description ?? "";
#if AVALONIA_UI
        var dialog = FaContentDialogFactory.Create();
        dialog.Width = 520;
        form.Width = 448;
        dialog.DefaultButton = FAContentDialogButton.Primary;
        dialog.PrimaryButtonClick += (_, args) => args.Cancel = !form.TrySubmit();
#else
        var dialog = new ContentDialog(App.GetService<IContentDialogService>().GetDialogHostEx()!)
        {
            DialogMaxWidth = 600,
            DialogMaxHeight = 700,
            DefaultButton = Wpf.Ui.Controls.ContentDialogButton.Primary
        };
        dialog.Closing += (_, args) =>
        {
            if (args.Result == ContentDialogResult.Primary)
                args.Cancel = !form.TrySubmit();
        };
#endif
        dialog.Title = T(editing ? "info" : "new");
        dialog.Content = form;
        dialog.PrimaryButtonText = T(editing ? "save" : "create");
        dialog.CloseButtonText = T("cancel");
#if AVALONIA_UI
        var accepted = await dialog.ShowAsync(TopLevel.GetTopLevel(owner)) == FAContentDialogResult.Primary;
#else
        var accepted = await dialog.ShowAsync() == ContentDialogResult.Primary;
#endif
        return accepted ? form._result : null;
    }

    private bool TrySubmit()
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
            return true;
        }
        catch (InvalidDataException ex)
        {
            Validation.Text = ex.Message;
            Validation.BringIntoView();
            return false;
        }
    }
}
