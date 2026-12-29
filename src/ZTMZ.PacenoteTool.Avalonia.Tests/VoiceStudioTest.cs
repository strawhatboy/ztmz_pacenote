using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.Styling;
using FluentAvalonia.UI.Controls;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Views;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public sealed class VoiceStudioTest
{
    [AvaloniaTheory]
    [InlineData("view")]
    [InlineData("copy")]
    [InlineData("move")]
    [InlineData("new")]
    public async Task UsageNoticeGuardsOnlyWorkOnAnExistingPack(string action)
    {
        if (I18NLoader.Instance.Resources is null)
            I18NLoader.Instance.Initialize([Path.Combine(AppContext.BaseDirectory, "resources", "lang")]);
        var app = global::Avalonia.Application.Current!;
        var theme = new FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var owner = new Window { Width = 920, Height = 550 };
        try
        {
            var library = new CoDriverView();
            owner.Content = library;
            owner.Show();
            var link = library.FindControl<Button>("VoiceUsageLink")!;
            var projects = new VoiceProjectList(library, new StackPanel(), _ => Assert.Fail("Cancelled project opened."));
            // Even a missing source should not be read before the user confirms.
            var pending = action switch
            {
                "copy" => projects.CreateAsync("missing-package"),
                "move" => projects.ConvertAsync("missing-package"),
                "new" => projects.CreateAsync(null),
                _ => null
            };
            if (action == "view") link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = Assert.Single(owner.GetVisualDescendants().OfType<FAContentDialog>());
            if (action == "new")
            {
                Assert.IsType<VoiceForm>(dialog.Content);
            }
            else
            {
                var body = Assert.IsType<TextBlock>(dialog.Content);
                Assert.Equal(TextWrapping.Wrap, body.TextWrapping);
                Assert.Equal(StudioUI.T("usageTitle"), dialog.Title);
                Assert.Equal(FAContentDialogButton.Close, dialog.DefaultButton);
                Assert.Contains("ZTMZ", body.Text);
                var notice = StudioUI.T("usageNotice");
                Assert.Equal(action == "view" ? notice : notice + "\n\n" + StudioUI.T(action + "Ask"), body.Text);
                Assert.Equal(action == "view" ? "" : StudioUI.T(action), dialog.PrimaryButtonText);
                Assert.Equal(StudioUI.T(action == "view" ? "close" : "cancel"), dialog.CloseButtonText);
            }
            dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, dialog.CloseButtonText))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (pending != null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
            else
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!link.IsEnabled) await Task.Delay(10, timeout.Token);
            }
        }
        finally
        {
            owner.Close();
            app.Styles.Remove(theme);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VoiceFormValidatesInsideTheOwnerBeforeAcceptingOrCancelling(bool accept)
    {
        var app = global::Avalonia.Application.Current!;
        var theme = new FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var owner = new Window { Width = 920, Height = 550 };
        try
        {
            owner.Show();
            var pending = VoiceForm.ShowForm(owner);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = Assert.Single(owner.GetVisualDescendants().OfType<FAContentDialog>());
            var form = Assert.IsType<VoiceForm>(dialog.Content);
            Assert.True(form.Bounds.Width >= 400, $"Form width was {form.Bounds.Width}");
            void Click(string label) => dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Click(dialog.PrimaryButtonText!);
            Assert.False(pending.IsCompleted);
            Assert.False(string.IsNullOrWhiteSpace(form.FindControl<TextBlock>("Validation")!.Text));

            form.FindControl<TextBox>("PackName")!.Text = "  My package  ";
            Click(accept ? dialog.PrimaryButtonText! : dialog.CloseButtonText!);
            var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            if (accept)
            {
                Assert.Equal("My package", result?.name);
                Assert.Equal("1.0.0", result?.version);
            }
            else Assert.Null(result);
        }
        finally
        {
            owner.Close();
            app.Styles.Remove(theme);
        }
    }

    [AvaloniaFact]
    public async Task DragAcrossRowsKeepsTheSelectedCallAndAcceptsFilesAcrossTheDetailsPanel()
    {
        var app = global::Avalonia.Application.Current!;
        var theme = new FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var editor = new VoiceEditor();
        var window = new Window { Width = 920, Height = 550, Content = editor };
        try
        {
            window.Show();
            var list = editor.FindControl<ListBox>("CueList")!;
            var first = new VoiceCue(1, "1_left", "Left", 0, ["1_left"]);
            var second = new VoiceCue(2, "1_right", "Right", 0, ["1_right"]);
            Assert.Equal("—", first.Count);
            second.Takes.Add(new VoiceTake("right.ogg"));
            Assert.Equal("1", second.Count);
            list.ItemsSource = new[] { first, second };
            list.SelectedIndex = 0;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            window.UpdateLayout();
            var halo = editor.FindControl<Border>("DropHighlight")!;
            var add = editor.FindControl<Button>("AddFiles")!;
            var panel = editor.FindControl<Border>("AudioPanel")!;
            Assert.True(DragDrop.GetAllowDrop(panel));
            Assert.True(editor.FindControl<StackPanel>("EmptyHint")!.IsVisible);
            using var files = new DataTransfer();
            files.Add(DataTransferItem.Create(DataFormat.File, () => throw new InvalidOperationException("Hover must not read files.")));
            DragDropEffects Hover(Control target)
            {
                var args = new DragEventArgs(DragDrop.DragOverEvent, files, target, default, KeyModifiers.None);
                target.RaiseEvent(args);
                return args.DragEffects;
            }

            Assert.Equal(DragDropEffects.Copy, Hover((Control)list.ContainerFromIndex(1)!));
            Assert.Same(first, list.SelectedItem);
            Assert.Equal(DragDropEffects.Copy, Hover(add));
            Assert.Equal(1d, halo.Opacity);
            Assert.Equal(DragDropEffects.Copy, Hover(panel));
            Assert.Same(first, list.SelectedItem);
            list.SelectedIndex = 1;
            Assert.False(editor.FindControl<StackPanel>("EmptyHint")!.IsVisible);
            Assert.Equal(DragDropEffects.Copy, Hover(editor.FindControl<StackPanel>("Takes")!));
            list.SelectedIndex = -1;
            Assert.Equal(DragDropEffects.None, Hover(panel));
            Assert.Equal(0d, halo.Opacity);
        }
        finally
        {
            window.Close();
            app.Styles.Remove(theme);
        }
    }

    [AvaloniaFact]
    public void ProjectCardShowsIdentityAndCoverageWithOptionalAuthor()
    {
        var card = new VoiceProjectCard();
        var info = new CoDriverPackageInfo
        {
            name = "Sample", language = "English", version = "1.0", description = "Stage notes",
            integrity_simple = .75f, integrity_normal = .5f
        };
        card.ShowProject(info);
        var summary = card.FindControl<VoiceCardSummary>("Summary")!;
        Assert.Equal("Sample", summary.FindControl<TextBlock>("ProjectTitle")!.Text);
        Assert.Equal("Stage notes", summary.FindControl<TextBlock>("Details")!.Text);
        Assert.Equal("75%", summary.FindControl<TextBlock>("SimplePercent")!.Text);
        Assert.Equal("50%", summary.FindControl<TextBlock>("NormalPercent")!.Text);
        Assert.Equal("0%", summary.FindControl<TextBlock>("ComplexPercent")!.Text);
        var overall = summary.FindControl<VoiceCoverageBadge>("OverallCoverage")!;
        Assert.Equal(info.Coverage.Percent, overall.FindControl<TextBlock>("CoveragePercent")!.Text);
        Assert.Equal(3, Grid.GetColumn(overall));
        info.author = "Sam";
        card.ShowProject(info);
        Assert.Equal("Sam  ·  Stage notes", summary.FindControl<TextBlock>("Details")!.Text);
    }

    [AvaloniaFact]
    public async Task EditorCanDisplayAllComplexities()
    {
        var app = global::Avalonia.Application.Current!;
        var theme = new FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var editor = new VoiceEditor();
        var window = new Window { Width = 920, Height = 550, Content = editor };
        try
        {
            window.Show();
            var list = editor.FindControl<ListBox>("CueList")!;
            list.ItemsSource = new[] { new VoiceCue(1, "1_left", "左一", 0, ["1_left"]) };
            list.SelectedIndex = 0;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal("左一", editor.FindControl<TextBlock>("CueTitle")!.Text);
            Assert.Equal(4, editor.FindControl<ComboBox>("Level")!.ItemCount);
            Assert.True(list.Bounds.Height > 200);
        }
        finally
        {
            window.Close();
            app.Styles.Remove(theme);
        }
    }
}
