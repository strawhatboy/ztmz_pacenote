
using System.Collections.Generic;
using ZTMZ.PacenoteTool.Base;
using System.Windows.Data;
using System.Threading.Tasks;
using System.Threading;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using System.Linq;
using Microsoft.Win32;
using ZTMZ.PacenoteTool.WpfGUI.Services;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WpfGUI.ViewModels;

public partial class VoicePageVM : ObservableObject {

    private readonly ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool tool;
    private readonly VoicePackagePageVM voicePackagePageVM;
    private readonly INavigationService navigationService;
    private readonly CoDriverPackageCatalogService packageCatalog;
    private readonly CoDriverPackageUpdateService packageUpdates;

    [ObservableProperty]
    private ObservableCollection<CodriverPackageUpdateFile> _voicePackages = new ();

    private object _collectionLock = new();

    private object _updateLock = new();
    private Queue<CodriverPackageUpdateFile> _updateQueue = new();

    // UI-thread generation: an in-flight catalog response must not undo a completed import/install.
    private long _installedPackagesRevision;
    private int _localCatalogRefreshes;

    public VoicePageVM(Core.ZTMZPacenoteTool tool, 
    VoicePackagePageVM voicePackagePageVM,
    INavigationService navigationService,
    CoDriverPackageCatalogService packageCatalog,
    CoDriverPackageUpdateService packageUpdates) {
        this.tool = tool;
        this.voicePackagePageVM = voicePackagePageVM;
        this.navigationService = navigationService;
        this.packageCatalog = packageCatalog;
        this.packageUpdates = packageUpdates;

        BindingOperations.EnableCollectionSynchronization(VoicePackages, _collectionLock);

        // TODO: need to check the voice pkgs online and update the list
        // provide update, download/install, create, export, import options
        // import/export can be done by file dialog or drag and drop
        // import/export support zip file format

    }

    [ObservableProperty]
    private bool _isCatalogLoading;

    [ObservableProperty]
    private bool _hasCatalogError;

    [ObservableProperty]
    private string _catalogError = string.Empty;

    [ObservableProperty]
    private bool _showCachedCatalogNotice;

    private string _displayedCatalogUrl;

    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    [RelayCommand]
    private async Task RefreshCatalog()
    {
        if (IsCatalogLoading)
            return;

        IsCatalogLoading = true;
        HasCatalogError = false;
        ShowCachedCatalogNotice = false;
        CatalogError = string.Empty;
        try
        {
            // Local packages remain usable while the repository is unavailable.
            if (VoicePackages.Count == 0)
            {
                foreach (var package in tool.CoDriverPackages.Where(p => !VoiceProjects.IsProject(p.Info.Path)))
                    VoicePackages.Add(new CodriverPackageUpdateFile(package.Info)
                    {
                        NeedUpdate = false, NeedDownload = false,
                        IsAvailable = true
                    });
            }

            CoDriverCatalogOrder.Apply(VoicePackages, item => item.Id);
            var url = Config.Instance.UpdateDefinitionUrl_AudioPkg;
            var revision = _installedPackagesRevision;
            var installed = tool.CoDriverPackages.Select(package => package.Info).ToList();

            // Show the last successful list while the network request is pending.
            if (_displayedCatalogUrl == null)
            {
                var cached = await packageUpdates.GetCachedCatalogAsync(url, installed);
                if (cached != null)
                    ApplyCatalog(cached, url, revision);
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var statuses = await packageUpdates.CheckForUpdatesAsync(url, installed, timeout.Token);
            ApplyCatalog(statuses, url, revision);
        }
        catch (Exception exception)
        {
            Logger.Warn(exception, "Failed to load the co-driver package catalog.");
            if (_displayedCatalogUrl != null && _displayedCatalogUrl == Config.Instance.UpdateDefinitionUrl_AudioPkg)
                ShowCachedCatalogNotice = true;
            else
            {
                CatalogError = string.Format(I18NLoader.Instance["voiceCatalog.failed"], string.Empty).Trim();
                HasCatalogError = true;
            }
        }
        finally
        {
            IsCatalogLoading = false;
        }
    }

    private void ApplyCatalog(IReadOnlyList<CoDriverPackageUpdateStatus> statuses, string url, long revision)
    {
        if (revision != _installedPackagesRevision || _updateQueue.Count > 0 || _localCatalogRefreshes > 0 ||
            url != Config.Instance.UpdateDefinitionUrl_AudioPkg)
            return;

        var packages = statuses
            .Where(status => status.NeedsUpdate || status.NeedsDownload)
            .Select(CodriverPackageUpdateFile.FromStatus).ToList();
        packages.AddRange(tool.CoDriverPackages
            .Where(package => !VoiceProjects.IsProject(package.Info.Path) && !packages.Any(item => SamePackage(item.Id, package.Info.id)))
            .Select(package => new CodriverPackageUpdateFile(package.Info)
            {
                NeedUpdate = false, NeedDownload = false,
                IsAvailable = true
            }).ToList());

        // Keep active installation/export models so refresh does not lose their progress.
        var active = VoicePackages.Where(package => package.IsDownloading || package.IsInstalling || package.IsExporting).ToList();
        VoicePackages.Clear();
        foreach (var package in packages)
            VoicePackages.Add(active.FirstOrDefault(item => SameCard(item, package)) ?? package);
        foreach (var package in active.Where(item => !packages.Any(candidate => SameCard(candidate, item))))
            VoicePackages.Add(package);
        CoDriverCatalogOrder.Apply(VoicePackages, item => item.Id);
        _displayedCatalogUrl = url;
    }

    [RelayCommand]
    private void NavigateForward(Type type)
    {
        _ = navigationService.NavigateWithHierarchy(type);
    }

    [RelayCommand]
    private void NavigateToVoicePackagePage(CodriverPackageUpdateFile package)
    {
        if (package is not { IsAvailable: true, IsInstalling: false, IsDownloading: false } ||
            !System.IO.Directory.Exists(package.Path)) return;

        voicePackagePageVM.SelectPackage(package.Path, !package.IsExporting && packageUpdates.CanUninstall(package.Path, package.Id));
        _ = navigationService.NavigateWithHierarchy(typeof(ZTMZ.PacenoteTool.WpfGUI.Views.VoicePackagePage));
    }

    [RelayCommand]
    private void NavigateBack()
    {
        _ = navigationService.GoBack();
    }

    private static bool SamePackage(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static bool SameCard(CodriverPackageUpdateFile left, CodriverPackageUpdateFile right) =>
        SamePackage(left.Id, right.Id) && SamePackage(left.Path, right.Path);

    [RelayCommand]
    private async Task UpdateCodriverPkg(string id)
    {
        var pkg = VoicePackages.FirstOrDefault(p => SamePackage(p.Id, id));
        if (pkg is { IsDownloading: false, IsInstalling: false }) {
            var neededUpdate = pkg.NeedUpdate;
            var neededDownload = pkg.NeedDownload;
            pkg.DownloadProgress = 0;
            pkg.IsDownloading = true;
            pkg.NeedUpdate = false;
            pkg.NeedDownload = false;
            lock (_updateLock) {
                _updateQueue.Enqueue(pkg);
            }
            var progress = new Progress<CoDriverPackageUpdateProgress>(p => {
                if (!pkg.IsDownloading) return;
                if (p.Phase == CoDriverPackageUpdatePhase.Installing) {
                    pkg.IsDownloading = false;
                    pkg.IsInstalling = true;
                    return;
                }

                pkg.DownloadProgress = (float)(p.Download?.Fraction ?? 0);
            });
            try {
                var installedPackage = await packageUpdates.DownloadAndInstallAsync(
                    pkg.Url,
                    pkg.Path,
                    pkg.Id,
                    pkg.Version,
                    progress);
                pkg.Path = installedPackage.Info.Path;
                pkg.Integrity_simple = installedPackage.Info.integrity_simple;
                pkg.Integrity_normal = installedPackage.Info.integrity_normal;
                pkg.Integrity_complex = installedPackage.Info.integrity_complex;
                pkg.OriginalVersion = installedPackage.Info.version;
                pkg.Version = installedPackage.Info.version;
                pkg.IsAvailable = true;
                _installedPackagesRevision++;
            } catch (Exception ex) {
                pkg.NeedUpdate = neededUpdate;
                pkg.NeedDownload = neededDownload;
                Logger.Warn(ex, "Could not install voice package {0}", id);
                await App.GetService<IContentDialogService>().ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions {
                    Title = pkg.Name,
                    Content = I18NLoader.Instance[ex is System.IO.InvalidDataException
                        ? "voiceCatalog.invalidPackage" : "voiceCatalog.installFailed"],
                    CloseButtonText = I18NLoader.Instance["studio.close"]
                });
            } finally {
                pkg.IsDownloading = false;
                pkg.IsInstalling = false;
                await RefreshCodriversWhenUpdatesCompleteAsync();
            }
        }
    }

    internal void Preview(string path) => tool.PlaySound(path);

    internal async Task UninstallAsync(CoDriverPackageInfo info)
    {
        if (VoicePackages.Any(item => SamePackage(item.Id, info.id) &&
            (item.IsDownloading || item.IsInstalling || item.IsExporting)))
            throw new InvalidOperationException("The package is busy.");

        _installedPackagesRevision++;
        _localCatalogRefreshes++;
        try
        {
            await packageUpdates.UninstallAsync(info.Path, info.id, tool, expectedVersion: info.version);
        }
        finally
        {
            _installedPackagesRevision++;
            _localCatalogRefreshes--;
        }
        foreach (var item in VoicePackages.Where(p => SamePackage(p.Path, info.Path)).ToArray())
            VoicePackages.Remove(item);

        var url = Config.Instance.UpdateDefinitionUrl_AudioPkg;
        try
        {
            var cached = await packageUpdates.GetCachedCatalogAsync(url, tool.CoDriverPackages.Select(p => p.Info).ToArray());
            if (cached != null && url == Config.Instance.UpdateDefinitionUrl_AudioPkg)
                RestoreDownloadAfterUninstall(info.id, cached);
        }
        catch (Exception ex) { Logger.Warn(ex, "Could not reload the cached voice catalog after uninstall."); }
    }

    internal void RestoreDownloadAfterUninstall(string id, IReadOnlyList<CoDriverPackageUpdateStatus> cached)
    {
        // Full refreshes are deferred during downloads. Restore just this card, unless a
        // newer refresh or installation already provided it while the cache was loading.
        if (VoicePackages.Any(item => SamePackage(item.Id, id)) ||
            tool.CoDriverPackages.Any(package => SamePackage(package.Info.id, id))) return;

        var download = cached.FirstOrDefault(status => status.NeedsDownload && SamePackage(status.Definition.id, id));
        if (download == null) return;
        VoicePackages.Add(CodriverPackageUpdateFile.FromStatus(download));
        CoDriverCatalogOrder.Apply(VoicePackages, item => item.Id);
    }

    internal async Task ProjectsChangedAsync()
    {
        _installedPackagesRevision++;
        await tool.RefreshCodriversAsync();
        _installedPackagesRevision++;
        foreach (var item in VoicePackages.Where(p => !string.IsNullOrEmpty(p.Path) &&
                     !System.IO.Directory.Exists(p.Path)).ToArray())
            VoicePackages.Remove(item);
    }

    private async Task RefreshCodriversWhenUpdatesCompleteAsync() {
        var shouldRefresh = false;
        lock (_updateLock) {
            if (_updateQueue.Count > 0) {
                _updateQueue.Dequeue();
            }
            shouldRefresh = _updateQueue.Count == 0;
        }

        if (shouldRefresh) {
            _localCatalogRefreshes++;
            try {
                await tool.RefreshCodriversAsync();
            } finally {
                _installedPackagesRevision++;
                _localCatalogRefreshes--;
            }
        }
    }

    // Legacy folders can share an empty ID. Export the exact folder the user clicked.
    internal CoDriverPackage? ResolveExportPackage(CodriverPackageUpdateFile card) =>
        tool.CoDriverPackages.FirstOrDefault(p => SamePackage(p.Info.Path, card.Path) && SamePackage(p.Info.id, card.Id));

    [RelayCommand]
    private async Task ExportCodriverPkg(CodriverPackageUpdateFile pkg) {
        if (pkg is not { IsAvailable: true }) return;
        var pkgLocal = ResolveExportPackage(pkg);
        if (pkgLocal == null) {
            return;
        }
        // save file dialog
        SaveFileDialog saveFileDialog = new();
        saveFileDialog.Filter = "zpak files (*.zpak)|*.zpak";
        saveFileDialog.FilterIndex = 1;
        saveFileDialog.RestoreDirectory = true;
        saveFileDialog.FileName = $"{pkg.Name}.zpak";

        try {
            if (saveFileDialog.ShowDialog() != true) return;
            pkg.IsExporting = true;
            await packageCatalog.ExportAsync(pkgLocal, saveFileDialog.FileName);
        } catch (Exception error) {
            Logger.Warn(error, "Could not export voice package {0}", pkg.Id);
            await App.GetService<IContentDialogService>().ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions {
                Title = I18NLoader.Instance["misc.export"],
                Content = error.Message,
                CloseButtonText = I18NLoader.Instance["studio.close"]
            });
        } finally {
            pkg.IsExporting = false;
        }
    }

    [RelayCommand]
    private async Task ImportAudioPackage() {
        // open file dialog
        OpenFileDialog openFileDialog = new();
        openFileDialog.Filter = "zpak files (*.zpak)|*.zpak";
        openFileDialog.FilterIndex = 1;
        openFileDialog.RestoreDirectory = true;
        openFileDialog.Multiselect = false;

        if (openFileDialog.ShowDialog() == true) {
            // unzip to the voice package folder
            var path = openFileDialog.FileName;
            CoDriverPackageImportPlan importPlan;
            try { importPlan = packageCatalog.InspectImport(path); }
            catch (Exception ex) { await ShowImportFailureAsync(ex); return; }
            if (importPlan.DestinationExists) {
                // already exists, try asking if overwrite or cancel
                var result = await App.GetService<IContentDialogService>().ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions {
                    Title = I18NLoader.Instance["dialog.voicePkgExist.title"],
                    Content = string.Format(I18NLoader.Instance["dialog.voicePkgExist.content"], importPlan.DestinationPath),
                    PrimaryButtonText = I18NLoader.Instance["dialog.voicePkgExist.ok"],
                    CloseButtonText = I18NLoader.Instance["dialog.voicePkgExist.cancel"],
                    DefaultButton = ContentDialogButton.Close
                });

                if (result != ContentDialogResult.Primary) {
                    return;
                }
            }

            CoDriverPackage pkgLocal;
            try { pkgLocal = await packageCatalog.ImportAsync(path); }
            catch (Exception ex) { await ShowImportFailureAsync(ex); return; }
            App.GetService<CoDriverPackageUpdateService>().Notifications.Installed(pkgLocal.Info);
            _installedPackagesRevision++;
            var pkg = new CodriverPackageUpdateFile(pkgLocal.Info);
            lock (_updateLock) {
                _updateQueue.Enqueue(pkg);
            }
            pkg.IsAvailable = true;
            var previous = VoicePackages.FirstOrDefault(item => SamePackage(item.Id, pkg.Id));
            if (previous != null) VoicePackages.Remove(previous);
            VoicePackages.Add(pkg);
            CoDriverCatalogOrder.Apply(VoicePackages, item => item.Id);

            await RefreshCodriversWhenUpdatesCompleteAsync();
        }
    }

    private static async Task ShowImportFailureAsync(Exception error)
    {
        Logger.Warn(error, "Could not import voice package.");
        await App.GetService<IContentDialogService>().ShowSimpleDialogAsync(new SimpleContentDialogCreateOptions {
            Title = I18NLoader.Instance["settings.importAudioPackage"],
            Content = I18NLoader.Instance["voiceCatalog.invalidPackage"],
            CloseButtonText = I18NLoader.Instance["studio.close"]
        });
    }
}
