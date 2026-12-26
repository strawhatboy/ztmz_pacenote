using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using Dialog = Wpf.Ui.Controls.MessageBox;

namespace ZTMZ.PacenoteTool.WpfGUI.Services;

internal static class GameAccessDialog
{
    internal const string RestartArgument = "--wait-for-ztmz-exit";
    private static string Text(string key) => I18NLoader.Instance[key];
    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    internal static async Task ShowAsync(GameSetupPrompt prompt, Func<bool> current)
    {
        if (!current()) return;
        var canRestart = GameSetupPrompt.CanRestartElevated(prompt.ProcessIssue);
        var content = new StackPanel { Width = 420 };
        if (prompt.ProcessIssue == PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED)
            content.Children.Add(Paragraph(prompt.Message));
        else
        {
            content.Children.Add(Paragraph(Text(GameSetupPrompt.PrerequisiteLabelKey(prompt.ProcessIssue.ToString()!))));
            if (canRestart)
            {
                var instruction = Paragraph(Text("gameAccess.continue"));
                instruction.Margin = new Thickness(0, 12, 0, 0);
                content.Children.Add(instruction);
            }
            content.Children.Add(new Expander
            {
                Header = Text("gameAccess.how"),
                Margin = new Thickness(0, 14, 0, 0),
                IsExpanded = !canRestart,
                Content = Paragraph(Text("gameAccess.normal"))
            });
        }

        var choice = await new Dialog
        {
            Title = prompt.Title,
            Content = new ScrollViewer { Content = content, MaxHeight = 370, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = canRestart ? Text("gameAccess.restart") : string.Empty,
            CloseButtonText = Text(canRestart ? "dialog.common.btn_cancel" : "dialog.common.btn_ok")
        }.ShowDialogAsync();
        if (!canRestart || choice != Wpf.Ui.Controls.MessageBoxResult.Primary || !current()) return;

        try
        {
            var path = Environment.ProcessPath ?? throw new FileNotFoundException();
            if (!string.Equals(Path.GetFileNameWithoutExtension(path), typeof(App).Assembly.GetName().Name,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected apphost");
            // The replacement can open the replay database as soon as the current instance exits.
            // WPF does not wait for asynchronous Exit handlers.
            await App.GetService<ReplayCatalogService>()!.FlushPendingSavesAsync();
            if (!current() || !StartReplacement(path, Process.Start)) return;
        }
        catch (Exception error)
        {
            NLog.LogManager.GetCurrentClassLogger().Error(error, "ZTMZ restart failed");
            await new Dialog
            {
                Title = prompt.Title,
                Content = Paragraph(Text("gameAccess.failed") + "\n\n" + Text("gameAccess.normal")),
                CloseButtonText = Text("dialog.common.btn_ok")
            }.ShowDialogAsync();
            return;
        }
        App.RequestExplicitShutdown();
        Application.Current.Shutdown();
    }

    internal static bool StartReplacement(string path, Func<ProcessStartInfo, Process?> start)
    {
        // Only relaunch this apphost. Never forward command lines, game paths or startup helpers.
        try
        {
            using var child = start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = RestartArgument,
                WorkingDirectory = AppContext.BaseDirectory
            }) ?? throw new InvalidOperationException("Unable to start ZTMZ");
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // UAC cancelled
    }
}
