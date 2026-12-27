using System.Text;
using System.Text.RegularExpressions;
using Files = System.Collections.Generic.IReadOnlyDictionary<string, byte[]>;

namespace ZTMZ.PacenoteTool.KT;

internal sealed record Wrc7GameResources(
    Wrc7PacenoteCatalog? Pacenotes, WrcGenerationsSessionCatalog? Names,
    IReadOnlyList<(string Key, int Mask)> Stages, string? TelemetryError);

internal sealed record Wrc9GameResources(
    WrcGenerationsPacenoteCatalog? Pacenotes, WrcGenerationsSessionCatalog? Names, string? TelemetryError);

/// <summary>Live voice decoding needs the game's own pacenote definitions even when stage metadata is unavailable.</summary>
internal static class KtGameResources
{
    private static readonly NLog.Logger Log = NLog.LogManager.GetCurrentClassLogger();

    internal static Wrc7GameResources LoadWrc7(string directory, bool liveAudio = true, bool telemetry = true)
    {
        var (voice, data, error) = Read(directory, "WRC7", liveAudio, telemetry);
        var notes = Catalog(voice, "WRC7", files =>
            Wrc7PacenoteCatalog.Parse(Encoding.UTF8.GetString(files["PACENOTES.CFG"])));
        if (data == null) return new(notes, null, [], error);
        try
        {
            var stages = new List<(string Key, int Mask)>();
            foreach (Match match in Regex.Matches(Encoding.UTF8.GetString(data["RALLIES.CFG"]),
                @"\bName\s*=\s*LocalesId\.(STAGENAME_\w+)\s*,[^{}]*?SelectiveLoadId\s*=\s*(\d+)",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
            {
                var bit = int.Parse(match.Groups[2].Value);
                if (bit is >= 0 and < 31) stages.Add((match.Groups[1].Value, 1 << bit));
            }
            if (stages.Count == 0) throw new InvalidDataException("No usable WRC7 stage definitions in RALLIES.CFG");
            return new(notes, Names(data), stages.AsReadOnly(), null);
        }
        catch (Exception ex) when (InvalidMetadata(ex))
        {
            return new(notes, null, [], Report("WRC7", ex));
        }
    }

    internal static Wrc9GameResources LoadWrc9(string directory, bool liveAudio = true, bool telemetry = true)
    {
        var (voice, data, error) = Read(directory, "WRC9", liveAudio, telemetry);
        var notes = Catalog(voice, "WRC9", files => WrcGenerationsPacenoteCatalog.Parse(
            Encoding.UTF8.GetString(files["PACENOTES.CFG"]), Encoding.UTF8.GetString(files["PACENOTEBLOCKS.CFG"])));
        if (data == null) return new(notes, null, error);
        try
        {
            return new(notes, Names(data), null);
        }
        catch (Exception ex) when (InvalidMetadata(ex))
        {
            return new(notes, null, Report("WRC9", ex));
        }
    }

    private static T? Catalog<T>(Files? files, string game, Func<Files, T> parse) where T : class
    {
        if (files == null) return null;
        try { return parse(files); }
        catch (Exception ex) when (InvalidMetadata(ex))
        {
            Log.Warn(ex, "{0} pacenote definitions unavailable", game);
            return null;
        }
    }

    private static (Files? Voice, Files? Metadata, string? Error) Read(
        string directory, string game, bool liveAudio, bool telemetry)
    {
        string[] voice = game == "WRC7" ? ["PACENOTES.CFG"] : ["PACENOTES.CFG", "PACENOTEBLOCKS.CFG"];
        string[] metadata = ["LOCALISATION_EN.PLOC", "LOCALISATION.LUA", "CARS.CFG"];
        if (game == "WRC7") metadata = [..metadata, "RALLIES.CFG"];

        Files ReadFiles(string[] names) => WrcGenerationsArchive.ReadResources(directory,
            new HashSet<string>(names, StringComparer.OrdinalIgnoreCase), legacyWrc7: true);

        // Read the archives once on a normal installation. A malformed or
        // missing payload must only affect the feature that requested it.
        if (liveAudio && telemetry)
        {
            try
            {
                var all = ReadFiles([..voice, ..metadata]);
                return (all, all, null);
            }
            catch (Exception ex) when (InvalidMetadata(ex))
            {
                Log.Debug(ex, "{0} loading pacenote and telemetry definitions separately", game);
            }
        }
        Files? notes = null;
        if (liveAudio)
        {
            try { notes = ReadFiles(voice); }
            catch (Exception ex) when (InvalidMetadata(ex)) { Log.Warn(ex, "{0} pacenote definitions unavailable", game); }
        }
        if (!telemetry) return (notes, null, null);
        try { return (notes, ReadFiles(metadata), null); }
        catch (Exception ex) when (InvalidMetadata(ex)) { return (notes, null, Report(game, ex)); }
    }

    private static WrcGenerationsSessionCatalog Names(Files data) =>
        new(data["LOCALISATION_EN.PLOC"], Encoding.UTF8.GetString(data["LOCALISATION.LUA"]),
            Encoding.UTF8.GetString(data["CARS.CFG"]));

    private static bool InvalidMetadata(Exception error) =>
        error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or FormatException or OverflowException or RegexMatchTimeoutException;

    private static string Report(string game, Exception error)
    {
        Log.Warn(error, "{0} telemetry definitions unavailable.", game);
        return error.Message;
    }
}
