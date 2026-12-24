#nullable enable

using System;
using System.IO;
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
    private readonly SemaphoreSlim _imports = new(1, 1);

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
        await _imports.WaitAsync(cancellationToken);
        try
        {
            return await ImportCoreAsync(archivePath, existingPackagePath, expectedId, minimumVersion, cancellationToken);
        }
        finally { _imports.Release(); }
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
                if (IsManagedDestination(coDriversRoot, existing) && Directory.Exists(existing))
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
