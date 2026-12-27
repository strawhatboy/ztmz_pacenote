// Render the full WPF Replay list and settings. Run dotnet run --project WindowSample.csproj.
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;
using ZTMZ.PacenoteTool.WpfGUI.Views;
using UI = Wpf.Ui.Controls;

class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            Shell.Initialize("WindowSample.csproj", "../../../../src");
            foreach (var lang in args.Length > 0 ? args : new[] { "zh", "en" })
            {
                if (lang is not ("zh" or "en")) throw new ArgumentException("Specify zh or en.");
                Shell.Language(lang);
                Capture(lang);
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    }

    static void Capture(string lang)
    {
        var bounds = new Dictionary<string, Dictionary<string, int[]>>();
        using (var editor = new Shell(lang == "zh" ? 1283 : 1308, 758))
        {
            var panel = new Border();
            editor.Open("scriptEditor", panel);
            editor.Save(lang + "-editor");
            bounds["editor"] = new() { ["menu"] = editor.Menu("scriptEditor"), ["panel"] = editor.Bounds(panel) };
        }
        using var win = new Shell();
        var vm = new ReplayPageVM(null, null, null, null) { CurrentGameName = "Dirt Rally 2.0" };
        vm.Replays.Add(new ReplayModel
        {
            Id = 1,
            Available = true,
            HasVideo = true,
            Car = "Ford Fiesta R5",
            Car_class = "R5",
            Track = "US_ New England_ Fury Lake Depart",
            Date = new DateTime(2026, 12, 20, 14, 30, 0, DateTimeKind.Local),
            Finish_time = 219.625f
        });
        var list = Shell.Body(new ReplayPage(vm));
        win.Open("replay", list);
        win.Save(lang + "-list");
        var buttons = Shell.Nodes<UI.Button>(list).ToArray();
        bounds["list"] = new()
        {
            ["menu"] = win.Menu("replay"),
            ["settings"] = win.Bounds(buttons.Single(b => (b.Content as string) == Shell.T("settings.subsection.replay"))),
            ["play"] = win.Bounds(buttons.First(b => (b.ToolTip as string) == Shell.T("settings.play")))
        };
        var body = new Border();
        win.Next(typeof(ReplaySettingsPage), "settings.subsection.replay", body);
        foreach (var state in new[] { "off", "replay", "obs", "password", "on" })
        {
            var isVideo = state is "obs" or "password" or "on";
            // Populate the actual page with fixture values without invoking the connection command.
            Config.Instance.ReplaySave = state != "off";
            Config.Instance.ReplayOBSSave = isVideo;
            Config.Instance.ReplayFFmpegPath = "";
            Config.Instance.ReplayOBSWebsocketUrl = "ws://localhost:4455";
            Config.Instance.ReplayOBSWebsocketPassword = state is "password" or "on" ? new string('x', 12) : "";
            var model = new ReplaySettingsPageVM(null, null, AppLevelVariables.Instance);
            var status = new ObsConnectionStatus(state == "on" ? ObsConnectionState.Connected : ObsConnectionState.Disconnected, "");
            typeof(ReplaySettingsPageVM).GetMethod("ApplyObsConnectionStatus", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(model, new object[] { status });
            body.Child = Shell.Body(new ReplaySettingsPage(model));
            win.Pump(290);
            win.Save(lang + "-" + state);
            var switches = Shell.Nodes<UI.ToggleSwitch>(body).ToArray();
            var info = bounds[state] = new()
            {
                ["menu"] = win.Menu("replay"),
                ["save"] = win.Bounds(switches[0]),
                ["video"] = win.Bounds(switches[1]),
                ["expander"] = win.Bounds(Shell.Nodes<Expander>(body).First())
            };
            if (isVideo)
            {
                info["test"] = win.Bounds(Shell.Nodes<UI.Button>(body).Single(
                    b => (b.Content as string) == Shell.T("replaySetup.test")));
                info["status"] = win.Bounds(Shell.Nodes<TextBlock>(body).First(t => t.Text == model.ObsConnectionStatus));
                info["url"] = win.Bounds(Shell.Nodes<UI.TextBox>(body).First(t => t.Text == model.ReplayOBSWebsocketUrl));
                info["password"] = win.Bounds(Shell.Nodes<UI.PasswordBox>(body).First());
            }
        }
        File.WriteAllText(lang + "-layout.json", JsonSerializer.Serialize(bounds));
        Console.WriteLine(lang + " ready.");
    }
}
