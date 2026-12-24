using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.Views;
using ZTMZ.PacenoteTool.WpfGUI.Views.Dialog;

namespace ZTMZ.PacenoteTool.WpfGUI.Services;


public class UpdateService {

    private readonly IContentDialogService _contentDialogService;
    private readonly ApplicationUpdateQueryService _updateQuery;
    private readonly TemporaryFileDownloadService _updateDownload;

    public UpdateService(
        IContentDialogService contentDialogService,
        ApplicationUpdateQueryService updateQuery,
        TemporaryFileDownloadService updateDownload) {
        _contentDialogService = contentDialogService;
        _updateQuery = updateQuery;
        _updateDownload = updateDownload;
    }

    public static string CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version.ToString();

    public UpdateFile? UpdateFile { private set; get; }

    public async Task<UpdateFile?> CheckUpdate()
    {
        var updateFile = await CheckForUpdate();
        if (updateFile == null)
        {
            return null;
        }

        await ShowUpdateDialogAsync(updateFile);
        return updateFile;
    }

    public async Task<UpdateFile?> CheckForUpdate(bool manual = false)
    {
        var definition = await _updateQuery.CheckBuildAsync(new Version(CurrentVersion), manual);
        var updateFile = definition == null ? null : UpdateFile.FromDefinition(definition);
        UpdateFile = updateFile;
        return updateFile;
    }

    public async Task<bool> ShowUpdateDialogAsync(UpdateFile updateFile)
    {
        var dialog = new NewUpdateDialog(
            _contentDialogService.GetDialogHostEx()!,
            updateFile.version,
            CurrentVersion,
            updateFile.GetChangelogUri(Config.Instance.Language));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            var config = Config.Instance;
            var previous = config.SkippedVersion;
            var next = ResolveSkippedVersion(previous, updateFile.version, dialog.SkipVersion);
            if (previous != next)
            {
                config.SkippedVersion = next;
                try { config.SaveUserConfig(); }
                catch { config.SkippedVersion = previous; throw; }
            }
            return false;
        }

        return await Update(updateFile);
    }

    internal static string ResolveSkippedVersion(string previous, string offered, bool skip) =>
        skip ? offered : previous == offered ? string.Empty : previous;

    internal static void ValidateInstaller(string path)
    {
        // A proxy can return an error page as an octet stream with HTTP 200.
        using var stream = File.OpenRead(path);
        using var image = new PEReader(stream);
        var headers = image.PEHeaders;
        if (headers.PEHeader == null || headers.IsDll || !headers.IsExe)
            throw new InvalidDataException("Expected a Windows installer executable.");
        foreach (var section in headers.SectionHeaders)
        {
            if (section.SizeOfRawData < 0 || section.PointerToRawData < 0 ||
                (long)section.PointerToRawData + section.SizeOfRawData > stream.Length)
                throw new InvalidDataException("The installer executable is incomplete.");
        }
        var certificate = headers.PEHeader.CertificateTableDirectory;
        if (certificate.Size > 0 && (long)certificate.RelativeVirtualAddress + certificate.Size > stream.Length)
            throw new InvalidDataException("The installer download ended before the signature.");
    }

    public async Task<bool> Update(UpdateFile f)
    {
        var dialog = new DownloadFileDialog(
            _contentDialogService.GetDialogHostEx()!,
            _updateDownload);
        var dialogTask = dialog.ShowAsync();
        string? downloadedFile = null;
        try
        {
            downloadedFile = await dialog.DownloadAsync(f.url);
            ValidateInstaller(downloadedFile);
            using var installer = Process.Start(new ProcessStartInfo(downloadedFile))
                ?? throw new InvalidOperationException("Could not start the update installer.");
        }
        catch (Exception error)
        {
            if (downloadedFile != null) TemporaryFileDownloadService.TryDelete(downloadedFile);
            NLog.LogManager.GetCurrentClassLogger().Warn(error, "Could not download or launch the update.");
            var strings = I18NLoader.Instance;
            dialog.ShowResult(strings["aboutVersion.downloadFailed"], strings["aboutVersion.retry"], false);
            await dialogTask;
            return false;
        }
        dialog.CloseAfterDownload();
        await dialogTask;
        System.Windows.Application.Current.Shutdown();
        return true;
    }
}
