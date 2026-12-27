// Offline tutorial fixture. The WPF page never loads, so there is no app startup,
// audio, game connection or user settings. WebView2 paints to a hidden HWND.
using System.Globalization;
using System.Data.Common;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Views;
using UI = Wpf.Ui.Controls;

class Program
{
    const int Width = 1120, Height = 620;
    const string Stage = "US_ New England_ Fury Lake Depart";
    const string Fixture = "100,3_left,dont_cut,dont_cut\n210,5_right\n330,4_left\n460,finish";
    static readonly string Src = Path.GetFullPath("../../../../../../src", AppContext.BaseDirectory);
    static readonly string Assets = Path.Combine(Src, "ZTMZ.PacenoteTool.ScriptEditor/Assets/Monaco");
    static readonly string Bin = Path.Combine(Src, "ZTMZ.PacenoteTool.WpfGUI/bin/Debug/net10.0-windows");
    static string Prefix, Sample;
    static bool Operations, ProfileUI, Motion;
    static string Text(string key) => I18NLoader.Instance["scriptEditor." + key];
    static string Profile(string key) => Text("profiles." + key);

    [STAThread]
    static void Main(string[] args)
    {
        ProfileUI = args.Contains("--profile-ui");
        Motion = args.Contains("--motion");
        Operations = args.Contains("--operations") || ProfileUI || Motion;
        Directory.SetCurrentDirectory(Path.GetFullPath("../../..", AppContext.BaseDirectory));
        if (!File.Exists("EditorSample.csproj")) throw new DirectoryNotFoundException();
        Sample = Directory.CreateDirectory(Path.Combine(Motion ? "work/motion" : Operations ? "work/operations" : "work", Guid.NewGuid().ToString("N"))).FullName;
        Environment.SetEnvironmentVariable("ZTMZ_DATA_HOME", Sample);
        AssemblyLoadContext.Default.Resolving += (context, asm) =>
        {
            var file = Path.Combine(Bin, asm.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_,_) =>
        {
            try { await Render(app); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            finally { app.Shutdown(); }
        };
        app.Run();
    }

    static async Task Render(Application app)
    {
        if (!Path.GetFullPath(AppLevelVariables.Instance.DataRoot).TrimEnd('\\').Equals(Sample, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Sample root required");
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
        void Localize(string lang)
        {
            Prefix = (Motion ? "work/motion/" : Operations ? "work/operations/" : "work/") + lang[..2] + "-";
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(lang);
            var strings = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            void Load(JsonElement node, string prefix)
            {
                foreach (var entry in node.EnumerateObject())
                {
                    var key = prefix + entry.Name;
                    if (entry.Value.ValueKind == JsonValueKind.Object) Load(entry.Value, key + ".");
                    else if (entry.Value.ValueKind == JsonValueKind.String)
                        app.Resources[key] = strings[key] = entry.Value.GetString();
                }
            }
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Src, $"ZTMZ.PacenoteTool.I18N/lang/{lang}.json")));
            Load(doc.RootElement, "");
            I18NLoader.Instance.CurrentCulture = strings;
        }
        if (ProfileUI)
        {
            foreach (var lang in new[]{"zh-cn","en-us"})
            {
                Localize(lang);
                await NativeDialog();
            }
            return;
        }
        using var host = new HwndSource(new HwndSourceParameters("ZTMZ offline sample")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, without WS_VISIBLE
            Width = Width*2, Height = Height*2
        });
        var env = await CoreWebView2Environment.CreateAsync(null, Path.GetFullPath("work/webview"),
            new CoreWebView2EnvironmentOptions("--disable-gpu --disable-background-networking --disable-component-update --disable-sync --force-device-scale-factor=1"));
        var controller = await env.CreateCoreWebView2ControllerAsync(host.Handle);
        try
        {
            controller.ZoomFactor = 2;
            controller.IsVisible = true;
            var web = controller.CoreWebView2;
            web.ProcessFailed += (_,e) => Console.Error.WriteLine($"WebView process failed: {e.ProcessFailedKind} {e.Reason} {e.ExitCode}");
            web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            web.WebResourceRequested += (_,e) =>
            {
                if (!new Uri(e.Request.Uri).IsFile && !e.Request.Uri.StartsWith("data:"))
                    e.Response = env.CreateWebResourceResponse(null, 403, "Offline", "");
            };
            foreach (var lang in new[] { "zh-cn", "en-us" })
            {
                Localize(lang);
                await Chapter(lang, controller, I18NLoader.Instance.CurrentCulture);
            }
        }
        finally { controller.Close(); }
    }

    // Each locale gets a fresh, self-contained set of stage files.
    record Paths(string DataRoot) : IApplicationPaths
    {
        public string GetPath(string path) => Path.Combine(DataRoot,path);
        public bool IsPortable => false;
        public void SetDataRootForNextLaunch(string folderPath) => throw new NotSupportedException();
    }

    // Read the repository catalogue directly. App startup would also merge the
    // user's custom database and migrate older files, neither relevant here.
    static object[] Catalogue(string lang)
    {
        NativeLibrary.Load(Path.Combine(Bin, "runtimes/win-x64/native/e_sqlite3.dll"));
        var sqlite = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(Bin,"Microsoft.Data.Sqlite.dll"));
        using var db = (DbConnection)Activator.CreateInstance(sqlite.GetType("Microsoft.Data.Sqlite.SqliteConnection", true));
        var src = Path.Combine(Src, "ZTMZ.PacenoteTool.Base/data.zdb");
        db.ConnectionString = $"Data Source=\"{src}\";Mode=ReadOnly;Pooling=False";
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT p.id, f.filename, t.name, coalesce(l.display_name,f.filename),
                   (SELECT group_concat(filename) FROM pacenote_filenames WHERE id=p.id)
              FROM pacenote AS p
              JOIN pacenote_filenames AS f ON p.id=f.id AND f.is_primary=1
              JOIN pacenote_type AS t ON t.id=p.type
              LEFT JOIN pacenote_localizations AS l ON l.pacenote_id=p.id AND l.locale=$lang
             ORDER BY f.filename COLLATE NOCASE
            """;
        var locale = command.CreateParameter();
        locale.ParameterName = "$lang";
        locale.Value = lang;
        command.Parameters.Add(locale);
        using var data = command.ExecuteReader();
        var tokens = new List<object>();
        while (data.Read())
        {
            var name = data.GetString(1);
            var icon = Path.Combine(Src, "ZTMZ.PacenoteTool.WebDashboard/pacenote-icons/v1/icons", name + ".png");
            tokens.Add(new { id = data.GetInt32(0), primaryFilename = name, filenames = data.GetString(4),
                type = data.GetString(2), description = data.GetString(3), iconUri = File.Exists(icon) ? new Uri(icon).AbsoluteUri : "" });
        }
        return tokens.ToArray();
    }

    static async Task Chapter(string lang, CoreWebView2Controller controller, IDictionary<string,string> strings)
    {
        var paths = new Paths(Path.Combine(Sample, lang));
        var profiles = new PacenoteProfiles(paths);
        var path = paths.GetPath(Path.Combine(Constants.PATH_PROFILES, Constants.DEFAULT_PROFILE, "Dirt Rally 2.0", Stage + ".pacenote"));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        await File.WriteAllTextAsync(path, Fixture);
        // Only referenced as an event source by the detached Page. Never start the runtime.
        var tool = (ZTMZPacenoteTool)RuntimeHelpers.GetUninitializedObject(typeof(ZTMZPacenoteTool));
        var page = new ScriptEditorPage(tool, null);
        var grid = (Grid)page.Content;
        var status = (TextBlock)page.FindName("StatusText");
        var editor = (ContentControl)page.FindName("EditorHost");
        var row = (Grid)grid.Children[2];
        var buttons = (StackPanel)row.Children[3];
        var choice = (ComboBox)buttons.Children[1];
        editor.Content = null;
        editor.HorizontalAlignment = HorizontalAlignment.Stretch;
        editor.VerticalAlignment = VerticalAlignment.Stretch;
        page.Content = null;
        var shell = new Border { Child = grid, UseLayoutRounding = true,
            Background = new SolidColorBrush(Color.FromRgb(248,249,250)), Padding = new Thickness(16) };
        void Layout()
        {
            shell.Measure(new Size(Width,Height));
            shell.Arrange(new Rect(0,0,Width,Height));
            shell.UpdateLayout();
        }
        Layout();
        await Task.Delay(220);
        Layout();
        double[] Box(FrameworkElement e)
        {
            var pt = e.TranslatePoint(new Point(),shell);
            return [pt.X,pt.Y,e.ActualWidth,e.ActualHeight];
        }
        var toolbar = (Grid)grid.Children[0];
        var metadata = new Dictionary<string,object>
        {
            ["editor"] = Box(editor), ["open"] = Box((FrameworkElement)toolbar.Children[0]),
            ["save"] = Box((FrameworkElement)toolbar.Children[1]), ["add"] = Box((FrameworkElement)buttons.Children[2]),
            ["choice"] = Box(choice), ["active"] = Box((FrameworkElement)buttons.Children[0])
        };
        Console.WriteLine(JsonSerializer.Serialize(metadata));
        controller.Bounds = new System.Drawing.Rectangle(0,0,(int)editor.ActualWidth*2,(int)editor.ActualHeight*2);
        var web = controller.CoreWebView2;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Loaded(object _, CoreWebView2NavigationCompletedEventArgs e) => ready.TrySetResult(e.IsSuccess);
        web.NavigationCompleted += Loaded;
        web.Navigate(new Uri(Path.Combine(Assets,"index.html")).AbsoluteUri);
        if (!await ready.Task.WaitAsync(TimeSpan.FromSeconds(20))) throw new Exception("Could not open packaged editor.");
        web.NavigationCompleted -= Loaded;
        var labels = strings.Where(pair => pair.Key.StartsWith("scriptEditor.graphical."))
            .ToDictionary(pair => pair.Key["scriptEditor.graphical.".Length..], pair => pair.Value);
        // The small demo catalogue uses the same icons and token names as the app.
        var items = new[] {
            ("3_left","CORNERS","左三","3 left"), ("dont_cut","LINE","不要切","Don't cut"),
            ("5_right","CORNERS","右五","5 right"), ("4_left","CORNERS","左四","4 left"),
            ("finish","LINKS","到达终点","Finish")
        };
        var tokens = items.Select((item,i) => new {
            id = i + 1, primaryFilename = item.Item1, filenames = item.Item1, type = item.Item2,
            description = lang == "zh-cn" ? item.Item3 : item.Item4,
            iconUri = new Uri(Path.Combine(Src, "ZTMZ.PacenoteTool.WebDashboard/pacenote-icons/v1/icons", item.Item1+".png")).AbsoluteUri
        });
        var catalog = JsonSerializer.Serialize(new { locale = lang, labels,
            tokens = Operations ? Catalogue(lang) : tokens.Cast<object>().ToArray(), attributes = Array.Empty<string>() });
        async Task<string> JS(string code)
        {
            var result = await web.ExecuteScriptAsync("(()=>{try{" + code + "}catch(e){return 'ERROR '+e.stack;}})()");
            if (result.StartsWith("\"ERROR")) throw new Exception(result[..Math.Min(500,result.Length)]);
            return result;
        }
        await JS("localStorage.setItem('ztmz-roadbook-width', '496');localStorage.setItem('ztmz-roadbook-scale-percent', '100');" +
            "ztmzEditor.create(document.querySelector('#root'));ztmzEditor.setTheme('vs');" +
            "ztmzHost.receive({type:'catalog', catalog:" + catalog + "});ztmzEditor.setReadOnly(false);" +
            $"ztmzEditor.setRoadbookTitle({JsonSerializer.Serialize(Text("newDocument"))});");
        Task SetText(string content) => JS($"ztmzEditor.setValue({JsonSerializer.Serialize(content)});");
        async Task<string> GetText() => JsonSerializer.Deserialize<string>(await JS("return ztmzEditor.getValue()")).Replace("\r\n","\n");
        Task Park() => web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
            """{"type":"mouseMoved","x":400,"y":410}""");
        PacenoteScriptFile file = null;
        var operation = new Dictionary<string, JsonElement>();
        if (Operations) metadata["operation"] = operation;
        if (Operations) await JS("""
            window.selectors = {
                distance:'#distance-toggle', input:'#distance-value', add:'#distance-add', tokens:'#tokens-toggle',
                search:'#token-search', result:'[data-token="2_right"]', palette:'#token-palette', pages:'#roadbook-pages',
                first:'.roadbook-token-card[data-line="1"][data-index="0"]', firstDistance:'.roadbook-distance-card[data-line="1"]',
                extra:'.roadbook-token-card[data-line="1"][data-index="2"]', firstCode:'.view-line',
                added:'.roadbook-distance-card[data-line="3"]', number:'.roadbook-distance-card[data-line="3"] .roadbook-distance',
                inline:'.roadbook-distance-input', right:'.roadbook-token-card[data-line="3"][data-index="0"]',
                moved:'.roadbook-token-card[data-line="3"][data-index="1"]',
                cross:'.roadbook-token-card[data-line="3"][data-index="1"] .roadbook-delete',
                ghost:'.token-ghost', marker:'#token-drop-marker', hint:'#token-hint'
            };
            window.boxes = () => {
                const data={};
                for (const [key,css] of Object.entries(selectors)) {
                    const e=document.querySelector(css);
                    if(!e)continue;
                    const b=e.getBoundingClientRect();
                    if(b.width && b.height)data[key]=[b.x,b.y,b.width,b.height];
                }
                data.pointer=window.mouse||[400,410];
                data.code=ztmzEditor.getValue();
                data.scroll=document.querySelector('#roadbook-pages').scrollTop;
                return data;
            };
            window.addEventListener('pointermove',e=>window.mouse=[e.clientX,e.clientY],true);
            """);
        async Task Snapshot(string state, bool dirty = false)
        {
            if (state.StartsWith("drag-") || state.StartsWith("move-")) await Task.Delay(42);
            else
            {
                choice.ItemsSource = profiles.Names();
                choice.SelectedItem = profiles.Active;
                status.Text = (dirty ? Text("unsaved") + " · " : "") + (file == null ? Text("newDocument") : profiles.DisplayName(file));
                Layout();
                await Task.Delay(260);
                Layout();
                metadata["status-" + state] = Box(status);
                Save(shell, state, Width, Height);
                Console.WriteLine($"{lang} {state} {status.Text}");
            }
            if (Operations)
            {
                operation[state] = JsonSerializer.Deserialize<JsonElement>(await JS("return boxes()"));
                await File.WriteAllTextAsync(Prefix+"layout.json",JsonSerializer.Serialize(metadata));
            }
            using var image = File.Create(Prefix + state + "-content.png");
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image);
        }
        await Park();
        await Snapshot("empty");
        file = profiles.Open(path);
        await JS($"ztmzEditor.setRoadbookTitle('{Stage}');");
        await SetText(await File.ReadAllTextAsync(file.SourcePath));
        await Snapshot("original");
        var cards = await JS("""
            const box = e => {const b=e.getBoundingClientRect();return [b.x,b.y,b.width,b.height]};
            window.target = document.querySelector('.roadbook-token-card[data-line="1"][data-index="2"]');
            if (![...document.querySelectorAll('.roadbook-icon')].every(icon=>icon.naturalWidth>0))
                throw Error('Missing token icon');
            return {card:box(target),cross:box(target.querySelector('.roadbook-delete')),
                first:box(document.querySelector('.roadbook-token-card')),code:box(document.querySelector('.view-line'))};
            """);
        metadata["cards"] = JsonSerializer.Deserialize<JsonElement>(cards);
        Console.WriteLine(cards);
        // Use the same rollovers and click listener as the shipped graphical editor.
        async Task MoveTo(string name)
        {
            var point = await JS("const r=target.querySelector('."+name+"').getBoundingClientRect();return {type:'mouseMoved',x:r.x+r.width/2,y:r.y+r.height/2};");
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",point);
        }
        if (Operations)
            await Operate(web,lang,JS,Snapshot,GetText);
        else
        {
            await MoveTo("roadbook-select");
            await Snapshot("hover");
            await MoveTo("roadbook-delete");
            await Snapshot("cross");
            await JS("target.querySelector('.roadbook-delete').click()");
        }
        await Park();
        var edited = await GetText();
        var expected = Fixture.Replace(",dont_cut,dont_cut",",dont_cut");
        if (Operations) expected = expected.Replace("\n330,", "\n250,2_right\n330,");
        if (edited != expected) throw new Exception(edited);
        await Snapshot("edited",true);
        file = await profiles.SaveAsync(file,edited);
        await Snapshot("saved");
        profiles.Create("Rally");
        file = await profiles.ActivateAsync("Rally", file, GetText, SetText);
        if (await GetText() != Fixture) throw new Exception("Fresh profile should load the bundled script.");
        await Snapshot("rally");
        file = await profiles.ActivateAsync("personal", file, GetText, SetText);
        if (await GetText() != edited || await File.ReadAllTextAsync(path) != Fixture)
            throw new Exception("Profile save round trip failed.");
        await Snapshot("personal");
        await File.WriteAllTextAsync(Prefix+"layout.json",JsonSerializer.Serialize(metadata));
        await Dialog();
    }

    // Run with --operations for the longer chapter. Send pointer events only to
    // this private WebView, so the app itself computes hovers, ghosts and edits.
    static async Task Operate(CoreWebView2 web, string lang, Func<string,Task<string>> js,
        Func<string,bool,Task> capture, Func<Task<string>> read)
    {
        async Task<Point> Target(string key, double offset = .5)
        {
            var rect = JsonSerializer.Deserialize<double[]>(await js($"return boxes().{key}"));
            if (rect == null) throw new InvalidOperationException("Missing control " + key);
            var point = new Point(Math.Round(rect[0]+rect[2]*offset), Math.Round(rect[1]+rect[3]/2));
            if (point.X < 592 || point.X >= 1088 || point.Y < 0 || point.Y >= 491)
                throw new Exception($"Out of view: {key} at {point}");
            return point;
        }
        Task Mouse(Point p, string type="mouseMoved", bool down=false) =>
            web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new{
                type, x=p.X, y=p.Y, button=down || type!="mouseMoved" ? "left" : "none",
                buttons=down ? 1 : 0, clickCount=type=="mouseMoved" ? 0 : 1
            }));
        async Task Click(string key)
        {
            var point = await Target(key);
            await Mouse(point);
            await Mouse(point,"mousePressed",true);
            await Mouse(point,"mouseReleased");
        }
        async Task Type(string text, string state, bool dirty = true)
        {
            for (int i=0; i<text.Length; ++i)
            {
                await web.CallDevToolsProtocolMethodAsync("Input.insertText",JsonSerializer.Serialize(new{text=text[i].ToString()}));
                await capture(state+"-"+(state=="search" ? (i+1).ToString() : text[..(i+1)]), dirty);
            }
        }
        async Task Drag(string state, string from, string to, double edge)
        {
            var source = await Target(from);
            var target = await Target(to,edge);
            await Mouse(source);
            await Mouse(source,"mousePressed",true);
            int steps = Motion ? (state=="drag" ? 180 : 108) : 16;
            for (var i=0;i<=steps+2;i++)
            {
                var t = Math.Min(i/(double)steps,1);
                var pos = source + (target-source)*(t*t*(3-2*t));
                await Mouse(pos,"mouseMoved",true);
                await capture($"{state}-{i:D2}",true);
            }
            if (await js("return !!(boxes().marker && document.querySelector('.token-ghost.valid'))") != "true")
                throw new Exception("No valid drop marker: " + await js("return boxes()"));
            await Mouse(target,"mouseReleased");
        }
        async Task Check(string expected)
        {
            var actual = await read();
            if (actual!=expected) throw new InvalidOperationException("Unexpected calls: "+actual);
        }
        string Line(string call) => Fixture.Replace("\n330,", "\n"+call+"\n330,");
        await Click("distance");
        await capture("distance",false);
        await Type("240","distance",false);
        await Click("add");
        await Check(Line("240"));
        await capture("added",true);
        await Click("number");
        await capture("correct",true);
        await Type("250","correct");
        foreach (var type in new[]{"keyDown","keyUp"})
            await web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",JsonSerializer.Serialize(new {
                type, key="Enter", code="Enter", windowsVirtualKeyCode=13, nativeVirtualKeyCode=13
            }));
        await Check(Line("250"));
        await capture("corrected",true);
        await Click("tokens");
        await capture("tokens",true);
        await Click("search");
        await Type(lang=="zh-cn" ? "右二" : "2_right","search");
        await Drag("drag","result","added",.5);
        await Check(Line("250,2_right"));
        await capture("dropped",true);
        await Click("tokens");
        await capture("collapsed",true);
        await Drag("move","extra","right",.93);
        await Check(Line("250,2_right,dont_cut").Replace(",dont_cut,dont_cut",",dont_cut"));
        await Mouse(new Point(400,410));
        await capture("moved",true);
        await Mouse(await Target("moved"));
        await capture("hover",true);
        await Mouse(await Target("cross"));
        await capture("cross",true);
        await Click("cross");
    }

    // Render the true MessageBox and ComboBox templates without calling Show or
    // opening a Popup. The input and labels follow ScriptEditorPage.Profiles.cs.
    static async Task NativeDialog()
    {
        var input = new UI.TextBox { MaxLength=64, Margin=new Thickness(0,8,0,8) };
        var dialog = new UI.MessageBox {
            Title = Profile("create"),
            Content = new StackPanel { Children = {
                new TextBlock { Text = Profile("name") }, input,
                new TextBlock { Text = Profile("hint"), TextWrapping = TextWrapping.Wrap }
            } },
            PrimaryButtonText = Profile("apply"),
            CloseButtonText = I18NLoader.Instance["dialog.common.btn_cancel"]
        };
        var combo = new ComboBox { Width=148,ItemsSource=new[]{"personal","Rally"},SelectedIndex=1 };
        var bounds = new Dictionary<string,double[]>();
        void Draw(FrameworkElement view, string file, int w)
        {
            view.Measure(new Size(w, double.PositiveInfinity));
            int h = (int)Math.Ceiling(view.DesiredSize.Height);
            view.Arrange(new Rect(0,0,w,h));
            view.UpdateLayout();
            Console.WriteLine($"{file} {w}x{h}");
            Save(view,file,w,h);
            void GetButtons(DependencyObject parent)
            {
                if (parent is FrameworkElement e && e.ActualWidth>0 && e.ActualHeight>0)
                {
                    var key = e==input ? "input" : e is UI.Button b && b.Content?.ToString()==Profile("apply") ? "activate"
                        : e is ComboBoxItem item ? item.Content?.ToString() : null;
                    if (key!=null)
                    {
                        var point=e.TranslatePoint(new Point(),view);
                        bounds[key]=[point.X,point.Y,e.ActualWidth,e.ActualHeight];
                    }
                }
                for(int n=0;n<VisualTreeHelper.GetChildrenCount(parent);n++)
                    GetButtons(VisualTreeHelper.GetChild(parent,n));
            }
            GetButtons(view);
        }
        dialog.ApplyTemplate();
        Console.WriteLine($"Dialog {dialog.Width}, min {dialog.MinWidth}, max {dialog.MaxWidth}, children {VisualTreeHelper.GetChildrenCount(dialog)}");
        var content=(FrameworkElement)VisualTreeHelper.GetChild(dialog,0);
        var root=new Border { Child=combo };
        root.Measure(new Size(148,37));
        root.Arrange(new Rect(0,0,148,37));
        root.UpdateLayout();
        System.Windows.Controls.Primitives.Popup FindPopup(DependencyObject parent)
        {
            if(parent is System.Windows.Controls.Primitives.Popup popup) return popup;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                if(FindPopup(VisualTreeHelper.GetChild(parent,i)) is {} found) return found;
            return null;
        }
        var popup = FindPopup(combo);
        await Task.Delay(220);
        for(int i=0;i<=5;i++)
        {
            input.Text="Rally"[..i];
            Draw(content,"native-"+i,410);
        }
        if(popup!=null)
        {
            Draw((FrameworkElement)popup.Child,"dropdown",208);
            await Task.Delay(260);
            Draw((FrameworkElement)popup.Child,"dropdown",208);
        }
        Console.WriteLine(JsonSerializer.Serialize(bounds));
        await File.WriteAllTextAsync(Prefix+"profile.json",JsonSerializer.Serialize(bounds));
    }

    // Compose the content of AskProfileNameAsync on a detached panel. Native modal
    // windows and dropdown popup handles would escape the offscreen render.
    static async Task Dialog()
    {
        var input = new UI.TextBox { MaxLength=64, Margin=new Thickness(0,8,0,8) };
        var content = new StackPanel { Margin=new Thickness(24), Children={
            new TextBlock { Text=Profile("create"), FontSize=20, FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,18) },
            new TextBlock { Text=Profile("name") }, input,
            new TextBlock { Text=Profile("hint"), TextWrapping=TextWrapping.Wrap }
        }};
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Columns=2, Margin=new Thickness(20,16,20,16), Children={
            new UI.Button { Content=Profile("apply"), Appearance=UI.ControlAppearance.Primary, Margin=new Thickness(4,0,4,0), HorizontalAlignment=HorizontalAlignment.Stretch },
            new UI.Button { Content=I18NLoader.Instance["dialog.common.btn_cancel"], Margin=new Thickness(4,0,4,0), HorizontalAlignment=HorizontalAlignment.Stretch }
        }};
        var panel = new StackPanel { Background=Brushes.White, Children={content,new Border {
            Background=new SolidColorBrush(Color.FromRgb(246,246,246)), Child=actions
        }}};
        var dropdown = new StackPanel { Background=Brushes.White, Children={
            new ComboBoxItem { Content="personal", Height=36, Padding=new Thickness(10,0,0,0) },
            new ComboBoxItem { Content="Rally", Height=36, Padding=new Thickness(10,0,0,0), IsSelected=true }
        }};
        void Draw(FrameworkElement view,string filename,int w)
        {
            view.Measure(new Size(w, double.PositiveInfinity));
            int h = (int)Math.Ceiling(view.DesiredSize.Height);
            view.Arrange(new Rect(0,0,w,h));
            view.UpdateLayout();
            Save(view,filename,w,h);
        }
        Draw(dropdown,"select",148);
        Draw(panel,"dialog-0",410);
        await Task.Delay(200);
        Draw(dropdown,"select",148);
        for (int i=0; i<=5; ++i)
        {
            input.Text="Rally"[..i];
            Draw(panel,"dialog-"+i,410);
        }
    }

    static void Save(Visual source,string name,int w,int h)
    {
        var bitmap = new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
        bitmap.Render(source);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Prefix+name+".png");
        png.Save(file);
    }
}
