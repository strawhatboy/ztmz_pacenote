using System;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using ZTMZ.PacenoteTool.Core;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Avalonia.ViewModels;
using ZTMZ.PacenoteTool.Base;
#if WINDOWS
using ZTMZ.PacenoteTool.Platform.Windows;
#else
using ZTMZ.PacenoteTool.Platform.Linux;
#endif

namespace ZTMZ.PacenoteTool.Avalonia.Views;

public sealed partial class MainWindow : FAAppWindow
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly ListBox _navigationList;
    private readonly Grid _pageHost;
    private readonly FABreadcrumbBar _navigationBreadcrumb;
    private readonly Dictionary<string, Control> _pages;
    private readonly GeneralSettingsViewModel _generalSettingsViewModel;
    private readonly PlaySettingsViewModel _playSettingsViewModel;
    private readonly ISystemNotificationService _systemNotificationService;
    private MainWindowViewModel? _viewModel;
    private bool _exitRequested;
    private bool _skipClosePrompt;
    private bool _closeFlowActive;
    private AvaloniaTrayService? _trayService;

    internal MainWindow(MainWindowViewModel viewModel)
    {
        AvaloniaXamlLoader.Load(this);
        ((Window)this).Title = viewModel.WindowTitle;
        var windowIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(windowIconPath))
        {
            ((Window)this).Icon = new WindowIcon(windowIconPath);
        }
        SplashScreen = new ZtmzApplicationSplashScreen(viewModel);
        var customTitleBar = this.FindControl<Grid>("CustomTitleBar") ??
            throw new InvalidOperationException("Custom title bar was not created.");
        var titleBarActions = this.FindControl<StackPanel>("TitleBarActions") ??
            throw new InvalidOperationException("Title bar actions were not created.");
        var usesWindowsTitleBar = OperatingSystem.IsWindows();
        TitleBar.ExtendsContentIntoTitleBar = usesWindowsTitleBar;
        customTitleBar.IsVisible = true;
        titleBarActions.Margin = usesWindowsTitleBar
            ? new Thickness(0, 0, 142, 0)
            : new Thickness(0, 0, 12, 0);

        _navigationList = this.FindControl<ListBox>("NavigationList") ??
            throw new InvalidOperationException("Navigation list was not created.");
        _pageHost = this.FindControl<Grid>("PageHost") ??
            throw new InvalidOperationException("Page host was not created.");
        _navigationBreadcrumb = this.FindControl<FABreadcrumbBar>("NavigationBreadcrumb") ??
            throw new InvalidOperationException("Navigation breadcrumb was not created.");
        _navigationBreadcrumb.ItemClicked += OnNavigationBreadcrumbItemClicked;
        var homeNavigationItem = this.FindControl<ListBoxItem>("HomeNavigationItem") ??
            throw new InvalidOperationException("Home navigation item was not created.");

        _generalSettingsViewModel = new GeneralSettingsViewModel();
        _generalSettingsViewModel.NotificationRequested += OnSystemNotificationRequested;
        _generalSettingsViewModel.LogDirectoryViewRequested += OnLogDirectoryViewRequested;
        _playSettingsViewModel = new PlaySettingsViewModel();
        _pages = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase)
        {
            ["home"] = new HomeView(),
            // Startup update checks and subscription monitoring use these pages before navigation.
            ["about"] = new AboutView(),
            ["championship"] = new ChampionshipView()
        };

        var championship = (ChampionshipView)_pages["championship"];
        this.FindControl<global::Avalonia.Controls.Shapes.Ellipse>("ChampionshipUpdateDot")!.DataContext = championship.Model;
        championship.Model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(championship.Model.IsDetail) or nameof(championship.Model.SelectedChampionship))
                viewModel.ChampionshipDetailName = championship.Model.IsDetail ? championship.Model.SelectedChampionship?.Name : null;
        };
        _navigationList.SelectionChanged += OnNavigationSelectionChanged;
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        AvaloniaLocalization.CultureChanged += OnCultureChanged;
        DataContext = viewModel;
        InitializeTray();
#if WINDOWS
        _systemNotificationService = new WindowsSystemNotificationService(
            () => _trayService?.GetPlatformImplementation());
#else
        _systemNotificationService = new LinuxSystemNotificationService();
#endif
        foreach (var page in _pages.Values)
        {
            page.IsVisible = false;
            _pageHost.Children.Add(page);
        }
        _navigationList.SelectedItem = homeNavigationItem;
        ShowPage("home");
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs eventArgs)
    {
        if (!eventArgs.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            IsInteractiveTitleBarElement(eventArgs.Source))
        {
            return;
        }

        if (eventArgs.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
            eventArgs.Handled = true;
            return;
        }

        BeginMoveDrag(eventArgs);
        eventArgs.Handled = true;
    }

    internal static bool IsInteractiveTitleBarElement(object? source)
    {
        for (var visual = source as Visual; visual != null; visual = visual.GetVisualParent())
        {
            if (visual is Button or TextBox)
            {
                return true;
            }
        }

        return false;
    }

    private void OnNavigationSelectionChanged(
        object? sender,
        SelectionChangedEventArgs eventArgs)
    {
        if (_navigationList.SelectedItem is ListBoxItem item &&
            item.Tag is string pageKey)
        {
            ShowPage(pageKey);
            if (string.Equals(pageKey, "general", StringComparison.OrdinalIgnoreCase))
            {
                _generalSettingsViewModel.RefreshFromConfig();
            }
        }
    }

    private void OnAboutNavigationClick(object? sender, global::Avalonia.Interactivity.RoutedEventArgs eventArgs)
    {
        ShowPage("about");
        _navigationList.SelectedItem = null;
        eventArgs.Handled = true;
    }

    private Control? GetOrCreatePage(string pageKey, bool visible)
    {
        if (_pages.TryGetValue(pageKey, out var page))
            return page;

        page = pageKey.ToLowerInvariant() switch
        {
            "general" => new GeneralView { DataContext = _generalSettingsViewModel },
            "games" => new GamesView(),
            "codriver" => new CoDriverView(),
            "dashboard" => new DashboardView(),
            "play" => new PlayView { DataContext = _playSettingsViewModel },
            "replay" when _viewModel is { } vm => new ReplayExportView { DataContext = new ReplayExportViewModel(vm.Runtime) },
            "scripteditor" => new ScriptEditorView(),
            _ => null
        };
        if (page is null) return null;

        // Keep NativeWebView attached to one parent. Search creates hidden pages
        // so their localized labels are available without changing navigation.
        page.IsVisible = visible;
        _pages.Add(pageKey, page);
        _pageHost.Children.Add(page);
        return page;
    }

    private void ShowPage(string pageKey)
    {
        foreach (var child in _pageHost.Children)
            child.IsVisible = false;

        var page = GetOrCreatePage(pageKey, visible: true);
        if (page is null) return;

        if (pageKey != "codriver" && _viewModel?.EditingVoiceProject == true &&
            _pages.TryGetValue("codriver", out var voicePage) && voicePage is CoDriverView voices)
            voices.CloseEditor();
        if (pageKey != "championship" && _pages["championship"] is ChampionshipView { Model.IsDetail: true } previous)
            previous.Model.BackCommand.Execute(null);
        page.IsVisible = true;
        if (page is CoDriverView) _viewModel?.ApplyVoiceCatalogOrder();
        if (page is ChampionshipView championship) _ = championship.EnsureLoadedAsync();
        if (page.DataContext is ReplayExportViewModel replay) _ = replay.RefreshAsync();
        _viewModel?.SetActiveNavigationPage(pageKey);
    }

    private readonly Dictionary<string, Border> _searchTargets = new();
    private Action? _clearSearchHighlight;
    private int _searchHighlightVersion;

    private void OnSettingsSearchFocus(object? sender, global::Avalonia.Interactivity.RoutedEventArgs args)
    {
        this.FindControl<Popup>("SettingsSearchPopup")!.IsOpen =
            !string.IsNullOrWhiteSpace(this.FindControl<TextBox>("SettingsSearchBox")!.Text);
    }

    private void OnSettingsSearchKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            this.FindControl<Popup>("SettingsSearchPopup")!.IsOpen = false;
            args.Handled = true;
        }
        else if (sender == this.FindControl<TextBox>("SettingsSearchBox") && args.Key == Key.Enter)
        {
            var results = this.FindControl<ListBox>("SettingsSearchResults")!;
            if (results.Items.Count > 0)
            {
                results.SelectedIndex = 0;
                args.Handled = true;
            }
        }
    }

    private void OnSettingsSearchChanged(object? sender, TextChangedEventArgs args)
    {
        if (_pages == null || sender is not TextBox box) return;
        var list = this.FindControl<ListBox>("SettingsSearchResults")!;
        var query = box.Text ?? string.Empty;
        _searchTargets.Clear();
        if (string.IsNullOrWhiteSpace(query))
        {
            list.ItemsSource = null;
            list.IsVisible = false;
            this.FindControl<TextBlock>("SettingsSearchEmpty")!.IsVisible = false;
            this.FindControl<Popup>("SettingsSearchPopup")!.IsOpen = false;
            return;
        }

        var entries = new List<SettingSearchEntry>();
        var titles = new Dictionary<string, string>();
        var pages = new[] { ("general", "tabs.general"), ("play", "tabs.playback"),
            ("codriver", "tabs.voices"), ("dashboard", "tabs.dashboard"), ("replay", "tabs.replay") };
        var localized = I18NLoader.Instance.Resources?.GetValueOrDefault(I18NLoader.Instance.CurrentCultureName);
        foreach (var (page, title) in pages)
        {
            var view = GetOrCreatePage(page, visible: false);
            if (view is null) continue;
            foreach (var border in view.GetLogicalDescendants().OfType<Border>()
                         .Where(b => b.Classes.Contains("setting-card") || b.Classes.Contains("search-setting")))
            {
                var labels = border.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text)
                    .Where(t => !string.IsNullOrWhiteSpace(t)).Cast<string>().ToArray();
                if (labels.Length == 0) continue;
                var anchor = $"{page}:{entries.Count}";
                titles[anchor] = labels[0];
                _searchTargets[anchor] = border;
                // Include resource keys so English searches work in a translated UI too.
                var keys = labels.Concat(localized?.Where(p => labels.Contains(p.Value)).Select(p => p.Key)
                    ?? Enumerable.Empty<string>()).ToArray();
                entries.Add(new(page, title, anchor, keys));
            }
        }
        string Translate(string key) => titles.GetValueOrDefault(key) ?? AvaloniaLocalization.Get(key);
        var english = I18NLoader.Instance.Resources?.GetValueOrDefault("en-us");
        var results = SettingsSearchIndex.Search(entries, query, Translate,
            key => english?.GetValueOrDefault(key) ?? key);
        list.ItemsSource = results;
        list.IsVisible = results.Count > 0;
        this.FindControl<TextBlock>("SettingsSearchEmpty")!.IsVisible = results.Count == 0;
        this.FindControl<Popup>("SettingsSearchPopup")!.IsOpen = box.IsFocused;
    }

    private async void OnSettingsSearchSelected(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not ListBox { SelectedItem: SettingSearchResult result } ||
            !_searchTargets.TryGetValue(result.Entry.Anchor, out var target)) return;
        this.FindControl<Popup>("SettingsSearchPopup")!.IsOpen = false;
        ShowPage(result.Entry.PageId);
        _navigationList.SelectedItem = _navigationList.Items.OfType<ListBoxItem>()
            .FirstOrDefault(i => Equals(i.Tag, result.Entry.PageId));
        if (result.Entry.PageId == "codriver") _viewModel?.OpenVoiceSettingsCommand.Execute(null);
        this.FindControl<TextBox>("SettingsSearchBox")!.Text = string.Empty;
        foreach (var section in target.GetLogicalAncestors().OfType<Expander>())
            section.IsExpanded = true;
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        target.BringIntoView();
        _clearSearchHighlight?.Invoke();
        var highlightVersion = ++_searchHighlightVersion;
        var oldBrush = target.BorderBrush;
        var oldThickness = target.BorderThickness;
        target.SetCurrentValue(Border.BorderBrushProperty, Brushes.Goldenrod);
        target.SetCurrentValue(Border.BorderThicknessProperty, new Thickness(2));
        _clearSearchHighlight = () =>
        {
            target.SetCurrentValue(Border.BorderBrushProperty, oldBrush);
            target.SetCurrentValue(Border.BorderThicknessProperty, oldThickness);
        };
        await System.Threading.Tasks.Task.Delay(2000);
        if (highlightVersion == _searchHighlightVersion)
        {
            _clearSearchHighlight?.Invoke();
            _clearSearchHighlight = null;
        }
    }

    private void OnNavigationBreadcrumbItemClicked(
        FABreadcrumbBar sender,
        FABreadcrumbBarItemClickedEventArgs eventArgs)
    {
        if (eventArgs.Index == 0 && _viewModel?.ActiveNavigationPage == "championship")
        {
            ((ChampionshipView)_pages["championship"]).Model.BackCommand.Execute(null);
            return;
        }
        if (eventArgs.Index != 0 || _viewModel == null ||
            !string.Equals(_viewModel.ActiveNavigationPage, "codriver", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_viewModel.EditingVoiceProject && _pages.TryGetValue("codriver", out var voicePage) && voicePage is CoDriverView voices)
            voices.CloseEditor();
        else if (_viewModel.IsVoiceSettingsOpen)
            _viewModel.CloseVoiceSettingsCommand.Execute(null);
        else if (_viewModel.IsVoicePackageDetailsOpen)
            _viewModel.CloseVoicePackageDetailsCommand.Execute(null);
    }

    private void OnDataContextChanged(object? sender, EventArgs eventArgs)
    {
        DetachViewModel();
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel != null)
        {
            _viewModel.NavigationRequested += OnNavigationRequested;
            _viewModel.SystemNotificationRequested += OnSystemNotificationRequested;
            _viewModel.FolderOpenRequested += OnFolderOpenRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.CoDrivers.CollectionChanged += OnCoDriversCollectionChanged;
            UpdateTrayMenu();
        }
    }

    private void DetachViewModel()
    {
        if (_viewModel != null)
        {
            _viewModel.NavigationRequested -= OnNavigationRequested;
            _viewModel.SystemNotificationRequested -= OnSystemNotificationRequested;
            _viewModel.FolderOpenRequested -= OnFolderOpenRequested;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.CoDrivers.CollectionChanged -= OnCoDriversCollectionChanged;
            _viewModel = null;
        }
    }

    private readonly System.Threading.CancellationTokenSource _championshipChecks = new();

    private void OnOpened(object? sender, EventArgs eventArgs)
    {
        _ = ((ChampionshipView)_pages["championship"]).Model.MonitorSubscriptionsAsync(_championshipChecks.Token);
        LocalBridgeDialogs.NotifyWindowReady();
#if WINDOWS
        if (Config.Instance.StartMinimizedToTray && _trayService != null)
        {
            Hide();
        }
#endif
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (_exitRequested)
        {
            return;
        }

        eventArgs.Cancel = true;
        if (_closeFlowActive)
        {
            return;
        }

        _closeFlowActive = true;
        try
        {
            if (!_skipClosePrompt && Config.Instance.ShowClosePrompt && !await ConfirmCloseAsync())
            {
                return;
            }

#if WINDOWS
            if (!_skipClosePrompt && Config.Instance.CloseWindowToMinimize && _trayService != null)
            {
                Hide();
                return;
            }
#endif

            if (!_skipClosePrompt && _pages.TryGetValue("scriptEditor", out var scriptEditorPage) &&
                scriptEditorPage is ScriptEditorView scriptEditor &&
                !await scriptEditor.ConfirmDiscardChangesAsync())
            {
                return;
            }

            // Keep the dispatcher alive while runtime shutdown closes the HUD
            // and WebView finishes its asynchronous native cleanup.
            _updateLifetime.Cancel();
            IsEnabled = false;
            if (_viewModel != null)
                await _viewModel.DisposeAsync();
#if !WINDOWS
            var hasGtkWebView = this.GetVisualDescendants().OfType<NativeWebView>()
                .Any(view => view.TryGetPlatformHandle() is global::Avalonia.Platform.IGtkWebViewPlatformHandle);
#endif
            _pageHost.Children.Clear();
            foreach (var page in _pages.Values.OfType<IAsyncDisposable>())
                await page.DisposeAsync();

            // The overlay host posts its window close to this dispatcher.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
#if !WINDOWS
            await LinuxOverlayGtkInterop.DrainPendingCallbacksAsync(hasGtkWebView);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
#endif
            _exitRequested = true;
            Close();
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to finish Avalonia shutdown.");
            IsEnabled = true;
        }
        finally
        {
            _closeFlowActive = false;
        }
    }

    private async Task<bool> ConfirmCloseAsync()
    {
        var closeToExit = new RadioButton
        {
            Content = AvaloniaLocalization.Get("ui.closeToExit"),
            IsChecked = !Config.Instance.CloseWindowToMinimize,
            GroupName = "CloseBehavior"
        };
        var closeToTray = new RadioButton
        {
            Content = AvaloniaLocalization.Get("ui.closeToMinimize"),
            IsChecked = Config.Instance.CloseWindowToMinimize,
            GroupName = "CloseBehavior",
            IsVisible = OperatingSystem.IsWindows()
        };
        var dontShowAgain = new CheckBox
        {
            Content = AvaloniaLocalization.Get("dialog.closePrompt.dontShowAgain")
        };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(closeToExit);
        content.Children.Add(closeToTray);
        content.Children.Add(dontShowAgain);

        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = AvaloniaLocalization.Get("ui.closeBehavior"),
            Content = content,
            PrimaryButtonText = AvaloniaLocalization.Get("dialog.closePrompt.ok"),
            CloseButtonText = AvaloniaLocalization.Get("dialog.closePrompt.cancel"),
            DefaultButton = FAContentDialogButton.Primary
        });
        var result = await dialog.ShowAsync(this);
        if (result != FAContentDialogResult.Primary)
        {
            return false;
        }

        Config.Instance.CloseWindowToMinimize = closeToTray.IsVisible && closeToTray.IsChecked == true;
        Config.Instance.ShowClosePrompt = dontShowAgain.IsChecked != true;
        Config.Instance.SaveUserConfig();
        return true;
    }

    internal void RequestDataFolderMigrationShutdown()
    {
        _skipClosePrompt = true;
        Close();
    }

    private void OnClosed(object? sender, EventArgs eventArgs)
    {
        _updateLifetime.Cancel();
        _updateLifetime.Dispose();
        _championshipChecks.Cancel();
        _championshipChecks.Dispose();
        AvaloniaLocalization.CultureChanged -= OnCultureChanged;
        _generalSettingsViewModel.NotificationRequested -= OnSystemNotificationRequested;
        _generalSettingsViewModel.LogDirectoryViewRequested -= OnLogDirectoryViewRequested;
        _generalSettingsViewModel.Dispose();
        _playSettingsViewModel.Dispose();
        DetachViewModel();
        if (_trayService != null)
        {
            _trayService.ShowRequested -= OnTrayShowRequested;
            _trayService.Dispose();
        }
        if (_systemNotificationService is IDisposable disposableNotificationService)
        {
            disposableNotificationService.Dispose();
        }
    }

    private void OnCultureChanged(object? sender, EventArgs eventArgs)
    {
        UpdateTrayMenu();
    }

    private void OnSystemNotificationRequested(string title, string message) =>
        _ = ShowSystemNotificationAsync(title, message);

    private async void OnFolderOpenRequested(string directory)
    {
        if (await DesktopFolderLauncher.TryOpenAsync(directory))
        {
            return;
        }

        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = AvaloniaLocalization.Get("settings.tooltip.viewLogs"),
            Content = new SelectableTextBlock
            {
                Text = string.Format(AvaloniaLocalization.Get("settings.tooltip.folderOpenFailed"), directory),
                TextWrapping = TextWrapping.Wrap,
                Width = 560
            },
            CloseButtonText = AvaloniaLocalization.Get("dialog.common.btn_ok")
        });
        await dialog.ShowAsync(this);
    }

    private async void OnLogDirectoryViewRequested(string directory)
    {
        var content = await Task.Run(() => ReadRecentLogs(directory));
        var dialog = FaContentDialogFactory.Create(new FAContentDialog
        {
            Title = AvaloniaLocalization.Get("settings.tooltip.viewLogs"),
            Content = new ScrollViewer
            {
                Width = 800,
                Height = 560,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new SelectableTextBlock
                {
                    Text = content,
                    TextWrapping = TextWrapping.Wrap
                }
            },
            CloseButtonText = AvaloniaLocalization.Get("dialog.common.btn_ok")
        });
        await dialog.ShowAsync(this);
    }

    private static string ReadRecentLogs(string directory)
    {
        try
        {
            var files = new DirectoryInfo(directory)
                .EnumerateFiles("*.log", SearchOption.TopDirectoryOnly)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Take(3)
                .ToArray();
            if (files.Length == 0)
            {
                return directory + Environment.NewLine + Environment.NewLine + "No log files have been written yet.";
            }

            var sections = new List<string> { directory };
            foreach (var file in files)
            {
                sections.Add(string.Empty);
                sections.Add($"===== {file.Name} =====");
                sections.Add(File.ReadAllText(file.FullName));
            }

            return string.Join(Environment.NewLine, sections);
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Could not load logs for the in-app viewer.");
            return directory + Environment.NewLine + Environment.NewLine + exception.Message;
        }
    }

    private async Task ShowSystemNotificationAsync(string title, string message)
    {
        try
        {
            if (!await _systemNotificationService.TryShowAsync(new SystemNotification(title, message)))
            {
                Logger.Debug("The operating system did not accept the requested notification.");
            }
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Failed to dispatch an operating-system notification.");
        }
    }

    private void OnTrayShowRequested(object? sender, EventArgs eventArgs)
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void RequestTrayExit()
    {
        _skipClosePrompt = true;
        Close();
    }

    private void InitializeTray()
    {
        var trayIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app_tray.ico");
        if (!File.Exists(trayIconPath))
        {
            return;
        }

        _trayService = new AvaloniaTrayService(trayIconPath);
        _trayService.ShowRequested += OnTrayShowRequested;
        UpdateTrayMenu();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName is nameof(MainWindowViewModel.SelectedCoDriver) or
            nameof(MainWindowViewModel.IsReady) or
            nameof(MainWindowViewModel.IsStageActive) or
            nameof(MainWindowViewModel.IsMuted) or
            nameof(MainWindowViewModel.IsWebDashboardEnabled) or
            nameof(MainWindowViewModel.DashboardUrl) or
            nameof(MainWindowViewModel.DashboardStatus))
        {
            UpdateTrayMenu();
        }
    }

    private void OnCoDriversCollectionChanged(object? sender, NotifyCollectionChangedEventArgs eventArgs) =>
        UpdateTrayMenu();

    private void UpdateTrayMenu()
    {
        if (_trayService == null)
        {
            return;
        }

        var viewModel = _viewModel;
        if (viewModel == null)
        {
            return;
        }

        var selectedName = viewModel.SelectedCoDriver?.DisplayName ??
            AvaloniaLocalization.Get("tray.noCodrivers");
        var codriverItems = new List<TrayMenuEntry>();
        if (viewModel.CoDrivers.Count == 0)
        {
            codriverItems.Add(new TrayMenuEntry(
                AvaloniaLocalization.Get("tray.noCodrivers"),
                IsEnabled: false));
        }
        else
        {
            foreach (var codriver in viewModel.CoDrivers)
            {
                var option = codriver;
                codriverItems.Add(new TrayMenuEntry(
                    option.DisplayName,
                    IsEnabled: !viewModel.IsStageActive,
                    IsChecked: string.Equals(
                        option.Identity,
                        viewModel.SelectedCoDriver?.Identity,
                        StringComparison.Ordinal),
                    ToggleType: TrayMenuToggleType.Radio,
                    ToolTip: viewModel.IsStageActive
                        ? AvaloniaLocalization.Get("tray.unavailableDuringStage")
                        : option.Description,
                    Activate: () => viewModel.SelectedCoDriver = option));
            }
        }

        codriverItems.Add(TrayMenuEntry.Separator());
        codriverItems.Add(new TrayMenuEntry(
            AvaloniaLocalization.Get("tray.manageCodrivers"),
            Activate: () => viewModel.MoreCoDriverSettingsCommand.Execute(null)));

        var canPlayExample = viewModel.PlayExampleCommand.CanExecute(null);
        var playExampleToolTip = canPlayExample
            ? AvaloniaLocalization.Get("ui.tooltip.btn_playExample")
            : viewModel.IsStageActive
                ? AvaloniaLocalization.Get("tray.unavailableDuringStage")
                : viewModel.IsMuted
                    ? AvaloniaLocalization.Get("tray.unmuteToPlayExample")
                    : AvaloniaLocalization.Get("tray.noCodrivers");
        var dashboardToolTip = !viewModel.IsWebDashboardEnabled
            ? AvaloniaLocalization.Get("tray.webDashboardStopped")
            : !string.IsNullOrWhiteSpace(viewModel.DashboardUrl)
                ? AvaloniaLocalization.Get("tray.webDashboardRunning")
                : viewModel.DashboardStatus;

        var entries = new List<TrayMenuEntry>
        {
            new(
                AvaloniaLocalization.Format("tray.codriver", selectedName),
                Children: codriverItems),
            new(
                AvaloniaLocalization.Get("ui.btn_playExample"),
                IsEnabled: canPlayExample,
                ToolTip: playExampleToolTip,
                Activate: () => viewModel.PlayExampleCommand.Execute(null)),
            new(
                AvaloniaLocalization.Get("tray.muteAudio"),
                IsChecked: viewModel.IsMuted,
                ToggleType: TrayMenuToggleType.CheckBox,
                Activate: () => viewModel.IsMuted = !viewModel.IsMuted),
            TrayMenuEntry.Separator(),
            new(
                AvaloniaLocalization.Get("tray.webDashboard"),
                IsChecked: viewModel.IsWebDashboardEnabled,
                ToggleType: TrayMenuToggleType.CheckBox,
                ToolTip: dashboardToolTip,
                Activate: () => viewModel.IsWebDashboardEnabled = !viewModel.IsWebDashboardEnabled),
            TrayMenuEntry.Separator(),
            new(
                AvaloniaLocalization.Get("ui.showMainUI"),
                Activate: OnTrayShow),
            new(
                AvaloniaLocalization.Get("ui.closeToExit"),
                Activate: RequestTrayExit)
        };

        _trayService.UpdateMenu(viewModel.WindowTitle, entries);
    }

    private void OnTrayShow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void OnNavigationRequested(object? sender, string pageKey)
    {
        var item = _navigationList.Items
            .OfType<ListBoxItem>()
            .FirstOrDefault(candidate => string.Equals(
                candidate.Tag as string,
                pageKey,
                StringComparison.OrdinalIgnoreCase));
        if (item != null)
        {
            _navigationList.SelectedItem = item;
        }
    }
}
