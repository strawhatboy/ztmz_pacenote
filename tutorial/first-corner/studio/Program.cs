// Run once per language with dotnet run --project StudioSample.csproj -- zh (or en).
// No live user data, network, audio, or game. Use the bundled database and a local sample clip.
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ZTMZ.PacenoteTool.Base;
using ScriptResource = ZTMZ.PacenoteTool.Base.Script.ScriptResource;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;
using ZTMZ.PacenoteTool.WpfGUI.Views;
using UI = Wpf.Ui.Controls;

class Program
{
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1 || args[0] is not ("zh" or "en")) throw new ArgumentException("Specify zh or en.");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Shell.Initialize("StudioSample.csproj", "../../../src");
            Shell.Language(args[0]);
            I18NLoader.Instance.CurrentCultureName = args[0] == "zh" ? "zh-cn" : "en-us";
            string db = Path.Combine(Shell.SourceRoot, "ZTMZ.PacenoteTool.Base/data.zdb");
            File.Copy(db, AppLevelVariables.Instance.GetPath("data.zdb"));
            Task.Run(() => ScriptResource.Instance.LoadData()).GetAwaiter().GetResult();
            Capture(args[0]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void Capture(string lang)
    {
        var bounds = new Dictionary<string, Dictionary<string, int[]>>();
        using var win = new Shell();
        var vm = new VoicePageVM(null, null, null, null, null);
        var pack = new CodriverPackageUpdateFile
        {
            Name = "Default (微软xiaoyi)",
            Version = "1.0.2",
            OriginalVersion = "1.0.2",
            Language = "普通话",
            Gender = "F",
            IsAvailable = true,
            NeedUpdate = false,
            NeedDownload = false,
            Description = "xiaoyi TTS生成的语音包，剪辑 by 草帽不是猫",
            Integrity_simple = 1,
            Integrity_normal = 1,
            Integrity_complex = 1
        };
        vm.VoicePackages.Add(pack);
        var page = new VoicePage(vm);
        var body = Shell.Body(page);
        win.Open("voices", body);
        void CapturePage(string state)
        {
            win.Save(lang + "-" + state);
            var pos = bounds[state] = new()
            {
                ["menu"] = win.Menu("voices"),
                ["new"] = win.Bounds((FrameworkElement)page.FindName("NewVoicePackage"))
            };
            if (state == "done")
            {
                var card = Shell.Nodes<VoiceProjectCard>(body).Single();
                pos["card"] = win.Bounds(card);
                pos["export"] = win.Bounds((FrameworkElement)card.FindName("ExportPackage"));
                pos["edit"] = win.Bounds((FrameworkElement)card.FindName("EditProject"));
            }
        }
        CapturePage("voices");
        var form = new VoiceForm();
        var name = (TextBox)form.FindName("PackName");
        var language = (ComboBox)form.FindName("LanguageBox");
        var version = (TextBox)form.FindName("VersionBox");
        ((ComboBox)form.FindName("Gender")).SelectedIndex = 0;
        language.Text = Shell.T("studio.defaultLanguage");
        version.Text = "1.0.0";
        var host = (UI.ContentDialogHost)win.Root.FindName("RootContentDialog");
        var dialog = new UI.ContentDialog(host)
        {
            Title = Shell.T("studio.new"),
            Content = form,
            DialogMaxWidth = 600,
            DialogMaxHeight = 700,
            DefaultButton = UI.ContentDialogButton.Primary,
            PrimaryButtonText = Shell.T("studio.create"),
            CloseButtonText = Shell.T("studio.cancel")
        };
        var modal = dialog.ShowAsync();
        win.Pump(490);
        void CaptureForm(string state)
        {
            win.Save(lang + "-" + state);
            var primary = Shell.Nodes<ButtonBase>(dialog).First(b => b.Content as string == Shell.T("studio.create"));
            bounds[state] = new()
            {
                ["dialog"] = win.Bounds(dialog),
                ["name"] = win.Bounds(name),
                ["language"] = win.Bounds(language),
                ["version"] = win.Bounds(version),
                ["create"] = win.Bounds(primary)
            };
        }
        CaptureForm("blank");
        foreach (var i in Enumerable.Range(1, 5))
        {
            name.Text = "Rally"[..i];
            name.CaretIndex = i;
            CaptureForm(i == 5 ? "name" : "name-" + i);
        }
        language.Text = "普通话";
        CaptureForm("form");
        if (!(bool)typeof(VoiceForm).GetMethod("TrySubmit", Private).Invoke(form, null))
            throw new Exception("Invalid sample pack.");
        var info = (CoDriverPackageInfo)typeof(VoiceForm).GetField("_result", Private).GetValue(form);
        dialog.Hide(UI.ContentDialogResult.Primary);
        win.Pump(350);
        if (!modal.IsCompleted || dialog.IsVisible) throw new Exception("Voice dialog did not close.");
        var projects = new VoiceProjects(AppLevelVariables.Instance);
        var project = projects.Create(info);
        var rows = typeof(VoicePage).GetProperty("Projects", Private).GetValue(page);
        rows.GetType().GetMethod("Refresh").Invoke(rows, null);
        var editor = new VoiceEditor();
        string listened = null;
        typeof(VoiceEditor).GetMethod("Start", Private).Invoke(editor, [project, (Action<string>)(p => listened = p), (Action)(() => { })]);
        win.Next(typeof(VoiceEditorPage), "studio.editor", editor);
        var query = (TextBox)editor.FindName("Query");
        var list = (ListBox)editor.FindName("CueList");
        var missing = (CheckBox)editor.FindName("Missing");
        var add = (Button)editor.FindName("AddFiles");
        var takes = (StackPanel)editor.FindName("Takes");
        ButtonBase Button(string key) => Shell.Nodes<ButtonBase>(editor).First(b => b.Content as string == Shell.T(key));
        void CaptureEditor(string state)
        {
            win.Pump(65);
            win.Save(lang + "-" + state);
            var pos = bounds[state] = new()
            {
                ["query"] = win.Bounds(query),
                ["list"] = win.Bounds(list),
                ["missing"] = win.Bounds(missing),
                ["done"] = win.Bounds(Button("studio.done")),
                ["add"] = win.Bounds(add),
                ["panel"] = win.Bounds((FrameworkElement)editor.FindName("AudioPanel")),
                ["title"] = win.Bounds((FrameworkElement)editor.FindName("CueTitle")),
                ["token"] = win.Bounds((FrameworkElement)editor.FindName("Token"))
            };
            if (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is FrameworkElement row)
                pos["row"] = win.Bounds(row);
            if (takes.Children.Count > 0)
            {
                pos["take"] = win.Bounds((FrameworkElement)takes.Children[0]);
                pos["preview"] = win.Bounds(Button("voicePackageDetails.listen"));
            }
        }
        CaptureEditor("editor");
        var target = project.Cues.Single(c => c.Token == "3_left");
        Console.WriteLine($"{lang} name {target.Label}, primary {target.Token}");
        var search = lang == "zh" ? "左三" : "3_left";
        for (int i = 1; i <= search.Length; i++)
        {
            query.Text = search[..i];
            CaptureEditor(i == search.Length ? "search" : "search-" + i);
        }
        if (list.SelectedItem as VoiceCue != target) throw new Exception("Search did not select the expected cue.");
        string clip = Path.GetFullPath("../../ch05/downloaded-zh/3_left.ogg");
        project.Add([(target, clip)]);
        ((TextBlock)editor.FindName("StatusLine")).Text = string.Format(Shell.T("studio.added"), 1);
        typeof(VoiceEditor).GetMethod("UpdateView", Private).Invoke(editor, null);
        CaptureEditor("added");
        Button("voicePackageDetails.listen").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (listened != target.Takes.Single().Path) throw new Exception("Preview didn't use the imported clip.");
        query.Text = "";
        CaptureEditor("cleared");
        missing.IsChecked = true;
        missing.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        CaptureEditor("missing");
        if (list.Items.Contains(target)) throw new Exception("Completed cue incorrectly listed as missing.");
        rows.GetType().GetMethod("Refresh").Invoke(rows, null);
        win.Open("voices", body);
        CapturePage("done");
        File.WriteAllText(lang + "-layout.json", JsonSerializer.Serialize(bounds));
        Console.WriteLine(lang + " ready");
    }
}
