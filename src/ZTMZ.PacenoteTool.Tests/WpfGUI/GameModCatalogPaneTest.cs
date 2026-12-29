using System.Collections;
using System.Reflection;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ZTMZ.PacenoteTool.UI.Windows.Game;
using ZTMZ.PacenoteTool.WpfGUI.Views;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

// WPF diagnostics read the process-wide loader when binding. Initialize it before any
// of these tests run, and keep other test collections from observing the temporary locale.
[CollectionDefinition("WpfLocalization", DisableParallelization = true)]
public sealed class WpfLocalizationCollection : ICollectionFixture<WpfLocalizationFixture>;

public sealed class WpfLocalizationFixture : IDisposable
{
    private static readonly FieldInfo InstanceField = typeof(I18NLoader)
        .GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? _previous = InstanceField.GetValue(null);

    public WpfLocalizationFixture()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "ZTMZ.PacenoteTool.I18N", "lang")))
            root = root.Parent;
        Assert.NotNull(root);
        InstanceField.SetValue(null, null);
        try
        {
            I18NLoader.Instance.Initialize([Path.Combine(root.FullName, "src", "ZTMZ.PacenoteTool.I18N", "lang")]);
            I18NLoader.Instance.SetCulture("en-us");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose() => InstanceField.SetValue(null, _previous);
}

[Collection("WpfLocalization")]
public sealed class GameModCatalogPaneTest
{
    [Theory]
    [InlineData(GameModActionKind.Install)]
    [InlineData(GameModActionKind.Update)]
    [InlineData(GameModActionKind.Uninstall)]
    [InlineData(GameModActionKind.AddToExternalManager)]
    [InlineData(GameModActionKind.OpenExternalManager)]
    public void ProgressAndResultsStayInsideTheTargetCard(GameModActionKind action) => RunSta(async () =>
    {
        var manager = new ControlledManager();
        using var pane = CreatePane(manager);
        await Invoke(pane, "RefreshRowsAsync", false);
        var row = Row(pane, "first");
        var other = Row(pane, "second");
        var operation = Invoke(pane, "ExecuteActionAsync", Request(row, action));
        Assert.True(Visible(Get<ProgressBar>(row, "Progress")));
        Assert.True(Visible(Get<Button>(row, "Cancel")));
        Assert.True(Get<Button>(row, "Cancel").IsEnabled);
        Assert.False(Get<Panel>(row, "Actions").IsEnabled);
        Assert.False(Get<Panel>(other, "Actions").IsEnabled);
        Assert.False(Visible(Get<ProgressBar>(other, "Progress")));
        Assert.False(Visible(Field<ProgressBar>(pane, "_catalogProgress")));
        Assert.Equal(action, manager.Action);
        Assert.Equal("first", manager.ModId);

        manager.Progress!.Report(new GameModOperationProgress(.42, "gameMods.progress.downloading"));
        await Pump();
        Assert.Equal(.42, Get<ProgressBar>(row, "Progress").Value, 4);
        Assert.False(Get<ProgressBar>(row, "Progress").IsIndeterminate);
        Assert.Contains("42", Get<TextBlock>(row, "Message").Text);
        manager.Progress.Report(new GameModOperationProgress(null, "gameMods.progress.installing"));
        await Pump();
        Assert.True(Get<ProgressBar>(row, "Progress").IsIndeterminate);

        // A second action and refresh cannot replace a running card or its cancellation control.
        await Invoke(pane, "ExecuteActionAsync", Request(other, action));
        await Invoke(pane, "RefreshRowsAsync", false);
        Assert.Equal(1, manager.Executions);
        Assert.Same(row, Row(pane, "first"));
        manager.Completion.SetResult(new GameModOperationResult(true, "Operation finished", false));
        await operation;
        row = Row(pane, "first");
        Assert.Equal("Operation finished", Get<TextBlock>(row, "Message").Text);
        Assert.False(Visible(Get<ProgressBar>(row, "Progress")));
        Assert.False(Visible(Get<Button>(row, "Cancel")));
        Assert.True(Get<Panel>(row, "Actions").IsEnabled);
        Assert.False(Visible(Get<StackPanel>(Row(pane, "second"), "Operation")));
        // Late queued reports cannot overwrite the retained result, even after a refresh.
        manager.Progress.Report(new GameModOperationProgress(.9, "late-progress"));
        await Pump();
        await Invoke(pane, "RefreshRowsAsync", false);
        Assert.Equal("Operation finished", Get<TextBlock>(Row(pane, "first"), "Message").Text);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailureOrCancellationRestoresActionsAndAllowsRetry(bool cancel) => RunSta(async () =>
    {
        var manager = new ControlledManager();
        using var pane = CreatePane(manager);
        await Invoke(pane, "RefreshRowsAsync", false);
        var row = Row(pane, "first");
        var operation = Invoke(pane, "ExecuteActionAsync", Request(row, GameModActionKind.Install));
        if (cancel)
        {
            var button = Get<Button>(row, "Cancel");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(manager.Token.IsCancellationRequested);
            Assert.False(button.IsEnabled);
            manager.Progress!.Report(new GameModOperationProgress(.5, "late-progress"));
            await Pump();
            Assert.Equal(I18NLoader.Instance["gameMods.progress.cancelling"], Get<TextBlock>(row, "Message").Text);
            manager.Completion.SetException(new OperationCanceledException(manager.Token));
        }
        else
            manager.Completion.SetException(new IOException("Disk is full"));
        await operation;
        row = Row(pane, "first");
        Assert.Equal(cancel ? I18NLoader.Instance["gameMods.result.cancelled"] : "Disk is full",
            Get<TextBlock>(row, "Message").Text);
        Assert.True(Get<Panel>(row, "Actions").IsEnabled);
        Assert.False(Visible(Get<Button>(row, "Cancel")));
        var oldProgress = manager.Progress!;
        manager.Completion = new();
        var retry = Invoke(pane, "ExecuteActionAsync", Request(row, GameModActionKind.Install));
        oldProgress.Report(new GameModOperationProgress(.8, "old-operation"));
        await Pump();
        Assert.Equal(I18NLoader.Instance["gameMods.progress.preparing"], Get<TextBlock>(row, "Message").Text);
        manager.Completion.SetResult(new GameModOperationResult(true, "Retry finished", false));
        await retry;
        Assert.Equal("Retry finished", Get<TextBlock>(Row(pane, "first"), "Message").Text);
    });

    [Fact]
    public void DisposeCancelsWithoutInvalidatingTheRunningOperation() => RunSta(async () =>
    {
        var manager = new ControlledManager();
        using var pane = CreatePane(manager);
        await Invoke(pane, "RefreshRowsAsync", false);
        var row = Row(pane, "first");
        var operation = Invoke(pane, "ExecuteActionAsync", Request(row, GameModActionKind.Install));
        pane.Dispose();
        Assert.True(manager.Token.IsCancellationRequested);
        manager.Completion.SetCanceled(manager.Token);
        await operation;
        Assert.False(Get<Panel>(row, "Actions").IsEnabled);
        Assert.False(Visible(Get<ProgressBar>(row, "Progress")));
    });

    [Fact]
    public void HomeCardOpensSeparateCatalogWithoutCancellingDownload() => RunSta(async () =>
    {
        var manager = new ControlledManager();
        using var pane = CreatePane(manager);
        await Invoke(pane, "RefreshRowsAsync", false);
        var card = Assert.IsType<Wpf.Ui.Controls.CardAction>(pane.Content);
        var opened = false;
        pane.OpenRequested += (_, _) => opened = true;
        card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(opened);
        Assert.Null(pane.Details.Parent);
        var summary = Field<TextBlock>(pane, "_summary");
        Assert.Contains("2", summary.Text);
        var operation = Invoke(pane, "ExecuteActionAsync", Request(Row(pane, "first"), GameModActionKind.Install));
        pane.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        manager.Progress!.Report(new GameModOperationProgress(.42, "gameMods.progress.downloading"));
        await Pump();
        Assert.False(manager.Token.IsCancellationRequested);
        Assert.Contains("42", summary.Text);
        manager.Completion.SetResult(new GameModOperationResult(true, "done", MessageIsResourceKey: false));
        await operation;
        Assert.DoesNotContain("42", summary.Text);
    });

    [Fact]
    public void NavigationUsesTheSelectedGamesCatalog() => RunSta(async () =>
    {
        using var pane = CreatePane(new ControlledManager());
        var navigation = new Wpf.Ui.Controls.NavigationView();
        // Supply the content host normally created by the window template.
        navigation.GetType().GetProperty("NavigationViewContentPresenter", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(navigation, new Wpf.Ui.Controls.NavigationViewContentPresenter());
        var page = new GameModsPage();
        navigation.SetServiceProvider(new TestPages(page));
        navigation.MenuItems.Add(new Wpf.Ui.Controls.NavigationViewItem { Content = "Home", TargetPageType = typeof(Page) });
        Assert.True(navigation.Navigate(typeof(Page)));
        var context = new GameModsContext(null!, pane);
        Assert.True(navigation.NavigateWithHierarchy(typeof(GameModsPage), context));
        await Pump();
        Assert.Same(context, page.DataContext);
        Assert.NotNull(pane.Details.Parent);
        Assert.True(navigation.GoBack());
    });

    private sealed class TestPages(GameModsPage page) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(GameModsPage) ? page : new Page();
    }

    [Fact]
    public void FiltersSeparateInstalledAndUpdates() => RunSta(async () =>
    {
        var manager = new ControlledManager { FirstState = GameModInstallState.UpdateAvailable };
        using var pane = CreatePane(manager);
        await Invoke(pane, "RefreshRowsAsync", false);
        var filter = Field<ComboBox>(pane, "_filter");
        foreach (var index in new[] { 1, 2 })
        {
            filter.SelectedIndex = index;
            Assert.True(Visible(Get<Border>(Row(pane, "first"), "Card")));
            Assert.False(Visible(Get<Border>(Row(pane, "second"), "Card")));
        }
        manager.FirstState = GameModInstallState.ExternalManagerEnabled;
        await Invoke(pane, "RefreshRowsAsync", false);
        Assert.Equal(0, filter.SelectedIndex);
        filter.SelectedIndex = 1;
        Assert.True(Visible(Get<Border>(Row(pane, "first"), "Card")));
        Assert.False(Visible(Get<Border>(Row(pane, "second"), "Card")));
    });

    private static GameModCatalogPane CreatePane(ControlledManager manager)
    {
        var game = DispatchProxy.Create<IGame, UnusedGame>();
        var pane = new GameModCatalogPane(game, manager);
        typeof(GameModCatalogPane).GetField("_mods", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(pane, new[] { Mod("first"), Mod("second") });
        return pane;
    }
    private static GameModDefinition Mod(string id) => new(id,
        new Dictionary<string, string> { ["en-us"] = id },
        new Dictionary<string, string> { ["en-us"] = "Test mod description" },
        "Test author", "1.0", new Uri("https://example.com/package.zip"),
        new Uri("https://example.com/release"), new string('0', 64), "");
    private static object Row(GameModCatalogPane pane, string id)
    {
        var row = Field<IDictionary>(pane, "_rows")[id];
        Assert.True(row is not null, Field<TextBlock>(pane, "_catalogStatus").Text);
        return row;
    }
    private static T Field<T>(object target, string name) => (T)target.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static T Get<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
    private static object Request(object row, GameModActionKind action) => Get<Panel>(row, "Actions")
        .Children.OfType<Button>().Select(button => button.Tag!)
        .Single(request => Get<GameModActionKind>(request, "Action") == action);
    private static Task Invoke(object target, string method, params object[] args) => (Task)target.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args)!;
    private static bool Visible(UIElement control) => control.Visibility == Visibility.Visible;
    private static async Task Pump() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static void RunSta(Func<Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await test(); }
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "UI test timed out");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public class UnusedGame : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            throw new InvalidOperationException("The fake mod manager does not read game state.");
    }

    private sealed class ControlledManager : IGameModManager, IGameWithModCatalog
    {
        public string ModCatalogGameId => "test";
        public Uri ModRepositoryUri => new("https://example.com/catalog.json");
        public IGameModManager ModManager => this;
        public TaskCompletionSource<GameModOperationResult> Completion = new();
        public IProgress<GameModOperationProgress>? Progress;
        public CancellationToken Token;
        public GameModActionKind Action;
        public string? ModId;
        public int Executions;
        public GameModInstallState FirstState = GameModInstallState.NotInstalled;
        public Task<GameModStatus> GetStatusAsync(GameModDefinition mod, IReadOnlyList<GameModDefinition> catalog,
            IGame game, CancellationToken token) => Task.FromResult(new GameModStatus(
                mod.Id == "first" ? FirstState : GameModInstallState.NotInstalled, "gameMods.status.notInstalled", EnabledActions:
                new HashSet<GameModActionKind>(Enum.GetValues<GameModActionKind>())));
        public Task<GameModOperationResult> ExecuteActionAsync(GameModDefinition mod,
            IReadOnlyList<GameModDefinition> catalog, GameModActionKind action, IGame game,
            IProgress<GameModOperationProgress>? progress, CancellationToken token)
        {
            Progress = progress;
            Token = token;
            Action = action;
            ModId = mod.Id;
            Executions++;
            return Completion.Task;
        }
    }
}
