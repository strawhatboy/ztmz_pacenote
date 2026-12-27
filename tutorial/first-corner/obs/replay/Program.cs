// Render the production page in memory. No navigation, replay catalogue, OBS or game connection.
using System.Globalization;
using System.IO;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;
using ZTMZ.PacenoteTool.WpfGUI.Views;

class Program
{
    [STAThread]
    static void Main()
    {
        // Keep every generated asset next to the project, independent of the caller's cwd.
        Directory.SetCurrentDirectory(Path.GetFullPath("../../..", AppContext.BaseDirectory));
        if (!File.Exists("ReplaySample.csproj")) throw new DirectoryNotFoundException("Expected the replay sample project.");
        var src = Path.GetFullPath("../../../../src");
        var bin = Path.Combine(src, "ZTMZ.PacenoteTool.WpfGUI/bin/Debug/net10.0-windows");
        var isolated = Path.GetFullPath("sample");
        Directory.CreateDirectory(isolated);
        Environment.SetEnvironmentVariable("ZTMZ_DATA_HOME", isolated);
        AssemblyLoadContext.Default.Resolving += (context, asm) =>
        {
            var file = Path.Combine(bin, asm.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        var app = new Application();
        app.Resources = (ResourceDictionary)XamlReader.Parse("""
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml">
              <ResourceDictionary.MergedDictionaries>
                <ui:ThemesDictionary Theme="Light"/>
                <ui:ControlsDictionary/>
              </ResourceDictionary.MergedDictionaries>
            </ResourceDictionary>
            """);
        app.Resources["AppFontFamily"] = new FontFamily("Segoe UI");
        app.Resources["AppFontSize"] = 12d;
        app.Resources["AppSubtitleFontSize"] = 20d;
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(Color.FromRgb(0,103,192),
            Wpf.Ui.Appearance.ApplicationTheme.Light);
        foreach (var lang in new[] { "zh-cn", "en-us" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(lang);
            var dict = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            void Load(JsonElement node, string prefix)
            {
                foreach (var entry in node.EnumerateObject())
                {
                    var key = prefix + entry.Name;
                    if (entry.Value.ValueKind == JsonValueKind.Object) Load(entry.Value, key + ".");
                    else if (entry.Value.ValueKind == JsonValueKind.String)
                        app.Resources[key] = dict[key] = entry.Value.GetString();
                }
            }
            using var strings = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(src, $"ZTMZ.PacenoteTool.I18N/lang/{lang}.json")));
            Load(strings.RootElement, "");
            I18NLoader.Instance.CurrentCulture = dict;
            var vm = new ReplayPageVM(null, null, null, null) { CurrentGameName = "Dirt Rally 2.0" };
            vm.Replays.Add(new ReplayModel
            {
                Id = 1, Available = true, HasVideo = true,
                Car = "Ford Fiesta R5", Car_class = "R5",
                Track = "US_ New England_ Fury Lake Depart",
                Date = new DateTime(2026, 12, 20, 14, 30, 0, DateTimeKind.Local),
                Finish_time = 219.625f
            });
            var page = new ReplayPage(vm);
            var panel = (Grid)page.Content;
            page.Content = null;
            panel.Resources.MergedDictionaries.Add(page.Resources);
            panel.DataContext = page;
            panel.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            var view = new Border
            {
                Padding = new Thickness(16), Child = panel, UseLayoutRounding = true,
                Background = new SolidColorBrush(Color.FromRgb(248,249,250))
            };
            const int w = 1420, h = 240;
            view.Measure(new Size(w,h));
            view.Arrange(new Rect(0,0,w,h));
            view.UpdateLayout();
            var wait = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            timer.Tick += (_, _) => { timer.Stop(); wait.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(wait);
            view.UpdateLayout();
            const int scale = 2;
            var map = new RenderTargetBitmap(w*scale,h*scale,96*scale,96*scale,PixelFormats.Pbgra32);
            map.Render(view);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(map));
            using var file = File.Create($"list-{lang[..2]}.png");
            png.Save(file);
            void Inspect(DependencyObject parent)
            {
                if (parent is Wpf.Ui.Controls.Button b && b.ActualWidth > 0 && b.ActualHeight > 0)
                {
                    Point pos = b.TranslatePoint(new Point(),view);
                    Console.WriteLine($"{lang} {b.ToolTip} {pos.X*scale},{pos.Y*scale} {b.ActualWidth*scale}x{b.ActualHeight*scale}");
                }
                for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); ++n)
                    Inspect(VisualTreeHelper.GetChild(parent,n));
            }
            Inspect(view);
        }
    }
}
