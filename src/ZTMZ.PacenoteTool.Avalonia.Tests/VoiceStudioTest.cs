using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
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
