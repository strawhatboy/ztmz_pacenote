using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FluentAvalonia.Styling;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Views;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public sealed class VoiceStudioTest
{
    [AvaloniaFact]
    public async Task EmptyMetadataStaysOpenAndEditorCanDisplayAllComplexities()
    {
        var app = global::Avalonia.Application.Current!;
        var theme = new FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var form = new VoiceForm();
        var editor = new VoiceEditor();
        var window = new Window { Width = 920, Height = 550, Content = editor };
        try
        {
            form.Show();
            form.FindControl<Button>("Submit")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(form.IsVisible);
            Assert.False(string.IsNullOrWhiteSpace(form.FindControl<TextBlock>("Validation")!.Text));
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
            form.Close();
            app.Styles.Remove(theme);
        }
    }
}
