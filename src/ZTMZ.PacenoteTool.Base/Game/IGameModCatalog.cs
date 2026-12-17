#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base.Game;

public enum GameModInstallState
{
    Unavailable, NotInstalled, Installed, UpdateAvailable,
    ExternalManagerReady, ExternalManagerEnabled, Conflict
}

public enum GameModActionKind
{
    Install, Update, Uninstall, AddToExternalManager,
    OpenExternalManager, OpenReleasePage
}

public sealed record GameModCredit(
    IReadOnlyDictionary<string, string> Roles,
    IReadOnlyList<string> Names)
{
    public string GetRole(string cultureName) =>
        GameModDefinition.GetLocalizedText(Roles, cultureName, string.Empty);
}

public sealed record GameModDefinition(
    string Id,
    IReadOnlyDictionary<string, string> Names,
    IReadOnlyDictionary<string, string> Descriptions,
    string Author,
    string Version,
    Uri DownloadUri,
    Uri ReleasePageUri,
    string Sha256,
    string PackageRootDirectory,
    string? ExternalFolderName = null,
    string? ExternalFolderPrefix = null,
    string? ConflictGroup = null,
    int? ArchiveEntryCodePage = null,
    IReadOnlyList<string>? PreserveExistingPaths = null,
    IReadOnlyList<GameModCredit>? Credits = null,
    BrotliPakPackage? Pak = null)
{
    public long? DownloadSizeBytes { get; init; }

    public string GetSizeSummary()
    {
        if (DownloadSizeBytes is not long bytes) return string.Empty;
        var strings = I18NLoader.Instance;
        return Pak is null
            ? string.Format(strings["gameMods.downloadSize"], FormatSize(bytes))
            : string.Format(strings["gameMods.downloadAndInstalledSize"], FormatSize(bytes), FormatSize(Pak.SizeBytes));
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1048576 => $"{bytes / 1024d:0.#} KiB",
        < 1073741824 => $"{bytes / 1048576d:0.#} MiB",
        _ => $"{bytes / 1073741824d:0.##} GiB"
    };

    public string GetName(string cultureName) => GetLocalizedText(Names, cultureName, Id);

    public string GetDescription(string cultureName) =>
        GetLocalizedText(Descriptions, cultureName, string.Empty);

    internal static string GetLocalizedText(
        IReadOnlyDictionary<string, string> values,
        string cultureName,
        string fallback)
    {
        if (values.TryGetValue(cultureName, out var exact))
            return exact;

        var language = cultureName.Split('-')[0];
        var languageMatch = values.FirstOrDefault(item =>
            item.Key.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(languageMatch.Key))
            return languageMatch.Value;

        return values.TryGetValue("en-us", out var english)
            ? english
            : values.Values.FirstOrDefault() ?? fallback;
    }
}

public sealed record PakVolume(Uri Url, long SizeBytes, string Sha256);
public sealed record PreviousPak(string FileName, string Sha256);
public sealed record BrotliPakPackage(string FileName, long SizeBytes, IReadOnlyList<PakVolume> Volumes,
    IReadOnlyList<PreviousPak> PreviousFiles, IReadOnlyList<string> LegacyNames);

public interface IGameModSetup
{
    string CheckSetup();
    string SetupActionKey { get; }
    bool CanConfigure(string statusKey);
    void Configure();
}

public sealed record GameModStatus(
    GameModInstallState State,
    string MessageKey,
    IReadOnlyList<object>? MessageArguments = null,
    IReadOnlySet<GameModActionKind>? EnabledActions = null)
{
    public bool IsInstalled => State is GameModInstallState.Installed or GameModInstallState.UpdateAvailable
        or GameModInstallState.ExternalManagerEnabled;

    // An update can exist even when a conflict or an external manager prevents direct installation.
    public bool HasNewerPackage { get; init; }
    public bool IsUpdateAvailable => HasNewerPackage || State == GameModInstallState.UpdateAvailable;
}

public sealed record GameModOperationProgress(
    double? Fraction,
    string MessageKey,
    IReadOnlyList<object>? MessageArguments = null);

public sealed record GameModOperationResult(
    bool Succeeded,
    string Message,
    bool MessageIsResourceKey = true,
    IReadOnlyList<object>? MessageArguments = null);

/// <summary>Runs game-specific Mod operations without depending on a desktop UI framework.</summary>
public interface IGameModManager
{
    Task<GameModStatus> GetStatusAsync(
        GameModDefinition mod,
        IReadOnlyList<GameModDefinition> catalog,
        IGame game,
        CancellationToken cancellationToken);

    Task<GameModOperationResult> ExecuteActionAsync(
        GameModDefinition mod,
        IReadOnlyList<GameModDefinition> catalog,
        GameModActionKind action,
        IGame game,
        IProgress<GameModOperationProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Optional capability implemented by a game plugin that can manage catalog Mods.</summary>
public interface IGameWithModCatalog
{
    string ModCatalogGameId { get; }
    Uri ModRepositoryUri { get; }
    IGameModManager ModManager { get; }
}
