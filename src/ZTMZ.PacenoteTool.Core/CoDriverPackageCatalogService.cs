#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Core;

public sealed record CoDriverPackageImportPlan(
    string PackageDirectoryName,
    string DestinationPath,
    bool DestinationExists);

public sealed class CoDriverPackageCatalogService
{
    private readonly IApplicationPaths _paths;
    private readonly SemaphoreSlim _mutations = new(1, 1);

    public CoDriverPackageCatalogService(IApplicationPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    internal string CatalogCachePath => _paths.GetPath(Path.Combine("cache", "voice-packages.json"));

    public CoDriverPackageImportPlan InspectImport(string archivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

        var packageDirectoryName = CoDriverPackage.ProbePkgFolderName(archivePath);
        if (string.IsNullOrWhiteSpace(packageDirectoryName))
        {
            throw new InvalidDataException("The co-driver package does not contain a package directory.");
        }

        var coDriversRoot = GetCoDriversRoot();
        var destinationPath = Path.GetFullPath(Path.Combine(coDriversRoot, packageDirectoryName));
        EnsureManagedDestination(coDriversRoot, destinationPath);

        return new CoDriverPackageImportPlan(
            packageDirectoryName,
            destinationPath,
            Directory.Exists(destinationPath));
    }

    public async Task<CoDriverPackage> ImportAsync(
        string archivePath,
        string? existingPackagePath = null,
        string? expectedId = null,
        Version? minimumVersion = null,
        CancellationToken cancellationToken = default)
    {
        await _mutations.WaitAsync(cancellationToken);
        try
        {
            return await ImportCoreAsync(archivePath, existingPackagePath, expectedId, minimumVersion, cancellationToken);
        }
        finally { _mutations.Release(); }
    }

    internal bool CanUninstall(string path, string id)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(id) ||
            !Path.IsPathFullyQualified(path) ||
            string.Equals(id, ProfileManager.DEFAULT_CODRIVER_PACKAGE_ID, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, ProfileManager.LEGACY_CODRIVER_PACKAGE_ID, StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var root = Path.GetFullPath(_paths.GetPath(Constants.PATH_CODRIVERS));
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var name = Path.GetFileName(directory);
            if (!PathsEqual(path, directory) || !IsManagedDestination(root, directory) ||
                VoiceProjects.IsProject(directory) ||
                name.Equals("default", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Serena-Mandarin-review", StringComparison.OrdinalIgnoreCase) ||
                IsLink(root) || IsLink(directory) || IsLink(Path.Combine(directory, Constants.CODRIVER_PACKAGE_INFO_FILENAME)))
                return false;
            return string.Equals(VoiceProjects.Read(directory).id, id, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Text.Json.JsonException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    internal async Task UninstallAsync(string path, string id, ZTMZPacenoteTool tool,
        string? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        cancellationToken.ThrowIfCancellationRequested();
        var package = tool.CoDriverPackages.FirstOrDefault(p =>
            string.Equals(p.Info.id, id, StringComparison.OrdinalIgnoreCase) && PathsEqual(p.Info.Path, path) &&
            (expectedVersion == null || (p.Info.version ?? string.Empty) == expectedVersion))
            ?? throw new InvalidDataException("The voice pack is no longer installed.");

        await _mutations.WaitAsync(cancellationToken);
        try
        {
            tool.BeginCoDriverRemoval(package);
            try
            {
                await RemoveAndRefreshAsync(package.Info, tool, cancellationToken);
            }
            finally { tool.EndCoDriverRemoval(); }
        }
        finally { _mutations.Release(); }
    }

    private async Task RemoveAndRefreshAsync(CoDriverPackageInfo info, ZTMZPacenoteTool tool, CancellationToken token)
    {
        var path = Path.TrimEndingDirectorySeparator(info.Path);
        // Discovery includes every subdirectory of codrivers. Stage outside it on the same volume.
        var staged = _paths.GetPath(".uninstall-" + Guid.NewGuid().ToString("N"));
        await Task.Run(() =>
        {
            if (!CanUninstall(path, info.id))
                throw new InvalidDataException("The voice pack is missing, protected or has changed.");
            token.ThrowIfCancellationRequested();
            Directory.Move(path, staged);
        }, token);
        var refreshing = false;
        try
        {
            // Recheck the actual moved folder before committing, including nested links.
            await Task.Run(() =>
            {
                if (IsLink(staged) || new DirectoryInfo(staged).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
                    .Any(item => item.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                    throw new InvalidDataException("The voice pack contains a link.");
                var actual = VoiceProjects.Read(staged);
                if (!string.Equals(actual.id, info.id, StringComparison.OrdinalIgnoreCase) || actual.version != info.version)
                    throw new InvalidDataException("The installed voice pack has changed.");
            }, token);
            token.ThrowIfCancellationRequested();
            refreshing = true;
            await tool.RefreshCodriversAsync();
        }
        catch
        {
            Directory.Move(staged, path);
            if (refreshing) await tool.RefreshCodriversAsync();
            throw;
        }

        // Once cleanup starts the stage may be incomplete and must never be restored.
        try { await Task.Run(() => Directory.Delete(staged, recursive: true)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Could not clean up removed voice pack {0}.", staged);
        }
    }

    private async Task<CoDriverPackage> ImportCoreAsync(string archivePath, string? existingPackagePath,
        string? expectedId, Version? minimumVersion, CancellationToken cancellationToken)
    {
        var coDriversRoot = GetCoDriversRoot();

        if (expectedId != null)
        {
            // A renamed archive still updates the selected package in place. This
            // also keeps the original folder covered by the same rollback.
            string? installedFolder = null;
            if (!string.IsNullOrWhiteSpace(existingPackagePath))
            {
                var existing = Path.TrimEndingDirectorySeparator(Path.GetFullPath(existingPackagePath));
                // Keep the update tied to its original folder even if it disappeared during download.
                if (IsManagedDestination(coDriversRoot, existing))
                    installedFolder = Path.GetFileName(existing);
            }
            return await CoDriverPackage.Import(archivePath, coDriversRoot, expectedId, minimumVersion,
                installedFolder, cancellationToken);
        }

        var package = await CoDriverPackage.Import(archivePath, coDriversRoot, cancellationToken: cancellationToken);
        if (!string.IsNullOrWhiteSpace(existingPackagePath))
        {
            var existingPath = Path.GetFullPath(existingPackagePath);
            if (IsManagedDestination(coDriversRoot, existingPath) &&
                !PathsEqual(existingPath, package.Info.Path) &&
                Directory.Exists(existingPath) &&
                !File.GetAttributes(existingPath).HasFlag(FileAttributes.ReparsePoint) &&
                !string.IsNullOrWhiteSpace(package.Info.id) &&
                File.Exists(Path.Combine(existingPath, Constants.CODRIVER_PACKAGE_INFO_FILENAME)) &&
                string.Equals(VoiceProjects.Read(existingPath).id, package.Info.id, StringComparison.OrdinalIgnoreCase))
            {
                await Task.Run(() => Directory.Delete(existingPath, true));
            }
        }

        return package;
    }

    public Task ExportAsync(CoDriverPackage package, string archivePath)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        return package.Export(archivePath);
    }

    private string GetCoDriversRoot()
    {
        var root = Path.GetFullPath(_paths.GetPath(Constants.PATH_CODRIVERS));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void EnsureManagedDestination(string root, string destination)
    {
        if (!IsManagedDestination(root, destination) || PathsEqual(root, destination))
        {
            throw new InvalidDataException("The co-driver package contains an invalid root directory.");
        }
    }

    private static bool IsManagedDestination(string root, string destination)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(destination));
        return parent != null && PathsEqual(parent, root);
    }

    private static bool PathsEqual(string left, string right)
    {
        return string.Equals(
            Path.TrimEndingDirectorySeparator(left),
            Path.TrimEndingDirectorySeparator(right),
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
    }
}
