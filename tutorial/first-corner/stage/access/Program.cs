// Run python render.py. No live game, tray, elevation, audio or user configuration.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Views;
using UI = Wpf.Ui.Controls;

partial class Program
{
    const int Scale = 2;
    const string GameName = "Dirt Rally 2.0";
    const PrerequisitesCheckResultCode Issue = PrerequisitesCheckResultCode.GAME_ELEVATED;
    static string Status => Text(GameSetupPrompt.PrerequisiteLabelKey(Issue.ToString()));
    static readonly CoDriverPackageInfo Voice = new() { name = "Serena 普通话 [修正版试听]", gender = "F", language = "普通话", version = "0.3.0" };
    static readonly AudioOutputDeviceInfo Audio = new("sample", "Speakers", true);
    [STAThread]
    static int Main()
    {
        try
        {
            Shell.Initialize("AccessSample.csproj", "../../../../src");
            foreach (string lang in new[] { "zh", "en" })
            {
                Shell.Language(lang);
                I18NLoader.Instance.CurrentCultureName = lang == "zh" ? "zh-cn" : "en-us";
                Capture(lang);
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    // The real HomePage is bound to fixed fixture values. Selection changes
    // here cannot start a game or the production diagnostics service.
    sealed class Home
    {
        public bool IsGameRunning => true;
        public bool IsGameInitialized => false;
        public bool IsGameInitializedFailed => true;
        public bool IsGameInitializeInProgress => false;
        public bool IsRacing => false;
        public bool IsGameSettingsUnlocked => false;
        public string GameInitializeFailureMessage => Status;
        public bool InfoBarIsOpen { get; set; }
        public bool AutoInitializeGame { get; set; } = true;
        public bool IsHudEnabled { get; set; } = true;
        public double PlaybackGainDb { get; set; }
        public string PlaybackGainText => "0.0 dB";
        public double PlaybackSpeed { get; set; } = 1;
        public double PlaybackAdjustSeconds { get; set; } = .5;
        public int FactorToRemoveSpaceFromAudioFiles { get; set; }
        public int IntercomEffect { get; set; }
        public string CurrentTrack => "";
        public object SelectedGame { get; set; } = new
        {
            Game = new { Description = GameName },
            Image = new BitmapImage(new Uri(Path.Combine(Shell.SourceRoot, "ZTMZ.PacenoteTool.Codemasters/dirtrally2.jpg")))
        };
        public object[] Games => [SelectedGame];
        public CoDriverPackageInfo[] CodriverPackageInfos => [Voice];
        public CoDriverPackageInfo SelectedCodriver { get; set; } = Voice;
        public AudioOutputDeviceInfo[] OutputDevices => [Audio];
        public AudioOutputDeviceInfo SelectedOutputDevice { get; set; } = Audio;
        public object Diagnostics { get; } = new
        {
            HasProcessIssue = true,
            GameName,
            GameStatusBrush = Brushes.IndianRed,
            PrerequisiteStatus = Status,
            TransportStatusLabel = "UDP",
            UdpStatus = Text("diagnostics.notApplicable"),
            UdpStatusBrush = Brushes.Gray,
            AudioStatus = Audio.Name,
            AudioActivity = Voice.name,
            AudioStatusBrush = Brushes.ForestGreen,
            WebDashboardStatus = Text("diagnostics.stopped"),
            WebDashboardStatusBrush = Brushes.Gray
        };
    }

    static void Capture(string lang)
    {
        using var shell = new Shell();
        var home = Shell.Body(new HomePage(null));
        home.DataContext = new { ViewModel = new Home() };
        shell.Open("home", home);
        shell.Pump(550);
        shell.Save(lang + "-home");
        var info = Shell.Nodes<UI.InfoBar>(home).First(b => b.Message == Status);
        // Fail the capture if the action is missing from the rendered page.
        var help = Shell.Nodes<ButtonBase>(home).Single(b => b.Content as string == Text("gameAccess.help") && b.IsVisible && b.ActualWidth > 0);
        var bounds = new Dictionary<string, int[]>
        {
            ["warning"] = shell.Bounds(info),
            ["help"] = shell.Bounds(help),
        };
        Console.WriteLine(lang + " Home ready.");
        Dialog(shell, lang, bounds);
        var json = JsonSerializer.Serialize(bounds);
        File.WriteAllText(lang + "-layout.json", json);
        Console.WriteLine(json);
    }

    static void Dialog(Shell shell, string lang, Dictionary<string, int[]> bounds)
    {
        // Only the dialog constructor and its display layout are compiled by render.py.
        // There is no handler for the choice, nor is there any call to ShowDialogAsync.
        Window dialog = CreateDialog(new GameSetupPrompt(GameName, Status) { ProcessIssue = Issue });
        dialog.ShowInTaskbar = false;
        dialog.ShowActivated = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = -30000; dialog.Top = -30000;
        dialog.Show();
        shell.Pump(415);
        var visual = (FrameworkElement)VisualTreeHelper.GetChild(dialog, 0);
        int w = (int)Math.Round(visual.ActualWidth), h = (int)Math.Round(visual.ActualHeight);
        int x = (shell.W - w) / 2, y = (shell.H - h) / 2;
        var restart = Shell.Nodes<ButtonBase>(visual).Single(b => b.Content as string == Text("gameAccess.restart"));
        bounds["dialog"] = [x, y, w, h];
        bounds["restart"] = Bounds(visual, restart, x, y);
        var shot = ImageOf(visual, w, h);
        Save(lang + "-prompt", shot);
        var drawing = new DrawingVisual();
        using (var g = drawing.RenderOpen())
        {
            g.DrawImage(ImageOf(shell.Root, shell.W, shell.H), new Rect(0, 0, shell.W, shell.H));
            g.DrawImage(shot, new Rect(x, y, w, h));
        }
        Save(lang + "-dialog", ImageOf(drawing, shell.W, shell.H));
        dialog.Close();
        Console.WriteLine(lang + " Dialog ready.");
    }

    static int[] Bounds(FrameworkElement parent, FrameworkElement target, int offsetX, int offsetY)
    {
        var p = target.TranslatePoint(new Point(), parent);
        return new[] { offsetX + p.X, offsetY + p.Y, target.ActualWidth, target.ActualHeight }.Select(n => (int)Math.Round(n)).ToArray();
    }
    static BitmapSource ImageOf(Visual visual, int width, int height)
    {
        var bmp = new RenderTargetBitmap(width * Scale, height * Scale, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        return bmp;
    }
    static void Save(string name, BitmapSource bmp)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(name + ".png");
        png.Save(f);
    }
}
