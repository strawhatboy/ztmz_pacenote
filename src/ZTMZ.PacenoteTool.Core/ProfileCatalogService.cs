#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Core;

public sealed class ProfileCatalogService
{
    private readonly IApplicationPaths _paths;

    public ProfileCatalogService(IApplicationPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public IReadOnlyList<string> GetProfileDirectories()
    {
        var profilesRoot = _paths.GetPath(Constants.PATH_PROFILES);
        Directory.CreateDirectory(profilesRoot);
        Directory.CreateDirectory(Path.Combine(profilesRoot, Constants.DEFAULT_PROFILE));
        // UI_SelectedProfile is a legacy directory index shared with recordings.
        // Creating an editable script profile must not change the meaning of that index.
        return Directory.EnumerateDirectories(profilesRoot)
            .Where(dir => !PathComparer.Equals(Path.GetFileName(dir), PacenoteProfiles.Personal) &&
                          !Path.GetFileName(dir).StartsWith(".ztmz-", StringComparison.OrdinalIgnoreCase) &&
                          !File.Exists(Path.Combine(dir, PacenoteProfiles.ManagedMarker)))
            .ToList();
    }

    internal void RestoreScriptProfile(IReadOnlyList<string> directories, int legacyIndex)
    {
        if (legacyIndex < 0 || legacyIndex >= directories.Count) return;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directories[legacyIndex]));
        new PacenoteProfiles(_paths).RestoreLegacySelection(name);
    }

    public IReadOnlyList<string> GetCoDriverDirectories()
    {
        var coDriversRoot = _paths.GetPath(Constants.PATH_CODRIVERS);
        Directory.CreateDirectory(coDriversRoot);

        var directories = Directory.EnumerateDirectories(coDriversRoot).ToList();
        if (!string.IsNullOrWhiteSpace(Config.Instance.AdditionalCoDriverPackagesSearchPath) &&
            Directory.Exists(Config.Instance.AdditionalCoDriverPackagesSearchPath))
        {
            directories.AddRange(Directory.EnumerateDirectories(
                Config.Instance.AdditionalCoDriverPackagesSearchPath));
        }

        directories.AddRange(new VoiceProjects(_paths).Directories());
        return directories
            .Distinct(PathComparer)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, CoDriverPackage>> LoadCoDriversAsync(
        CancellationToken cancellationToken = default)
    {
        var directories = GetCoDriverDirectories();
        var packages = await Task.WhenAll(directories.Select(async directory =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new KeyValuePair<string, CoDriverPackage>(directory, await CoDriverPackage.Load(directory));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Skipping unreadable voice package {0}", directory);
                return default;
            }
        }));

        return packages.Where(pair => pair.Value != null).ToDictionary(pair => pair.Key, pair => pair.Value, PathComparer);
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
}
