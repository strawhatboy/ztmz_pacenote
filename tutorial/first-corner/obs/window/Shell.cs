// Render MainWindow.xaml in a hidden WPF host without startup services, tray, or network.
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using ZTMZ.PacenoteTool.Base;
using UI = Wpf.Ui.Controls;

internal sealed class Shell : IDisposable, IServiceProvider
{
    static string Wpf => Path.Combine(SourceRoot, "ZTMZ.PacenoteTool.WpfGUI");
    public static string SourceRoot { get; private set; }

    static Application App => Application.Current;
    public static void Initialize(string project, string relative)
    {
        Directory.SetCurrentDirectory(Path.GetFullPath("../../..", AppContext.BaseDirectory));
        if (!File.Exists(project)) throw new DirectoryNotFoundException(project);
        SourceRoot = Path.GetFullPath(relative);
        var home = Path.GetFullPath(Path.Combine("work", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("ZTMZ_DATA_HOME", home);
        AssemblyLoadContext.Default.Resolving += (ctx, asm) =>
        {
            var file = Path.Combine(Wpf, "bin/Debug/net10.0-windows", asm.Name + ".dll");
            return File.Exists(file) ? ctx.LoadFromAssemblyPath(file) : null;
        };
        if (!Path.GetFullPath(Config.USER_CONFIG_FILE).StartsWith(home + Path.DirectorySeparatorChar))
            throw new InvalidOperationException("The isolated tutorial profile is required.");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
        app.Resources["AppBodyStrongFontSize"] = 14d;
        global::Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(Color.FromRgb(0, 103, 192),
            global::Wpf.Ui.Appearance.ApplicationTheme.Light);
    }
    public static void Language(string code)
    {
        string lang = code == "zh" ? "zh-cn" : "en-us";
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Load(JsonElement node, string prefix)
        {
            foreach (var entry in node.EnumerateObject())
            {
                var key = prefix + entry.Name;
                if (entry.Value.ValueKind == JsonValueKind.Object) Load(entry.Value, key + ".");
                else if (entry.Value.ValueKind == JsonValueKind.String)
                    App.Resources[key] = dict[key] = entry.Value.GetString();
            }
        }
        using var strings = JsonDocument.Parse(File.ReadAllText(Path.Combine(SourceRoot, $"ZTMZ.PacenoteTool.I18N/lang/{lang}.json")));
        Load(strings.RootElement, "");
        I18NLoader.Instance.CurrentCulture = dict;
    }
    public static string T(string key) => (string)App.Resources[key];

    readonly Window source;
    readonly UI.NavigationView nav;
    public readonly Grid Root;
    readonly Dictionary<string, UI.NavigationViewItem> buttons = [];
    readonly Dictionary<Type, FrameworkElement> pages = [];
    public object GetService(Type t) => pages.GetValueOrDefault(t);
    public readonly int W, H;

    public Shell(int width = 1400, int height = 900)
    {
        W = width; H = height;
        // Use the production visual tree directly. Only code-behind hooks and
        // the startup trigger are omitted from this noninteractive render.
        var doc = XElement.Load(Path.Combine(Wpf, "Views/MainWindow.xaml"));
        XNamespace p = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var grid = doc.Element(p + "Grid");
        foreach (var attribute in doc.Attributes().Where(a => a.IsNamespaceDeclaration))
            grid.Add(new XAttribute(attribute));
        foreach (var attr in grid.DescendantsAndSelf().Attributes().Where(a =>
            a.Name.LocalName is "MouseLeftButtonDown" or "TextChanged" or "GotKeyboardFocus"
            or "PreviewKeyDown" or "SelectionChanged").ToList()) attr.Remove();
        var text = grid.ToString().Replace("pack://application:,,,/Assets/app.ico",
            new Uri(Path.Combine(Wpf, "Assets/app.ico")).AbsoluteUri);
        App.Resources["SearchVisibility"] = new BooleanToVisibilityConverter();
        Root = (Grid)XamlReader.Parse(text);

        Root.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Root.SetResourceReference(TextBlock.FontFamilyProperty, "AppFontFamily");
        Root.SetResourceReference(TextBlock.FontSizeProperty, "AppFontSize");
        Root.Background = new SolidColorBrush(Color.FromRgb(237, 244, 249));
        Root.UseLayoutRounding = true;
        Root.Width = width; Root.Height = height;
        nav = (UI.NavigationView)Root.FindName("RootNavigation");
        nav.SetServiceProvider(this);
        var menu = new ObservableCollection<object>();
        var footer = new ObservableCollection<object>();
        // Read the current menu order, page types, icons and translation keys from the live source.
        string code = File.ReadAllText(Path.Combine(Wpf, "ViewModels/MainWindowVM.cs"));
        foreach (Match match in Regex.Matches(code,
            @"Icon = new SymbolIcon \{ Symbol = SymbolRegular\.(\w+) \},\s+TargetPageType = typeof\(Views\.(\w+)\)[^;]+;\s+\w+\.SetResourceReference\(NavigationViewItem.ContentProperty, ""tabs\.(\w+)""\);"))
        {
            var key = match.Groups[3].Value;
            var type = typeof(ZTMZ.PacenoteTool.WpfGUI.Views.ReplayPage).Assembly.GetType(
                "ZTMZ.PacenoteTool.WpfGUI.Views." + match.Groups[2].Value, true);
            var item = new UI.NavigationViewItem
            {
                Icon = new UI.SymbolIcon { Symbol = Enum.Parse<UI.SymbolRegular>(match.Groups[1].Value) },
                TargetPageType = type
            };
            item.SetResourceReference(UI.NavigationViewItem.ContentProperty, "tabs." + key);
            buttons.Add(key, item);
            (key is "user" or "about" ? footer : menu).Add(item);
        }
        if (menu.Count < 9 || footer.Count != 2) throw new Exception("MainWindow menu changed.");
        Root.DataContext = new
        {
            ViewModel = new
            {
                NavigationItems = menu,
                NavigationFooter = footer,
                NoSettingsResults = false,
                Title = "ZTMZ Next Generation Pacenote Tool"
            }
        };
        source = new Window
        {
            Width = width + 16,
            Height = height + 16,
            Top = -30000,
            Left = -30000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            WindowStyle = WindowStyle.None,
            Content = Root
        };
        source.Show();
        Pump(80);
    }

    public static IEnumerable<T> Nodes<T>(DependencyObject target) where T : DependencyObject
    {
        if (target is T item) yield return item;
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(target); n++)
            foreach (var e in Nodes<T>(VisualTreeHelper.GetChild(target, n))) yield return e;
    }
    public static FrameworkElement Body(Page page)
    {
        var panel = (FrameworkElement)page.Content;
        page.Content = null;
        panel.Resources.MergedDictionaries.Add(page.Resources);
        panel.DataContext = page;
        panel.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        return panel;
    }
    public void Open(string key, FrameworkElement panel)
    {
        var type = buttons[key].TargetPageType;
        pages[type] = panel;
        if (!nav.Navigate(type)) throw new Exception($"Could not navigate to {key}.");
        Pump(400);
    }
    public void Next(Type type, string label, FrameworkElement panel)
    {
        pages[type] = panel;
        panel.SetResourceReference(UI.NavigationView.HeaderContentProperty, label);
        if (!nav.NavigateWithHierarchy(type)) throw new Exception($"Could not navigate to {type}.");
        Pump(400);
    }
    public void Pump(int ms)
    {
        Root.Measure(new Size(W, H));
        Root.Arrange(new Rect(0, 0, W, H));
        Root.UpdateLayout();
        var wait = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); wait.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(wait);
        Root.UpdateLayout();
    }
    public int[] Bounds(FrameworkElement item)
    {
        var p = item.TranslatePoint(new Point(), Root);
        return new[] { p.X, p.Y, item.ActualWidth, item.ActualHeight }.Select(n => (int)Math.Round(n)).ToArray();
    }
    public int[] Menu(string key) => Bounds(buttons[key]);
    public void Save(string name)
    {
        Pump(45);
        var map = new RenderTargetBitmap(W * 2, H * 2, 192, 192, PixelFormats.Pbgra32);
        map.Render(Root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(map));
        using var file = File.Create(name + ".png");
        png.Save(file);
    }
    public void Dispose() => source.Close();
}
