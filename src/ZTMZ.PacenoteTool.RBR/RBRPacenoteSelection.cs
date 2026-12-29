using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using IniParser;

namespace ZTMZ.PacenoteTool.RBR;

internal enum RBRPacenoteSelectionStatus
{
    NotConfigured, Disabled, DirectoryMissing, StageMissing, DefaultSelected, CustomSelected, Unknown,
    SelectedRecommended, LoadedRecommended, LoadedDefault, LoadedOther
}

// Runtime evidence takes precedence; disk-only states do not prove what the plugin loaded.
internal sealed record RBRPacenoteSelection(RBRPacenoteSelectionStatus Status, string FilePath = "", string LoadedTitle = "", string DirectoryPath = "")
{
    internal string[] TiedFiles { get; init; } = [];

    public bool IsRecommended => Status is RBRPacenoteSelectionStatus.LoadedRecommended
        or RBRPacenoteSelectionStatus.SelectedRecommended;
    public bool UseCustomDefinition => IsRecommended || Status is RBRPacenoteSelectionStatus.LoadedOther
        or RBRPacenoteSelectionStatus.CustomSelected;
    public int MessageLevel => IsRecommended ? 1 : 2;

    // A missing marker or stage folder cannot establish what RBR loaded.
    public string MessageKey => "game.rbr.message.selection_" + (Status is
        RBRPacenoteSelectionStatus.NotConfigured or RBRPacenoteSelectionStatus.StageMissing
        ? RBRPacenoteSelectionStatus.Unknown : Status);

    public string FormatMessage(string track, Func<string, string> text)
    {
        var title = LoadedTitle.Length > 0 ? LoadedTitle : Path.GetFileNameWithoutExtension(FilePath);
        var message = string.Format(text(MessageKey), track, title, DirectoryPath);
        return IsRecommended ? message : message + "\n" +
            string.Format(text("game.rbr.message.selection_Switch"), text("gameMods.title"));
    }

    // This short label is shared with the dashboard. Keep local paths and file names off the wire.
    public string SourceWarning(Func<string, string> text) => IsRecommended ? string.Empty :
        text(Status is RBRPacenoteSelectionStatus.DefaultSelected or RBRPacenoteSelectionStatus.LoadedDefault
            ? "game.rbr.message.source_Default" : "game.rbr.message.source_Unconfirmed")
        + "\nRSF Launcher → My Pacenotes";
}

internal static class RBRPacenoteSelectionResolver
{
    internal static RBRPacenoteSelection PreferLoaded(RBRPacenoteSelection disk, RBRLoadedPacenote? loaded, int expectedMapId)
    {
        if (loaded == null || loaded.MapId != expectedMapId) return disk;
        return FromFile(loaded.FilePath, loaded.Title);
    }

    public static RBRPacenoteSelection Resolve(string root, string trackName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root))
                return new(RBRPacenoteSelectionStatus.NotConfigured);
            var config = Path.Combine(root, "Plugins", "NGPCarMenu.ini");
            if (!File.Exists(config))
                return ResolveDefaultDirectory(root, trackName);
            var ini = new FileIniDataParser().ReadFile(config);
            var section = ini.Sections.FirstOrDefault(s => s.SectionName.Equals("Default", StringComparison.OrdinalIgnoreCase));
            var path = section?.Keys["MyPacenotesPath"]?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path))
                return ResolveDefaultDirectory(root, trackName);
            if (path.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                return new(RBRPacenoteSelectionStatus.Disabled);
            return ResolveDirectory(Path.GetFullPath(path, root), trackName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or IniParser.Exceptions.ParsingException)
        {
            NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Unable to resolve RBR pacenote selection");
            return new(RBRPacenoteSelectionStatus.Unknown);
        }
    }

    private static RBRPacenoteSelection ResolveDefaultDirectory(string root, string trackName)
    {
        // RSF can leave MyPacenotesPath commented out while still writing stage selection markers.
        // A folder or installed pack by itself says nothing about the selected notes.
        var directory = Path.Combine(root, "Plugins", "NGPCarMenu", "MyPacenotes");
        return ResolveDirectory(directory, trackName, requireMarker: true);
    }

    internal static RBRPacenoteSelection ResolveDirectory(string directory, string trackName, bool requireMarker = false)
    {
        if (!Directory.Exists(directory))
            return requireMarker ? new(RBRPacenoteSelectionStatus.NotConfigured)
                : new(RBRPacenoteSelectionStatus.DirectoryMissing, DirectoryPath: directory);
        trackName = string.Join("_", trackName.Split(Path.GetInvalidFileNameChars()))
            .Replace('\'', '_').Replace('`', '_');
        if (string.IsNullOrWhiteSpace(trackName) || trackName is "." or "..")
            return new(RBRPacenoteSelectionStatus.Unknown);
        var stage = Path.Combine(directory, trackName);
        if (!Directory.Exists(stage)) stage += " BTB";
        if (!Directory.Exists(stage))
            return new(requireMarker ? RBRPacenoteSelectionStatus.NotConfigured : RBRPacenoteSelectionStatus.StageMissing);

        var files = Directory.GetFiles(stage);
        var markers = files.Where(f => Path.GetFileName(f).StartsWith("mypacenote_", StringComparison.OrdinalIgnoreCase)
            && Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (markers.Length == 0 && requireMarker)
            return new(RBRPacenoteSelectionStatus.NotConfigured);
        if (markers.Length != 1)
            return new(RBRPacenoteSelectionStatus.Unknown);
        var selected = Path.GetFileNameWithoutExtension(markers[0])["mypacenote_".Length..];
        if (selected.Equals("default", StringComparison.OrdinalIgnoreCase))
            return new(RBRPacenoteSelectionStatus.DefaultSelected);
        if (selected.Equals("latest", StringComparison.OrdinalIgnoreCase))
        {
            // Packaged files often share a timestamp. Directory order cannot identify the active notes.
            var candidates = files.Where(f => Path.GetExtension(f).Equals(".ini", StringComparison.OrdinalIgnoreCase))
                .Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
            if (candidates.Length == 0) return new(RBRPacenoteSelectionStatus.Unknown);
            if (candidates.Length > 1 && candidates[0].LastWriteTimeUtc == candidates[1].LastWriteTimeUtc)
                return new(RBRPacenoteSelectionStatus.Unknown)
                {
                    TiedFiles = candidates.TakeWhile(c => c.LastWriteTimeUtc == candidates[0].LastWriteTimeUtc)
                        .Select(c => c.FullName).ToArray()
                };
            return FromFile(candidates[0].FullName);
        }
        var file = files.FirstOrDefault(f => Path.GetFileName(f).Equals(selected + ".ini", StringComparison.OrdinalIgnoreCase));
        return file == null ? new(RBRPacenoteSelectionStatus.Unknown) : FromFile(file);
    }

    internal static RBRPacenoteSelection MatchTiedFiles(RBRPacenoteSelection selection, IReadOnlyList<RBRRawPacenote>? live)
    {
        if (selection.TiedFiles.Length == 0 || live is not { Count: > 0 }) return selection;
        // The game may reorder notes. Include repetitions and require one complete match.
        var counts = live.CountBy(note => note).ToDictionary();
        string? match = null;
        foreach (var path in selection.TiedFiles)
        {
            try
            {
                var data = new FileIniDataParser().ReadFile(path);
                if (data.Sections.ContainsSection("PACENOTES") &&
                    int.TryParse(data["PACENOTES"]["count"], out var count) && count != live.Count) continue;
                var remaining = new Dictionary<RBRRawPacenote, int>(counts);
                var matched = 0;
                foreach (var section in data.Sections)
                {
                    var name = section.SectionName;
                    if (name.Length < 2 || name[0] != 'P' || !int.TryParse(name.AsSpan(1), out _)) continue;
                    if (!RBRGamePacenoteReader.TryReadIniNote(section, out var note) ||
                        !remaining.TryGetValue(note, out var left) || left == 0)
                    {
                        matched = -1;
                        break;
                    }
                    remaining[note] = left - 1;
                    matched++;
                }
                if (matched != live.Count) continue;
                if (match != null) return selection;
                match = path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IniParser.Exceptions.ParsingException)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Cannot compare RBR pacenotes in {0}", path);
                return selection;
            }
        }
        return match == null ? selection : FromFile(match);
    }

    private static RBRPacenoteSelection FromFile(string path, string? loadedTitle = null)
    {
        // Only the selected book counts. A pack folder or a JanneV3 co-driver can
        // coexist with an explicit default selection for this particular stage.
        var title = loadedTitle ?? Path.GetFileNameWithoutExtension(path);
        var loaded = loadedTitle != null;
        RBRPacenoteSelectionStatus status;
        if (title.EndsWith("_default", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("default", StringComparison.OrdinalIgnoreCase))
            status = loaded ? RBRPacenoteSelectionStatus.LoadedDefault : RBRPacenoteSelectionStatus.DefaultSelected;
        else if (Regex.IsMatch(title, @"Luppis|Janne[\s._-]*(?:Mod|V?3)|Lao[\s._-]*Wang|老王",
                     RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            status = loaded ? RBRPacenoteSelectionStatus.LoadedRecommended : RBRPacenoteSelectionStatus.SelectedRecommended;
        else
            status = loaded ? RBRPacenoteSelectionStatus.LoadedOther : RBRPacenoteSelectionStatus.CustomSelected;
        return new(status, path, loadedTitle ?? "");
    }
}
