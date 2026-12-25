using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using HarmonyLib;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wpf.Ui.Extensions;


// using Wpf.Ui.Contracts;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.UI.Windows;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.Platform.Windows;
using ZTMZ.PacenoteTool.WpfGUI.Services;

namespace ZTMZ.PacenoteTool.WpfGUI;

public partial class App : Application
{
    private readonly DataFolderMigrationRequest? _dataFolderMigrationRequest;

    internal static bool IsExplicitShutdownRequested { get; private set; }

    internal static void RequestExplicitShutdown()
    {
        IsExplicitShutdownRequested = true;
    }

    public App() {
        StartupProgress.Report.Progress("data_folder");
        AppLevelVariables.Configure(new WindowsRegistryConfigurationLocation());

        if (DataFolderMigrationLauncher.TryParseRequest(Environment.GetCommandLineArgs(), out var migrationRequest))
        {
            _dataFolderMigrationRequest = migrationRequest;
            return;
        }

        // Ensure only one instance of the application is running
        var restarting = Environment.GetCommandLineArgs().Contains(GameAccessDialog.RestartArgument);
        if (!AcquireInstance(restarting ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(500)))
        {
            StartupProgress.Report.AlreadyRunning();
            MessageBox.Show("有个路书工具进程已经在运行中了，不能再运行另外一个，会引发端口冲突\nAnother instance of the application is already running.");
            Current.Shutdown();
            return;
        }

        // harmony patch
        HarmonyLib.Harmony harmony = new HarmonyLib.Harmony("ZTMZ.PacenoteTool.WpfGUI");
        // patch ZTMZ.PacenoteTool.Base to fix the SevenZipExtractor issue
        ArchiveFilePatch.Patch(harmony);

        StartupProgress.Report.Progress("configuration");
        NLogManager.init(ToolUtils.GetToolVersion());
        _logger.Info("Application started");
        StartupProgress.Report.Progress("localization");
        ResourceBootstrapService.InitializeLocalization(
            [AppContext.BaseDirectory, AppLevelVariables.Instance.AppConfigFolder],
            Config.Instance.Language);
        _logger.Info("i18n Loaded.");
        GetService<AzureAppInsightsManager>().TrackEvent("Application started", new Dictionary<string, string> {
            { "Language", Config.Instance.Language },
            { "Version", ToolUtils.GetToolVersion().ToString() },
            { "OSVersion", Environment.OSVersion.ToString() },
            { "AppVersion", System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? String.Empty }
        });
    }

    private static NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();

    private static bool AcquireInstance(TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; } // Ownership transferred on previous process exit.
    }

    private static readonly Mutex mutex = new Mutex(false, "{F1D4A3D4-6D1A-4D3A-8D1A-4D1A6D1A4D3A}"); // unique id
    
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    private static readonly IHost _host = Host
        .CreateDefaultBuilder()
        // .ConfigureAppConfiguration(c => { c.SetBasePath(Path.GetDirectoryName(AppContext.BaseDirectory)); })
        .ConfigureServices((context, services) =>
        {
            // App Host
            services.AddHostedService<ApplicationHostService>();

            // Page resolver service
            services.AddSingleton<INavigationViewPageProvider, PageService>();

            // Theme manipulation
            services.AddSingleton<IThemeService, ThemeService>();

            // TaskBar manipulation
            services.AddSingleton<ITaskBarService, TaskBarService>();

            // Service containing navigation, same as INavigationWindow... but without window
            services.AddSingleton<INavigationService, NavigationService>();

            services.AddSingleton<IContentDialogService, ContentDialogService>();

            services.AddSingleton<HttpClient>();
            services.AddSingleton<ApplicationUpdateQueryService>();
            services.AddSingleton<TemporaryFileDownloadService>();
            services.AddSingleton<UpdateService>();
            services.AddSingleton<StartupService>();
            services.AddSingleton<GameOverlayManager>();
            services.AddSingleton<NativeOverlaySessionController>(provider =>
                new NativeOverlaySessionController(
                    provider.GetRequiredService<ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool>(),
                    () => provider.GetRequiredService<RuntimeControlsService>()
                        .GetSnapshot()
                        .SelectedCodriver,
                    provider.GetRequiredService<GameOverlayManager>(),
                    confirmSelection: OverlayInjectionWarning.ShowAsync));
            services.AddSingleton<WpfNativeOverlayPreviewController>();
            services.AddSingleton<IRuntimeDashboardController, GameOverlayDashboardController>();
            services.AddSingleton<SharedRuntimeControlsService>();
            services.AddSingleton<VRGameOverlayManager>();
            services.AddSingleton<AzureAppInsightsManager>();
            services.AddSingleton<IAudioOutputDeviceEnumerator, WasapiAudioOutputDeviceEnumerator>();
            services.AddSingleton<IAudioPlaybackEngineFactory, WasapiAudioPlaybackEngineFactory>();
            services.AddSingleton<RuntimeDiagnosticsService>();
            services.AddSingleton<ReplayCatalogService>();
            services.AddSingleton<CoDriverPackageCatalogService>();
            services.AddSingleton<CoDriverPackageUpdateService>();
            services.AddSingleton<StartupCoDriverUpdateCheck>();
            services.AddSingleton<SupportDiagnosticsService>();
            services.AddSingleton<ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool>(provider =>
                new ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool(
                    provider.GetRequiredService<IAudioOutputDeviceEnumerator>(),
                    provider.GetRequiredService<IAudioPlaybackEngineFactory>()));
            services.AddSingleton(provider => new UpdateConfigurationMigrationService(
                new Version(UpdateService.CurrentVersion),
                provider.GetRequiredService<IApplicationPaths>()));
            services.AddSingleton<UpdateConfigSetter>();
            services.AddSingleton<RuntimeControlsService>();
            services.AddSingleton<SystemNotificationService>();
            services.AddSingleton<AppFontService>();
            services.AddSingleton<IApplicationPaths>(_ => AppLevelVariables.Instance);
            services.AddSingleton<IHostedService>(provider => provider.GetRequiredService<SystemNotificationService>());

            // Main window with navigation
            services.AddScoped<INavigationWindow, Views.MainWindow>();
            services.AddScoped<ViewModels.MainWindowVM>();

            // Views and ViewModels
            // services.AddScoped<Views.Pages.DashboardPage>();
            // services.AddScoped<ViewModels.DashboardViewModel>();
            // services.AddScoped<Views.Pages.DataPage>();
            // services.AddScoped<ViewModels.DataViewModel>();
            services.AddScoped<Views.SettingsPage>();
            services.AddScoped<ViewModels.SettingsVM>();
            services.AddScoped<Views.DiagnosticsView>();
            services.AddScoped<ViewModels.DiagnosticsViewVM>();
            services.AddScoped<Views.HomePage>();
            services.AddScoped<Views.GameModsPage>();
            services.AddScoped<ViewModels.HomePageVM>();
            services.AddScoped<Views.GeneralPage>();
            services.AddScoped<ViewModels.GeneralPageVM>();
            services.AddScoped<Views.VoicePage>();
            services.AddScoped<Views.VoiceEditorPage>();
            services.AddScoped<ViewModels.VoicePageVM>();
            services.AddScoped<Views.VoiceSettingsPage>();
            services.AddScoped<ViewModels.VoiceSettingsPageVM>();
            services.AddScoped<Views.VoicePackagePage>();
            services.AddScoped<ViewModels.VoicePackagePageVM>();
            services.AddScoped<Views.PlayPage>();
            services.AddScoped<ViewModels.PlayPageVM>();
            services.AddScoped<Views.ScriptEditorPage>();
            services.AddScoped<Views.HudPage>();
            services.AddScoped<ViewModels.HudPageVM>();
            services.AddScoped<Views.UserPage>();
            services.AddScoped<ViewModels.UserPageVM>();
            services.AddScoped<Views.VrPage>();
            services.AddScoped<ViewModels.VrPageVM>();
            services.AddScoped<Views.ReplayPage>();
            services.AddSingleton(_ => new ZTMZ.PacenoteTool.Core.Championships.ChampionshipViewModel(key => I18NLoader.Instance[key], uri => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })));
            services.AddScoped<Views.ChampionshipDetailPage>();
            services.AddScoped<Views.ChampionshipPage>();
            services.AddScoped<ViewModels.ReplayPageVM>();
            services.AddScoped<Views.ReplaySettingsPage>();
            services.AddScoped<ViewModels.ReplaySettingsPageVM>();
            services.AddScoped<Views.ReplayPlayingPage>();
            services.AddScoped<ViewModels.ReplayPlayingPageVM>();

            // Configuration
            // services.Configure<AppConfig>(context.Configuration.GetSection(nameof(AppConfig)));
        }).Build();

    /// <summary>
    /// Gets registered service.
    /// </summary>
    /// <typeparam name="T">Type of the service to get.</typeparam>
    /// <returns>Instance of the service or <see langword="null"/>.</returns>
    public static T GetService<T>()
        where T : class
    {
        return _host.Services.GetService(typeof(T)) as T;
    }


    /// <summary>
    /// Occurs when the application is loading.
    /// </summary>
    private async void OnStartup(object sender, StartupEventArgs e)
    {
        if (_dataFolderMigrationRequest != null)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var migrationWindow = new Views.DataFolderMigrationWindow(_dataFolderMigrationRequest);
            MainWindow = migrationWindow;
            migrationWindow.Show();
            return;
        }

        StartupProgress.Report.Progress("main_window");
        SetupExceptionHandling();
        GetService<AppFontService>()?.ApplyConfiguredFont();
        GetService<AppFontService>()?.ApplyConfiguredFontSize();
        await _host.StartAsync();
    }

    /// <summary>
    /// Occurs when the application is closing.
    /// </summary>
    private async void OnExit(object sender, ExitEventArgs e)
    {
        if (_dataFolderMigrationRequest != null)
        {
            return;
        }

        try {
            await GetService<ReplayCatalogService>()!.FlushPendingSavesAsync();
        } catch (Exception ex) {
            _logger.Error(ex, "Failed to flush pending replay saves during shutdown.");
        }

        await _host.StopAsync();

        _host.Dispose();
    }

    /// <summary>
    /// Occurs when an exception is thrown by an application but not handled.
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_dataFolderMigrationRequest != null)
        {
            System.Windows.MessageBox.Show(e.Exception.ToString(), "Data Folder Migration");
            e.Handled = true;
            Shutdown();
            return;
        }

        if (StartupProgress.HasLauncher && !StartupProgress.Report.IsReady)
        {
            StartupProgress.Report.Failed(e.Exception);
            e.Handled = true;
            Shutdown(1);
            return;
        }

        _logger.Error(e.Exception, "Unhandled exception occurred.");
        // For more info see https://docs.microsoft.com/en-us/dotnet/api/system.windows.application.dispatcherunhandledexception?view=windowsdesktop-6.0
        GetService<AzureAppInsightsManager>().TrackException(e.Exception);
        Dispatcher.Invoke(() => {
            new Wpf.Ui.Controls.MessageBox
            {
                Title = I18NLoader.Instance["exception.unknown.title"],
                Content = e.Exception.ToString(),
                CloseButtonText = I18NLoader.Instance["dialog.common.btn_ok"]
            }.ShowDialogAsync().Wait();
        });
    }

    private void SetupExceptionHandling()
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            LogUnhandledException((Exception)e.ExceptionObject, "AppDomain.CurrentDomain.UnhandledException");

        DispatcherUnhandledException += (s, e) =>
        {
            if (e.Handled) return;
            LogUnhandledException(e.Exception, "Application.Current.DispatcherUnhandledException");
            e.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            if (e.Exception.StackTrace == null)
            {
                _logger.Error("Unhandled Exception with no stacktrace: {0}", e.Exception);
                // ignore it. maybe raised by SocketException in finalizer thread.
                return;
            }
            LogUnhandledException(e.Exception, "TaskScheduler.UnobservedTaskException");
            e.SetObserved();
        };
    }

    private void LogUnhandledException(Exception exception, string source)
    {
        if (StartupProgress.HasLauncher && !StartupProgress.Report.IsReady)
        {
            StartupProgress.Report.Failed(exception);
            // This can run on a failing worker thread; do not wait on the UI thread.
            Environment.Exit(1);
            return;
        }
        string message = $"Unhandled exception ({source})";
        try
        {
            System.Reflection.AssemblyName assemblyName = System.Reflection.Assembly.GetExecutingAssembly().GetName();
            message = string.Format("Unhandled exception in {0} v{1}", assemblyName.Name, assemblyName.Version);
        }
        catch (Exception ex)
        {
            _logger.Error("Unknown Error when try to handle unhandled exception: {0}", ex);
            new Wpf.Ui.Controls.MessageBox
            {
                Title = I18NLoader.Instance["exception.unknown.title"],
                Content = ex.ToString(),
                CloseButtonText = I18NLoader.Instance["dialog.common.btn_ok"]
            }.ShowDialogAsync().Wait();
        }
        finally
        {
            var exceptionStr = exception.ToString();
            _logger.Fatal("Unhandled Exception: {0}", message + exceptionStr);
            GetService<AzureAppInsightsManager>().TrackException(exception);
            new Wpf.Ui.Controls.MessageBox
            {
                Title = I18NLoader.Instance["exception.unknown.title"],
                Content = message + exceptionStr,
                CloseButtonText = I18NLoader.Instance["dialog.common.btn_ok"]
            }.ShowDialogAsync().Wait();
        }
    }

}
