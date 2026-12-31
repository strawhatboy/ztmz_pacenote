using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Avalonia.ViewModels;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class MainWindowViewModelTest
{
    private static Views.MainWindow CreateHeadlessWindow(MainWindowViewModel vm)
    {
        var window = new Views.MainWindow(vm);
        if (!OperatingSystem.IsWindows()) return window;

        // The headless platform reuses its fake HWND and never sends WM_NCDESTROY.
        // Remove just this window's FluentAvalonia registration when it closes.
        var type = typeof(FluentAvalonia.UI.Windowing.FAAppWindow);
        var manager = type.GetField("_win32Manager",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(window);
        if (manager is null) return window;
        window.Closed += (_, _) =>
        {
            var registry = manager.GetType().GetField("_appWindowRegistry",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null)
                as System.Collections.IDictionary;
            if (registry is null) return;
            foreach (var key in registry.Keys)
            {
                if (!ReferenceEquals(registry[key], manager)) continue;
                registry.Remove(key);
                break;
            }
        };
        return window;
    }

    [AvaloniaFact]
    public void HomePlaybackDeviceTemplateDisplaysTheSpeakerName()
    {
        var picker = new Views.HomeView().FindControl<ComboBox>("PlaybackDevicePicker")!;
        // FluentAvalonia uses ItemTemplate for the collapsed selection as well as each popup item.
        Assert.NotNull(picker.ItemTemplate);
        var first = new AudioOutputChoice("portaudio:1", "Speakers (default)");
        var next = new AudioOutputChoice("portaudio:2", "USB Headset");
        var label = Assert.IsType<TextBlock>(picker.ItemTemplate.Build(first));
        label.DataContext = first;
        Assert.Equal(first.DisplayName, label.Text);
        label.DataContext = next;
        Assert.Equal(next.DisplayName, label.Text);
    }

    [AvaloniaFact]
    public async Task SettingsSearchNavigatesToVoiceSettingsAndReplayExportPageLoads()
    {
        var root = RepositoryRoot();
        I18NLoader.Instance.Initialize([Path.Combine(root, "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("zh-cn");
        AvaloniaLocalization.ApplyCurrentCulture(global::Avalonia.Application.Current!);
        global::Avalonia.Application.Current!.Styles.Add(new FluentAvalonia.Styling.FluentAvaloniaTheme());
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { VoiceUpdateCount = 2 });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var window = CreateHeadlessWindow(vm);
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        try
        {
            window.Show();
            Assert.True(window.FindControl<Border>("VoiceUpdateBadge")!.IsVisible);
            runtime.SetSnapshot(CreateReadySnapshot() with { VoiceUpdateCount = 0 });
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(window.FindControl<Border>("VoiceUpdateBadge")!.IsVisible);
            var box = window.FindControl<global::Avalonia.Controls.TextBox>("SettingsSearchBox")!;
            var titleBar = window.FindControl<Grid>("CustomTitleBar")!;
            var titleLabel = window.FindControl<TextBlock>("TitleBarLabel")!;
            Assert.Equal("ZTMZ Next Generation Pacenote Tool", titleLabel.Text);
            Assert.Equal(vm.WindowTitle, ToolTip.GetTip(titleLabel));
            Assert.Equal(vm.WindowTitle, window.Title);
            Assert.False(Views.MainWindow.IsInteractiveTitleBarElement(titleLabel));
            Assert.Contains(titleBar, global::Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(box));
            Assert.True(Views.MainWindow.IsInteractiveTitleBarElement(box));
            Assert.False(Views.MainWindow.IsInteractiveTitleBarElement(titleBar));
            foreach (var width in new[] { 1024d, 1600d })
            {
                window.Width = width;
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var origin = global::Avalonia.VisualExtensions.TranslatePoint(box, default, titleBar)!.Value;
                var titleOrigin = global::Avalonia.VisualExtensions.TranslatePoint(titleLabel, default, titleBar)!.Value;
                Assert.True(titleOrigin.X + titleLabel.Bounds.Width <= origin.X);
                Assert.InRange(Math.Abs(origin.X + box.Bounds.Width / 2 - titleBar.Bounds.Width / 2), 0, 1);
                Assert.InRange(origin.Y + box.Bounds.Height, 0, 48);
                var actions = window.FindControl<StackPanel>("TitleBarActions")!;
                var actionsOrigin = global::Avalonia.VisualExtensions.TranslatePoint(actions, default, titleBar)!.Value;
                Assert.True(origin.X + box.Bounds.Width <= actionsOrigin.X);
            }
            var popup = window.FindControl<global::Avalonia.Controls.Primitives.Popup>("SettingsSearchPopup")!;
            var host = window.FindControl<Grid>("PageHost")!;
            Assert.Empty(host.Children.OfType<Views.CoDriverView>());
            Assert.Empty(host.Children.OfType<Views.ReplayExportView>());
            box.Focus();
            box.Text = "no-setting-with-this-name";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(popup.IsOpen);
            Assert.True(window.FindControl<TextBlock>("SettingsSearchEmpty")!.IsVisible);
            box.RaiseEvent(new global::Avalonia.Input.KeyEventArgs
            {
                RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent,
                Key = global::Avalonia.Input.Key.Escape
            });
            Assert.False(popup.IsOpen);
            box.Text = "collision";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(popup.IsOpen);
            var results = window.FindControl<global::Avalonia.Controls.ListBox>("SettingsSearchResults")!;
            var item = Assert.IsType<SettingSearchResult>(results.Items[0]);
            Assert.Equal("codriver", item.Entry.PageId);
            results.SelectedItem = item;
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.Single(host.Children.OfType<Views.CoDriverView>()).IsVisible);
            Assert.False(Assert.Single(host.Children.OfType<Views.ReplayExportView>()).IsVisible);
            Assert.Empty(host.Children.OfType<Views.ScriptEditorView>());
            Assert.Equal("codriver", vm.ActiveNavigationPage);
            Assert.True(vm.IsVoiceSettingsOpen);
            Assert.False(popup.IsOpen);
            Assert.Equal(string.Empty, box.Text);
            Assert.Contains(window.GetLogicalDescendants().OfType<Border>(),
                border => Equals(border.BorderBrush, global::Avalonia.Media.Brushes.Goldenrod));
            box.Text = "FFmpeg";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            results.SelectedItem = results.Items.OfType<SettingSearchResult>().First(r => r.Entry.PageId == "replay");
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var replay = Assert.Single(host.Children.OfType<Views.ReplayExportView>());
            Assert.True(replay.IsVisible);
            Assert.Contains(replay.GetLogicalDescendants().OfType<Expander>(), section => section.IsExpanded);
        }
        finally
        {
            window.RequestDataFolderMigrationShutdown();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MainWindowKeepsDispatcherAliveUntilRuntimeCleanupFinishes(bool explicitExit)
    {
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var window = CreateHeadlessWindow(vm);
        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.TrySetResult();
        var showPrompt = Config.Instance.ShowClosePrompt;
        var minimize = Config.Instance.CloseWindowToMinimize;
        Config.Instance.ShowClosePrompt = false;
        Config.Instance.CloseWindowToMinimize = explicitExit;
        try
        {
            // Only block disposal once the finally block can release it.
            runtime.Disposal = cleanup.Task;
            window.Show();
            if (explicitExit) window.RequestDataFolderMigrationShutdown();
            else window.Close();

            Assert.Equal(1, runtime.DisposeCalls);
            Assert.False(closed.Task.IsCompleted);
            var concurrentCleanup = vm.DisposeAsync().AsTask();
            Assert.False(concurrentCleanup.IsCompleted);
            // Native WebView callbacks must still be able to execute here.
            var callbackRan = false;
            await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => callbackRan = true);
            Assert.True(callbackRan);
            window.Close(); // A second close must not bypass the cleanup wait.
            Assert.False(closed.Task.IsCompleted);

            cleanup.SetResult();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await concurrentCleanup;
            // Late startup work must ignore a closed window, including a
            // queued update request after the cancellation source is disposed.
            await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { },
                global::Avalonia.Threading.DispatcherPriority.Background);
            await window.CheckApplicationUpdateAsync(false);
            await vm.DisposeAsync(); // App.Exit invokes disposal again.
            Assert.Equal(1, runtime.DisposeCalls);
        }
        finally
        {
            cleanup.TrySetResult();
            window.RequestDataFolderMigrationShutdown();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Config.Instance.ShowClosePrompt = showPrompt;
            Config.Instance.CloseWindowToMinimize = minimize;
        }
    }

    [Fact]
    public void WindowsAvaloniaStagesLoadableRbrProviderAndMappingDatabases()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "RBR provider packaging is Windows-only.");
        var configuration = typeof(MainWindowViewModel).Assembly.GetCustomAttributes(false)
            .OfType<System.Reflection.AssemblyConfigurationAttribute>().Single().Configuration;
        var output = Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.Avalonia", "bin", configuration, "net10.0-windows");
        var provider = Path.Combine(output, "games", "ZTMZ.PacenoteTool.RBR.dll");
        Assert.True(File.Exists(provider));
        DesktopRuntime.ProvisionRbrMappings(Path.Combine(output, "resources"), AppLevelVariables.Instance);
        var providerType = System.Reflection.Assembly.LoadFrom(provider).GetType("ZTMZ.PacenoteTool.RBR.RBR", throwOnError: true)!;
        Assert.IsAssignableFrom<IGame>(Activator.CreateInstance(providerType));
        var games = GamePluginLoader.Load([provider], NLog.LogManager.GetCurrentClassLogger());
        Assert.Contains(games, game => game.Name.Contains("Richard Burns Rally"));
        Assert.True(File.Exists(Path.Combine(output, "resources", "games", "default.zdb")));
        Assert.True(File.Exists(Path.Combine(output, "resources", "games", "jannemod_v3.zdb")));
        Assert.True(File.Exists(Path.Combine(output, "games", "lang", "zh-cn.rbr.json")));
    }

    [AvaloniaFact]
    public async Task DetectedGameShowsWaitingUntilBridgeConnects()
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        var snapshot = CreateReadySnapshot();
        var runtime = new FakeDesktopRuntime(snapshot with
        {
            ActiveGame = snapshot.ActiveGame! with { ConnectionState = DesktopGameConnectionState.Waiting }
        });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        Assert.Equal("Game detected, waiting for connection", vm.GameConnectionStatus);
        runtime.SetSnapshot(snapshot);
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("Connected", vm.GameConnectionStatus);
    }

    [AvaloniaTheory]
    [InlineData("GAME_ELEVATED", "gameAccess.elevated", true)]
    [InlineData("GAME_ACCESS_DENIED", "gameAccess.denied", true)]
    [InlineData("GAME_VERSION_UNSUPPORTED", "gameAccess.unsupported", true)]
    [InlineData("OPTIONAL_GAME_ACCESS_DENIED", "gameAccess.optionalDenied", false)]
    [InlineData("OPTIONAL_GAME_ELEVATED", "gameAccess.optionalElevated", false)]
    public async Task AccessWarningTracksCurrentReaderAndOnlyBlocksRequiredData(string code, string messageKey, bool blocks)
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        var ready = CreateReadySnapshot();
        var diagnostics = new SupportDiagnosticsSnapshot(DateTimeOffset.UtcNow,
            new("test", "net10", "Windows", false),
            new(ready.ActiveGame!.Name, true, true, "Reader", "", "", "Paused", new(code, false, ""), null),
            null, new("Bridge", true, true, true, "Connected"), new(true, 0, 175, 0, null, null, ""),
            new("Stopped", 8080, "", "", 0, 60, 0, null));
        var runtime = new FakeDesktopRuntime(ready with { Diagnostics = diagnostics });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var home = new Views.HomeView { DataContext = vm };
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var warning = home.FindControl<Expander>("GameAccessWarning")!;
        Assert.True(warning.IsVisible);
        Assert.Equal(AvaloniaLocalization.Get(messageKey), vm.Diagnostics.ProcessWarning);
        Assert.Equal(AvaloniaLocalization.Get(code == "GAME_VERSION_UNSUPPORTED" ? "gameAccess.update" : "gameAccess.normal"),
            vm.Diagnostics.ProcessHelp);
        Assert.Equal(AvaloniaLocalization.Get(blocks ? "gameSession.connectionFailed" : "gameSession.connected"),
            vm.GameConnectionStatus);
        Assert.DoesNotContain("\n", vm.Diagnostics.TransportActivity);
        if (!blocks) Assert.Equal("Connected", vm.Diagnostics.TransportStatus);

        runtime.SetSnapshot(ready with { Diagnostics = diagnostics with
        {
            Game = diagnostics.Game with { Prerequisite = new("", true, "") }
        }});
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(warning.IsVisible);
        Assert.Empty(vm.Diagnostics.ProcessHelp);
        Assert.Equal("Connected", vm.GameConnectionStatus);
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "ZTMZ.PacenoteTool.Avalonia"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found");
    }

    [AvaloniaFact]
    public async Task GameWarningsAndInstalledUpdateCountReachTheViewModel()
    {
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with
        {
            VoiceUpdateCount = 2, GameMessage = "This stage uses default pacenotes", GameMessageLevel = 2
        });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        Assert.True(vm.HasVoiceUpdates);
        Assert.Equal(2, vm.VoiceUpdateCount);
        Assert.True(vm.HasGameMessage);
        Assert.Equal("This stage uses default pacenotes", vm.GameMessage);
        Assert.Equal(FluentAvalonia.UI.Controls.FAInfoBarSeverity.Warning, vm.GameMessageSeverity);
        Assert.False(vm.HasError);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SourceWarningRespectsNotificationsAndDoesNotRepeatOnRefreshOrResume(bool enabled)
    {
        var old = Config.Instance.EnableWindowsNotifications;
        try
        {
            Config.Instance.EnableWindowsNotifications = enabled;
            var stage = CreateReadySnapshot() with
            {
                Controls = new SharedRuntimeControlsSnapshot([], null, [], null, true,
                    0, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false))
            };
            var runtime = new FakeDesktopRuntime(stage);
            await using var vm = new MainWindowViewModel(runtime);
            await vm.InitializeAsync();
            var messages = new List<string>();
            vm.SystemNotificationRequested += (_, text) => messages.Add(text);
            const string warning = "Default stage notes\nRSF Launcher → My Pacenotes";
            var warned = stage with { PreStartPacenoteWarning = warning };
            foreach (var snapshot in new[] { warned, warned, stage, warned })
            {
                runtime.SetSnapshot(snapshot);
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            if (enabled) Assert.Equal(warning, Assert.Single(messages));
            else Assert.Empty(messages);
        }
        finally { Config.Instance.EnableWindowsNotifications = old; }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupOptionControlsOnlineCheckButAlwaysLoadsLocalPackages(bool enabled)
    {
        var old = Config.Instance.CheckVoicePackageUpdatesOnStartup;
        Config.Instance.CheckVoicePackageUpdatesOnStartup = enabled;
        try
        {
            var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
            await using var vm = new MainWindowViewModel(runtime);
            await vm.InitializeAsync();
            Assert.Equal(enabled ? new[] { false, true } : new[] { false }, runtime.CatalogRequests);
            await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
            Assert.True(runtime.CatalogRequests.Last());
        }
        finally { Config.Instance.CheckVoicePackageUpdatesOnStartup = old; }
    }

    [AvaloniaFact]
    public async Task OpeningVoicesChecksTheCatalogWhenStartupChecksAreDisabled()
    {
        var old = Config.Instance.CheckVoicePackageUpdatesOnStartup;
        Config.Instance.CheckVoicePackageUpdatesOnStartup = false;
        try
        {
            var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
            await using var vm = new MainWindowViewModel(runtime);
            await vm.InitializeAsync();
            vm.SetActiveNavigationPage("games");
            Assert.Equal(new[] { false }, runtime.CatalogRequests);
            vm.SetActiveNavigationPage("codriver");
            Assert.Equal(new[] { false, true }, runtime.CatalogRequests);
            vm.SetActiveNavigationPage("home");
            vm.SetActiveNavigationPage("codriver");
            Assert.Equal(new[] { false, true }, runtime.CatalogRequests);
        }
        finally { Config.Instance.CheckVoicePackageUpdatesOnStartup = old; }
    }

    [AvaloniaFact]
    public async Task OfflineRefreshShowsCachedChoicesWithoutAnnouncingUpdates()
    {
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot())
        {
            FailOnline = true,
            CachedPackages = [new("cached", "Saved", "", "", "", "", "1", "", "", "https://example.org/pkg",
                false, true, false, 1, 1, 1)]
        };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
        Assert.Equal("cached", Assert.Single(vm.VoicePackages).Id);
        Assert.True(vm.ShowCachedCatalogNotice);
        Assert.Empty(vm.VoiceCatalogError);
        Assert.False(vm.HasError);
        runtime.FailOnline = false;
        await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
        Assert.Equal("local", Assert.Single(vm.VoicePackages).Id);
        Assert.False(vm.ShowCachedCatalogNotice);
        Assert.Empty(vm.VoiceCatalogError);
    }

    [AvaloniaFact]
    public async Task ImportedVoiceIsVisibleWhenOfflineWithoutCache()
    {
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot()) { FailOnline = true };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        runtime.LocalId = "imported";
        await vm.ImportVoicePackageAsync("pack.zpak");
        Assert.Equal("imported", Assert.Single(vm.VoicePackages).Id);
        Assert.NotEmpty(vm.VoiceCatalogError);
    }

    [AvaloniaFact]
    public void OlderCachedCatalogCannotDowngradeInstalledLabel()
    {
        var item = new VoicePackageChoice(new("voice", "Voice", "", "", "", "", "1.0", "2.0",
            "local", "", false, false, true, 1, 1, 1));
        Assert.Equal("2.0", item.Version);
    }

    [AvaloniaFact]
    public async Task VoiceDetailsOpenFromRowAndChevronOnlyForAvailableInstalledPackages()
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        await using var vm = new MainWindowViewModel(new FakeDesktopRuntime(CreateReadySnapshot()));
        await vm.InitializeAsync();
        await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
        var package = Assert.Single(vm.VoicePackages);
        var theme = new FluentAvalonia.Styling.FluentAvaloniaTheme();
        var styles = global::Avalonia.Application.Current!.Styles;
        styles.Add(theme);
        var window = new Window { Width = 960, Height = 740, Content = new Views.CoDriverView { DataContext = vm } };
        try
        {
            window.Show();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var row = window.GetVisualDescendants().OfType<Border>().Single(b => ReferenceEquals(b.Tag, package));
            var chevron = row.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "VoicePackageChevron");
            void Click(Control target)
            {
                window.UpdateLayout();
                var point = global::Avalonia.VisualExtensions.TranslatePoint(target,
                    new(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            foreach (var target in new Control[] { row, chevron })
            {
                Assert.True(chevron.IsVisible);
                Click(target);
                Assert.Same(package, vm.SelectedVoicePackage);
                Assert.True(vm.IsVoicePackageDetailsOpen);
                vm.CloseVoicePackageDetailsCommand.Execute(null);
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            void AssertInactive()
            {
                Assert.False(chevron.IsVisible);
                Assert.False(vm.OpenVoicePackageDetailsCommand.CanExecute(package));
                Click(row);
                Assert.False(vm.IsVoicePackageDetailsOpen);
                Assert.Null(vm.SelectedVoicePackage);
            }

            package.NeedsUpdate = true;
            Assert.True(chevron.IsVisible);
            Assert.True(vm.OpenVoicePackageDetailsCommand.CanExecute(package));
            package.IsDownloading = true;
            AssertInactive();
            package.IsDownloading = false;
            package.IsInstalling = true;
            AssertInactive();
            package.IsInstalling = false;
            package.NeedsUpdate = false;
            package.IsInstalled = false;
            package.NeedsDownload = true;
            AssertInactive();
            package.NeedsDownload = false;
            package.IsInstalled = true;
            Assert.True(chevron.IsVisible);
        }
        finally
        {
            window.Close();
            styles.Remove(theme);
        }
    }

    [AvaloniaFact]
    public async Task VoiceUninstallOnlyShowsForManagedPacksAndRestoresDownloadWhenOffline()
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        var app = global::Avalonia.Application.Current!;
        AvaloniaLocalization.ApplyCurrentCulture(app);
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var card = new VoicePackageChoice(new("local", "Local", "", "", "", "", "2.0", "1.0", "local",
            "https://example.org/voice", true, false, true, 1, 1, 1));
        vm.VoicePackages[0] = card;
        var theme = new FluentAvalonia.Styling.FluentAvaloniaTheme();
        app.Styles.Add(theme);
        var library = new Views.CoDriverView { DataContext = vm };
        var window = new Window { Width = 700, Height = 500, Content = library };
        try
        {
            window.Show();
            var remove = library.FindControl<Button>("UninstallVoicePackage")!;
            await vm.OpenVoicePackageDetailsCommand.ExecuteAsync(card);
            Assert.False(remove.IsVisible);
            vm.CloseVoicePackageDetailsCommand.Execute(null);
            runtime.AllowUninstall = true;
            await vm.OpenVoicePackageDetailsCommand.ExecuteAsync(card);
            Assert.True(remove.IsVisible);

            async Task Answer(bool confirm, bool inUse = false)
            {
                void Click(Button button) => button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Click(remove);
                await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { },
                    global::Avalonia.Threading.DispatcherPriority.Background);
                var dialog = Assert.Single(window.GetVisualDescendants().OfType<FluentAvalonia.UI.Controls.FAContentDialog>());
                var text = Assert.IsType<TextBlock>(dialog.Content);
                Assert.Equal(FluentAvalonia.UI.Controls.FAContentDialogButton.Close, dialog.DefaultButton);
                if (inUse)
                {
                    Assert.Empty(dialog.PrimaryButtonText!);
                    Assert.Equal(AvaloniaLocalization.Get("voiceCatalog.switchFirst"), text.Text);
                }
                else
                {
                    Assert.Equal(AvaloniaLocalization.Format("voiceCatalog.uninstallAsk", card.Name), text.Text);
                    Assert.Equal(AvaloniaLocalization.Get("voiceCatalog.uninstall"), dialog.PrimaryButtonText);
                }
                var answer = confirm ? dialog.PrimaryButtonText : dialog.CloseButtonText;
                Click(dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, answer)));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (!remove.IsEnabled) await Task.Delay(10, timeout.Token);
            }

            vm.SelectedCoDriver = new(card.Id, card.Name, card.Name, "", "", global::Avalonia.Media.Brushes.Gray,
                "", "", card.Version, card.PackagePath, card.Coverage, true);
            await Answer(false, inUse: true);
            vm.SelectedCoDriver = null;
            await Answer(false);
            Assert.Null(runtime.Uninstalled);
            Assert.Same(card, vm.SelectedVoicePackage);

            // Catalog refresh can replace the card while its details remain open.
            await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
            Assert.NotSame(card, Assert.Single(vm.VoicePackages));
            runtime.FailOnline = true;
            runtime.CachedPackages = [new(card.Id, card.Name, "", "", "", "", card.Version, "", "", card.DownloadUrl,
                false, true, false, 1, 1, 1)];
            await Answer(true);
            Assert.Equal((card.PackagePath, card.Id, card.OriginalVersion), runtime.Uninstalled);
            Assert.False(vm.IsVoicePackageDetailsOpen);
            Assert.Null(vm.SelectedVoicePackage);
            Assert.Empty(vm.VoicePackageDetails);
            var download = Assert.Single(vm.VoicePackages);
            Assert.Equal(card.Id, download.Id);
            Assert.Equal("2.0", download.Version);
            Assert.False(download.IsInstalled);
            Assert.True(download.NeedsDownload);
            Assert.True(vm.ShowCachedCatalogNotice);
        }
        finally
        {
            window.Close();
            app.Styles.Remove(theme);
        }
    }

    [AvaloniaFact]
    public async Task ActiveDownloadSurvivesRefreshAndIgnoresLateProgressAfterFailure()
    {
        var completion = new TaskCompletionSource();
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot()) { Installation = completion.Task };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var card = new VoicePackageChoice(new("download", "Test", "", "", "", "", "2", "", "", "https://example.org/pkg",
            false, true, false, 1, 1, 1)) { DownloadProgress = 0.8 };
        vm.VoicePackages.Add(card);
        var download = vm.UpdateVoicePackageCommand.ExecuteAsync(card);
        Assert.True(card.IsDownloading);
        Assert.Equal(0, card.DownloadProgress);
        await vm.RefreshVoicePackagesCommand.ExecuteAsync(null);
        Assert.Contains(card, vm.VoicePackages);
        completion.SetException(new IOException("test"));
        await download;
        runtime.Progress!.Report(new(CoDriverPackageUpdatePhase.Installing));
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(card.IsDownloading);
        Assert.False(card.IsInstalling);
        Assert.Contains("Test", vm.VoiceInstallError);
        Assert.False(vm.HasError);
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ReplayListUsesLocalRecordingTime(DateTimeKind kind)
    {
        var timestamp = new DateTime(2026, 9, 9, 23, 30, 0, kind);
        var item = ReplayExportChoice.FromReplay(new Replay { date = timestamp });
        Assert.Equal(DateTimeKind.Local, item.Date.Kind);
        Assert.Equal(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc).ToLocalTime(), item.Date);
    }

    [AvaloniaFact]
    public async Task AudioExportRequiresRecordingAndRejectsInvalidArchive()
    {
        var vm = new ReplayExportViewModel(new FakeDesktopRuntime(CreateReadySnapshot()));
        vm.SelectedReplay = new(1, DateTime.Now, "stage", "car", 123);
        Assert.True(vm.CanExport);
        Assert.False(vm.CanExportAudio);
        var path = Path.GetTempFileName();
        try
        {
            vm.SelectedReplay = vm.SelectedReplay with { VideoPath = path };
            Assert.True(vm.CanExportAudio);
            vm.SelectedReplay = vm.SelectedReplay with { Available = false };
            Assert.True(vm.ReplayUnavailable);
            Assert.False(vm.CanExport);
            Assert.False(vm.CanExportAudio);
            if (OperatingSystem.IsWindows())
                await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() =>
                    ReplayFFmpegInstaller.Install(path, Path.GetTempPath(), CancellationToken.None)));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task OfflineCatalogLeavesInstalledPackagesUsableWithoutInitializationError()
    {
        var old = Config.Instance.CheckVoicePackageUpdatesOnStartup;
        Config.Instance.CheckVoicePackageUpdatesOnStartup = true;
        try
        {
            var runtime = new FakeDesktopRuntime(CreateReadySnapshot()) { FailOnline = true };
            await using var vm = new MainWindowViewModel(runtime);
            await vm.InitializeAsync();
            Assert.Single(vm.VoicePackages);
            Assert.False(vm.HasError);
            Assert.NotEmpty(vm.VoiceCatalogError);
            Assert.False(vm.IsVoicePackageCatalogLoading);
        }
        finally { Config.Instance.CheckVoicePackageUpdatesOnStartup = old; }
    }

    [AvaloniaFact]
    public async Task InitializeAppliesSnapshotWithoutStartingRealDesktopServices()
    {
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
        await using var viewModel = new MainWindowViewModel(runtime);

        await viewModel.InitializeAsync();

        Assert.True(runtime.InitializeCalled);
        Assert.True(viewModel.IsReady);
        Assert.True(viewModel.HasActiveGame);
        Assert.Equal("Test Rally", viewModel.ActiveGameName);
        Assert.Equal("Test Stage", viewModel.CurrentTrack);
        Assert.Equal(3, viewModel.GameCount);
        Assert.Equal(4, viewModel.CoDriverCount);
        Assert.Equal(2, viewModel.OutputDeviceCount);
    }

    [AvaloniaFact]
    public async Task UserControlChangesAreForwardedThroughRuntimeContract()
    {
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot());
        await using var viewModel = new MainWindowViewModel(runtime);
        await viewModel.InitializeAsync();

        viewModel.PlaybackGainDb = PlaybackGain.MinimumDb;
        Assert.True(viewModel.IsMuted);
        Assert.Equal(PlaybackGain.MinimumDb, runtime.LastPlaybackGainDb);
        viewModel.PlaybackGainDb = -6;

        Assert.False(viewModel.IsMuted);
        Assert.Equal(-6, runtime.LastPlaybackGainDb);
        viewModel.ResetPlaybackGainCommand.Execute(null);
        Assert.Equal(0, runtime.LastPlaybackGainDb);
        Assert.False(viewModel.IsMuted);
    }

    [AvaloniaFact]
    public async Task GainSliderPreservesMigratedLevelUntilTheUserChangesIt()
    {
        var gain = PlaybackGain.FromLegacy(500);
        var controls = new SharedRuntimeControlsSnapshot([], null, [], null, false,
            gain, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var view = new ZTMZ.PacenoteTool.Avalonia.Views.HomeView { DataContext = vm };
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var slider = view.FindControl<Slider>("PlaybackGainSlider")!;
        Assert.Equal(-60, slider.Minimum);
        Assert.Equal(24, slider.Maximum);
        Assert.Equal(gain, slider.Value);
        Assert.Equal(gain, vm.PlaybackGainDb);
        Assert.Null(runtime.LastPlaybackGainDb);
        slider.Value = slider.Minimum;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsMuted);
        Assert.Equal(AvaloniaLocalization.Get("audioStatus.muted"), vm.PlaybackGainText);
        Assert.Equal(AvaloniaLocalization.Get("tray.noCodrivers"), vm.PlayExampleTooltip);
        Assert.Equal(0f, PlaybackGain.ToLinear(runtime.LastPlaybackGainDb!.Value));
        slider.Value = -6;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(-6, runtime.LastPlaybackGainDb);
        vm.ResetPlaybackGainCommand.Execute(null);
        Assert.Equal(0, runtime.LastPlaybackGainDb);
        Assert.False(vm.IsMuted);
    }

    [Fact]
    public void PackageDetailsAndExportResolveLegacyFoldersAndMixedCaseIds()
    {
        CoDriverPackage[] packages = [
            new() { Info = new() { Path = "A", id = "" } },
            new() { Info = new() { Path = "B", id = "" } },
            new() { Info = new() { Path = "C" } },
            new() { Info = new() { Path = "D", id = "OLD" } }
        ];
        var cards = DesktopRuntime.BuildVoiceCatalog(packages.Select(p => p.Info), []);
        Assert.Equal(4, cards.Count);
        foreach (var card in cards)
            Assert.Equal(card.PackagePath, DesktopRuntime.FindInstalledVoicePackage(packages, card.PackagePath, card.Id).Info.Path);
        Assert.Same(packages[3], DesktopRuntime.FindInstalledVoicePackage(packages, "D", "old"));
        Assert.Throws<InvalidOperationException>(() => DesktopRuntime.FindInstalledVoicePackage(packages, "missing", "old"));
    }

    [Fact]
    public void VoiceCatalogUsesLocalCoverageForCurrentPackagesAndPublishedCoverageForDownloads()
    {
        var local = new CoDriverPackageInfo
        {
            id = "test", name = "Test", version = "1", Path = Path.Combine(Path.GetTempPath(), "voice"),
            integrity_simple = .5f, integrity_normal = .4f, integrity_complex = .3f
        };
        var published = new CoDriverPackageUpdateDefinition
        {
            id = "test", name = "Test", version = "1",
            integrity_simple = 1, integrity_normal = 1, integrity_complex = 1
        };
        var status = new CoDriverPackageUpdateStatus(published, false, false, local.Path, local.version);
        var installed = Assert.Single(DesktopRuntime.BuildVoiceCatalog([local], [status]));
        Assert.Equal(local.Coverage, new VoicePackageChoice(installed).Coverage);
        published.version = "2";
        var update = Assert.Single(DesktopRuntime.BuildVoiceCatalog([local], [status with { NeedsUpdate = true }]));
        Assert.True(new VoicePackageChoice(update).Coverage.IsComplete);
        var download = Assert.Single(DesktopRuntime.BuildVoiceCatalog([], [status with { NeedsDownload = true }]));
        Assert.True(new VoicePackageChoice(download).Coverage.IsComplete);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HomeShowsCoverageAndOnlyExplainsFallbackWhenAvailable(bool fallbackEnabled)
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        var original = Config.Instance.UseDefaultSoundPackageForFallback;
        try
        {
            Config.Instance.UseDefaultSoundPackageForFallback = fallbackEnabled;
            var bundled = new CoDriverPackageInfo { id = ProfileManager.DEFAULT_CODRIVER_PACKAGE_ID, name = "Default" };
            var custom = new CoDriverPackageInfo { id = "test", name = "Test", version = "1", integrity_simple = .5f };
            var controls = new SharedRuntimeControlsSnapshot([bundled, custom], custom, [], null, false,
                0, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
            var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls });
            await using var vm = new MainWindowViewModel(runtime);
            await vm.InitializeAsync();
            var home = new Views.HomeView { DataContext = vm };
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var picker = home.FindControl<ComboBox>("CoDriverPicker")!;
            var hint = home.FindControl<TextBlock>("VoiceFallbackHint")!;
            Assert.Equal(fallbackEnabled, hint.IsVisible);
            var row = Assert.IsType<Grid>(picker.ItemTemplate!.Build(vm.SelectedCoDriver));
            row.DataContext = vm.SelectedCoDriver;
            var badge = Assert.Single(row.Children.OfType<Views.VoiceCoverageBadge>());
            Assert.Equal(custom.Coverage.Percent, badge.FindControl<TextBlock>("CoveragePercent")!.Text);
            picker.SelectedIndex = 0;
            Assert.False(hint.IsVisible);
            picker.SelectedIndex = 1;
            Assert.Equal(fallbackEnabled, hint.IsVisible);

            runtime.SetSnapshot(CreateReadySnapshot() with { Controls = controls with { Codrivers = [custom] } });
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(hint.IsVisible);
            runtime.SetSnapshot(CreateReadySnapshot() with { Controls = controls });
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(fallbackEnabled, hint.IsVisible);

            custom.integrity_simple = custom.integrity_normal = custom.integrity_complex = 1;
            runtime.SetSnapshot(CreateReadySnapshot() with { Controls = controls });
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(vm.SelectedCoDriver!.Coverage.IsComplete);
            Assert.False(hint.IsVisible);
        }
        finally
        {
            Config.Instance.UseDefaultSoundPackageForFallback = original;
        }
    }

    [AvaloniaFact]
    public async Task ActiveStageAllowsPreviewAndImmediateCoDriverSwitchFromHomeAndTray()
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        var first = new CoDriverPackageInfo { id = "a", name = "First", version = "1" };
        var second = new CoDriverPackageInfo { id = "b", name = "Second", version = "1", description = "Second voice" };
        var controls = new SharedRuntimeControlsSnapshot([first, second], first, [], null, true,
            0, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls });
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var home = new Views.HomeView { DataContext = vm };
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var picker = home.FindControl<ComboBox>("CoDriverPicker")!;
        IReadOnlyList<TrayMenuEntry> Tray() => Views.MainWindow.BuildTrayMenu(vm, () => { }, () => { });
        Assert.True(vm.IsStageActive);
        Assert.True(picker.IsEnabled);
        Assert.True(vm.PlayExampleCommand.CanExecute(null));
        vm.PlayExampleCommand.Execute(null);
        var other = Tray()[0].Children![1];
        Assert.True(other.IsEnabled);
        Assert.Equal(second.description, other.ToolTip);
        other.Activate!();
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, picker.SelectedIndex);
        Assert.True(Tray()[0].Children![1].IsChecked);
        Assert.True(Tray()[1].IsEnabled);
        Tray()[1].Activate!();
        Assert.Equal(2, runtime.PreviewRequests);

        picker.SelectedIndex = 0;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(Tray()[0].Children![0].IsChecked);
        Assert.Equal(new[] { CoDriverSelectionIdentity.Create(second), CoDriverSelectionIdentity.Create(first) },
            runtime.SelectionRequests);
        vm.PlaybackGainDb = PlaybackGain.MinimumDb;
        Assert.False(vm.PlayExampleCommand.CanExecute(null));
        Assert.False(Tray()[1].IsEnabled);
        Assert.Equal(AvaloniaLocalization.Get("tray.unmuteToPlayExample"), Tray()[1].ToolTip);
        Assert.True(Tray()[0].Children![1].IsEnabled);
        Assert.True(vm.IsStageActive);
    }

    [AvaloniaTheory]
    [InlineData("CoDriverPicker")]
    [InlineData("PlaybackDevicePicker")]
    public async Task RejectedAudioSelectionRestoresPickerWithoutASecondWrite(string pickerName)
    {
        var first = new CoDriverPackageInfo { id = "a", name = "First", version = "1" };
        var second = new CoDriverPackageInfo { id = "b", name = "Second", version = "1" };
        var speakers = new AudioOutputDeviceInfo("speakers", "Speakers", true);
        var headset = new AudioOutputDeviceInfo("headset", "Headset", false);
        var controls = new SharedRuntimeControlsSnapshot([first, second], first, [speakers, headset], speakers,
            false, 0, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls }) { RejectSelection = true };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var home = new Views.HomeView { DataContext = vm };
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var picker = home.FindControl<ComboBox>(pickerName)!;
        Assert.Equal(0, picker.SelectedIndex);
        picker.SelectedIndex = 1;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var expected = pickerName == "CoDriverPicker" ? CoDriverSelectionIdentity.Create(second) : headset.Id;
        Assert.Equal(expected, Assert.Single(runtime.SelectionRequests));
        Assert.Equal(0, picker.SelectedIndex);
        Assert.Equal(CoDriverSelectionIdentity.Create(first), vm.SelectedCoDriver?.Identity);
        Assert.Equal(speakers.Id, vm.SelectedOutputDevice?.Id);
    }

    [AvaloniaFact]
    public async Task RejectedVoiceSettingsRestoreEachPreviousValueIndependently()
    {
        var controls = new SharedRuntimeControlsSnapshot([], null, [], null, false,
            0, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls }) { RejectAudioSettings = true };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();

        vm.PlaybackAdjustSeconds = 1;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(controls.PlaybackAdjustSeconds, vm.PlaybackAdjustSeconds);
        vm.PlaybackSpeed = 1.2;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(controls.PlaybackSpeed, vm.PlaybackSpeed);
        vm.SilenceRemovalLevel = 1;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(controls.SilenceRemovalLevel, vm.SilenceRemovalLevel);
        vm.IntercomEffect = 50;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(controls.IntercomEffect, vm.IntercomEffect);
    }

    [AvaloniaTheory]
    [InlineData(-60, 0)]
    [InlineData(-6, -60)]
    public async Task FailedGainWriteRestoresSliderAndMuteState(double original, double requested)
    {
        var controls = new SharedRuntimeControlsSnapshot([], null, [], null, false,
            original, 0, 1, 0, 0, false, new RuntimeDashboardStatus("Stopped", 0, "", "", false));
        var runtime = new FakeDesktopRuntime(CreateReadySnapshot() with { Controls = controls }) { RejectAudioSettings = true };
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var home = new Views.HomeView { DataContext = vm };
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var slider = home.FindControl<Slider>("PlaybackGainSlider")!;
        var previousText = vm.PlaybackGainText;
        slider.Value = requested;
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(requested, runtime.LastPlaybackGainDb);
        Assert.Equal(original, vm.PlaybackGainDb);
        Assert.Equal(original, slider.Value);
        Assert.Equal(previousText, vm.PlaybackGainText);
        Assert.Equal(PlaybackGain.IsMuted(original), vm.IsMuted);
    }

    [AvaloniaTheory]
    [InlineData("overlayBackend.componentMissing")]
    [InlineData("overlayBackend.componentBlocked")]
    [InlineData("overlayBackend.componentInvalid")]
    [InlineData("overlayBackend.loadFailed")]
    [InlineData("overlayBackend.gameAccessDenied")]
    public async Task OverlayFailureSnapshotShowsActionAndPathWithExpandableDiagnosticsAndClearsAfterRecovery(string statusKey)
    {
        I18NLoader.Instance.Initialize([Path.Combine(RepositoryRoot(), "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
        I18NLoader.Instance.SetCulture("en-us");
        AvaloniaLocalization.ApplyCurrentCulture(global::Avalonia.Application.Current!);
        var ready = CreateReadySnapshot() with
        {
            NativeOverlay = new DesktopNativeOverlaySnapshot(true, true, false, 60, false, false,
                "Ready", false, "overlayBackend.windowActive")
        };
        var runtime = new FakeDesktopRuntime(ready);
        await using var vm = new MainWindowViewModel(runtime);
        await vm.InitializeAsync();
        var dashboard = new Views.DashboardView { DataContext = vm };
        var home = new Views.HomeView { DataContext = vm };
        var application = global::Avalonia.Application.Current!;
        var theme = application.Styles.OfType<FluentAvalonia.Styling.FluentAvaloniaTheme>().Any()
            ? null : new FluentAvalonia.Styling.FluentAvaloniaTheme();
        if (theme != null) application.Styles.Add(theme);
        var dashboardWindow = new Window { Width = 1000, Height = 900, Content = dashboard };
        var homeWindow = new Window { Width = 1200, Height = 900, Content = home };
        try
        {
            // Headless windows supply templates and inherited DataContext just as the desktop does.
            dashboardWindow.Show();
            homeWindow.Show();
            var failure = new OverlayFailureInfo(statusKey, @"C:\ZTMZ\components\overlay.dll",
                "System.IO.IOException: Test loader failure\n   at FakeOverlay.Load()");

            runtime.SetSnapshot(ready with
            {
                NativeOverlay = ready.NativeOverlay with { State = "Unavailable", BackendStatusKey = statusKey, Failure = failure }
            });
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.True(vm.HasOverlayFailure);
            Assert.True(dashboard.FindControl<StackPanel>("OverlayFailurePanel")!.IsVisible);
            var summary = dashboard.FindControl<TextBlock>("OverlayBackendStatusText")!.Text!;
            Assert.Equal(I18NLoader.Instance[statusKey], summary);
            if (statusKey == "overlayBackend.gameAccessDenied")
            {
                Assert.Contains("different administrator privileges", summary);
                Assert.Contains("security-software restrictions", summary);
                Assert.Contains("Pacenote playback remains available", summary);
                Assert.DoesNotContain("official package", summary);
            }
            else
            {
                Assert.Contains("official package", summary);
                Assert.Contains("Separate overlay window", summary);
            }
            if (statusKey == "overlayBackend.loadFailed") Assert.Contains("Restart the game", summary);
            Assert.Equal(failure.ComponentPath, dashboard.FindControl<TextBlock>("OverlayFailurePathText")!.Text);
            var expander = dashboard.FindControl<Expander>("OverlayDiagnosticsExpander")!;
            Assert.False(expander.IsExpanded);
            expander.IsExpanded = true;
            dashboardWindow.UpdateLayout();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(failure.ToDisplayText(), dashboard.FindControl<TextBox>("OverlayFailureDiagnosticsText")!.Text);
            Assert.DoesNotContain(failure.Details, summary);
            Assert.Contains(failure.ComponentPath!, vm.NativeOverlayStatusTooltip);
            Assert.Contains(summary, vm.NativeOverlayStatusTooltip);
            Assert.DoesNotContain(failure.Details, vm.NativeOverlayStatusTooltip);
            var homeStatus = home.FindControl<StackPanel>("NativeOverlayHomeStatus")!;
            ToolTip.SetIsOpen(homeStatus, true);
            homeWindow.UpdateLayout();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var tooltip = Assert.IsType<TextBlock>(ToolTip.GetTip(homeStatus));
            Assert.Equal(vm.NativeOverlayStatusTooltip, tooltip.Text);
            Assert.NotNull(dashboard.FindControl<Button>("CopyOverlayDiagnosticsButton"));

            runtime.SetSnapshot(ready);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasOverlayFailure);
            Assert.False(dashboard.FindControl<StackPanel>("OverlayFailurePanel")!.IsVisible);
            Assert.Equal(string.Empty, dashboard.FindControl<TextBlock>("OverlayFailurePathText")!.Text);
            Assert.Equal(string.Empty, dashboard.FindControl<TextBox>("OverlayFailureDiagnosticsText")!.Text);
            Assert.Equal(I18NLoader.Instance["overlayBackend.windowActive"],
                dashboard.FindControl<TextBlock>("OverlayBackendStatusText")!.Text);
            Assert.DoesNotContain(failure.ComponentPath!, tooltip.Text!);
            Assert.Equal(vm.NativeOverlayStatusTooltip, tooltip.Text);
        }
        finally
        {
            ToolTip.SetIsOpen(home.FindControl<StackPanel>("NativeOverlayHomeStatus")!, false);
            homeWindow.Close();
            dashboardWindow.Close();
            if (theme != null) application.Styles.Remove(theme);
        }
    }

    private static DesktopRuntimeSnapshot CreateReadySnapshot() => new(
        "Ready",
        new DesktopGameSnapshot(
            "Test Rally",
            "Test integration",
            string.Empty,
            DesktopGameConnectionState.Connected),
        "Test Stage",
        1,
        3,
        4,
        2,
        [],
        null,
        new DesktopNativeOverlaySnapshot(false, false, false, 60, false, false, "Unavailable", false),
        true,
        null);

    private sealed class FakeDesktopRuntime(DesktopRuntimeSnapshot snapshot) : IDesktopRuntime
    {
        public void SetSnapshot(DesktopRuntimeSnapshot value)
        {
            snapshot = value;
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }
        public List<bool> CatalogRequests { get; } = [];
        public bool FailOnline { get; set; }
        public string LocalId { get; set; } = "local";
        public event EventHandler? SnapshotChanged;
        public IGame? CurrentGame => null;
        public IReadOnlyList<IGame> Games => [];
        public bool InitializeCalled { get; private set; }
        public Task Disposal { get; set; } = Task.CompletedTask;
        public int DisposeCalls { get; private set; }
        public double? LastPlaybackGainDb { get; private set; }
        public bool RejectAudioSettings { get; init; }
        public bool RejectSelection { get; init; }
        public List<string> SelectionRequests { get; } = [];
        public int PreviewRequests { get; private set; }
        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            InitializeCalled = true;
            return Task.CompletedTask;
        }
        public DesktopRuntimeSnapshot GetSnapshot() => snapshot;
        public void ReloadDashboards() => SnapshotChanged?.Invoke(this, EventArgs.Empty);
        public bool SetNativeOverlayEnabled(bool enabled) => true;
        public bool SetNativeOverlayFrameRateLock(bool enabled) => true;
        public bool SetNativeOverlayFrameRate(int frameRate) => true;
        public bool SetNativeOverlayTopMost(bool enabled) => true;
        public bool SetWebDashboardEnabled(bool enabled) => true;
        public bool ConfigureWebDashboard(int port, int targetFrameRate) => true;
        public bool TrySelectCodriver(string identity) { SelectionRequests.Add(identity); return !RejectSelection; }
        public bool TrySelectOutputDevice(string id) { SelectionRequests.Add(id); return !RejectSelection; }
        public bool SetPlaybackGainDb(double volume) { LastPlaybackGainDb = volume; return !RejectAudioSettings; }
        public bool SetPlaybackAdjustSeconds(double seconds) => !RejectAudioSettings;
        public bool SetPlaybackSpeed(double speed) => !RejectAudioSettings;
        public bool SetSilenceRemovalLevel(int level) => !RejectAudioSettings;
        public bool SetIntercomEffect(int effect) => !RejectAudioSettings;
        public bool TryPlayExample() { PreviewRequests++; return true; }
        public Task<IReadOnlyList<VoicePackageSnapshot>> GetVoicePackagesAsync(
            CancellationToken cancellationToken = default, bool checkOnline = true)
        {
            CatalogRequests.Add(checkOnline);
            if (checkOnline && FailOnline) throw new HttpRequestException("offline");
            return Task.FromResult<IReadOnlyList<VoicePackageSnapshot>>([
                new(LocalId, "Local", "", "", "", "", "1.0", "1.0", "local", "", false, false, true, 1, 1, 1)]);
        }
        public bool AllowUninstall { get; set; }
        public (string Path, string Id, string Version)? Uninstalled { get; private set; }
        public bool CanUninstallVoicePackage(string path, string id) => AllowUninstall;
        public Task UninstallVoicePackageAsync(string path, string id, string installedVersion)
        {
            Uninstalled = (path, id, installedVersion);
            return Task.CompletedTask;
        }
        public IReadOnlyList<VoicePackageSnapshot>? CachedPackages { get; set; }
        public Task<IReadOnlyList<VoicePackageSnapshot>?> GetCachedVoicePackagesAsync() => Task.FromResult(CachedPackages);
        public Task Installation { get; init; } = Task.CompletedTask;
        public IProgress<CoDriverPackageUpdateProgress>? Progress { get; private set; }
        public Task InstallVoicePackageAsync(
            VoicePackageSnapshot package,
            IProgress<CoDriverPackageUpdateProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Progress = progress;
            return Installation;
        }
        public Task ImportVoicePackageAsync(string archivePath, string? existingPackagePath = null) =>
            Task.CompletedTask;
        public Task<CoDriverPackageImportPlan> InspectVoicePackageImportAsync(string archivePath) =>
            throw new NotSupportedException();
        public Task ExportVoicePackageAsync(string path, string id, string archivePath) => Task.CompletedTask;
        public Task<IReadOnlyList<VoicePackageTokenSnapshot>> GetVoicePackageDetailsAsync(string path, string id) =>
            Task.FromResult<IReadOnlyList<VoicePackageTokenSnapshot>>([]);
        public void PlayVoicePackageFile(string path) { }
        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return new ValueTask(Disposal);
        }
    }
}
