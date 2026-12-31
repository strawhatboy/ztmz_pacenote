// Another way to read pacenote
// from the memory
// (0x7EABA8) + 0x10, seems to be 0x440BBB0
// then (0x440BBB0) + 0x20 is the pacenotes count
// (0x440BBB0) + 0x24 is the pointer of pacenotes
// read pacenotes from (pointer of pacenotes) by pacenote count

//TODO: ScriptReader, ScriptResource should be changed to use sqlite files.

using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using IniParser;
using IniParser.Model;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System;
using System.Text.RegularExpressions;
using System.Diagnostics;
using CsvHelper.Expressions;
using Neo.IronLua;

namespace ZTMZ.PacenoteTool.RBR;

internal readonly record struct RBRPacenoteEncoding(
    int StandardPacenoteType,
    int CustomPacenoteType,
    int ModifierFlags);

public class RBRGamePacenoteReader : BasePacenoteReader
{
    // Jannemod packs a 12-bit custom call ID above the lower 19 modifier bits.
    private const int CustomPacenoteTypeShift = 19;
    private const int CustomPacenoteTypeMask = 0xFFF;
    private const int PacenoteModifierMask = (1 << CustomPacenoteTypeShift) - 1;

    private static readonly NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    public Dictionary<int, string> TrackNoNameMap = new();
    public Dictionary<int, string> TrackNoStageNameMap = new();
    public string RBRRootDir { get; private set; } = "";

    public static string WEATHER_SUFFIX_MORNING = "_M";
    public static string WEATHER_SUFFIX_EVENING = "_E";
    public static string WEATHER_SUFFIX_NOON = "_N";
    public static string WEATHER_SUFFIX_OVERCAST = "_O";
    public static string FILE_EXTENSION_DRIVELINE = ".dls";
    public static string FILE_EXTENSION_PACENOTE = ".pacenote";
    public static string FILE_EXTENSION_INI_PACENOTE = ".ini";
    private static List<string> DLS_FILE_SUFFIXES = new List<string>() { 
        WEATHER_SUFFIX_EVENING + FILE_EXTENSION_DRIVELINE,
        WEATHER_SUFFIX_MORNING + FILE_EXTENSION_DRIVELINE,
        WEATHER_SUFFIX_NOON + FILE_EXTENSION_DRIVELINE,
        WEATHER_SUFFIX_OVERCAST + FILE_EXTENSION_DRIVELINE,
    };
    public static string FILE_INI_PACENOTE = "pacenotes.ini";
    public static string BTB_TRACKS_DIR = "RX_CONTENT\\Tracks";
    public bool IsUsingCustomPacenote(string traceName) =>
        RBRPacenoteSelectionResolver.Resolve(RBRRootDir, traceName).UseCustomDefinition;

    public RBRGamePacenoteReader()
    {
        Configure(null);
    }

    internal void Configure(RBRGameInstallationConfig? configuration)
    {
        TrackNoNameMap.Clear();
        TrackNoStageNameMap.Clear();

        if (!RBRGameInstallPathResolver.TryResolveRoot(configuration, out var rootDirectory, out _))
        {
            RBRRootDir = "";
            return;
        }

        RBRRootDir = rootDirectory;
        try
        {
            LoadInstallationData();
        }
        catch (Exception exception)
        {
            TrackNoNameMap.Clear();
            TrackNoStageNameMap.Clear();
            _logger.Error(exception, "Unable to read RBR installation data from {0}.", RBRRootDir);
        }
    }

    private void LoadInstallationData()
    {
        var trackFilePath = Path.Join(RBRRootDir, "Maps\\Tracks.ini");
        if (!File.Exists(trackFilePath))
        {
            return;
        }

        var parser = new FileIniDataParser();

        var personalDefPath = Path.Join(RBRRootDir, "rallysimfans_personal.ini");
        var personalDefNoNameMap = new Dictionary<int, string>();
        if (File.Exists(personalDefPath)) 
        {
            try
            {
                var personalDefData = new FileIniDataParser().ReadFile(personalDefPath);
                foreach (SectionData section in personalDefData.Sections)
                {
                    if (!section.SectionName.Contains("stage", StringComparison.OrdinalIgnoreCase) ||
                        !TryGetSectionNumber(section.SectionName, out var mapNo)) continue;
                    var name = trimIniValue(section.Keys["name"]);
                    if (!string.IsNullOrWhiteSpace(name)) personalDefNoNameMap[mapNo] = name;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or IniParser.Exceptions.ParsingException)
            {
                // RSF's optional overrides must not prevent loading the main stage list.
                _logger.Warn(ex, "Cannot read personal RBR stage names. Using Tracks.ini.");
            }
        }

        IniData data = parser.ReadFile(trackFilePath);
        foreach (SectionData section in data.Sections)
        {
            if (!TryGetSectionNumber(section.SectionName, out var mapNo) ||
                (!section.Keys.ContainsKey("StageName") && !section.Keys.ContainsKey("TrackName"))) continue;
            var mapStageName = "";
            var mapTrackName = "";  // the path

            if (section.Keys.ContainsKey("StageName"))
            {
                mapStageName = trimIniValue(section.Keys["StageName"]);
            }
            if (section.Keys.ContainsKey("TrackName"))
            {
                mapTrackName = trimIniValue(section.Keys["TrackName"]);
            }

            if (!TrackNoNameMap.TryAdd(mapNo, mapTrackName)) continue;
            if (personalDefNoNameMap.ContainsKey(mapNo) && mapStageName != personalDefNoNameMap[mapNo]) 
            {
                _logger.Warn("Track {0} has different name in Tracks.ini and rallysimfans_personal.ini, using the name {1} in rallysimfans_personal.ini, instead of {2}", mapNo, personalDefNoNameMap[mapNo], mapStageName);
                mapStageName = personalDefNoNameMap[mapNo];
            }
            TrackNoStageNameMap.Add(mapNo, mapStageName);
        }

    }

    private static bool TryGetSectionNumber(string section, out int number) =>
        int.TryParse(new string(section.Where(char.IsAsciiDigit).ToArray()),
            NumberStyles.None, CultureInfo.InvariantCulture, out number);

    private string trimIniValue(string value) 
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (value.StartsWith("\""))
        {
            value = value.Substring(1);
        }

        if (value.EndsWith("\""))
        {
            value = value.Substring(0, value.Length - 1);
        }

        return value;
    }

    /// <summary>
    /// <param name="track">the track name with TrackNo inside, like [198]Sipirkakim II Snow</param>
    /// </summary>

    public override ScriptReader ReadPacenoteRecord(string profile, IGame game, string track)
    {
        // extract trackNo from track name
        if (!TryParseStage(track, out var trackNo, out var trackName)) return null;

        var selection = RBRPacenoteSelectionResolver.Resolve(RBRRootDir, trackName);
        var rbrMemReader = ((RBRGameDataReader)game.GameDataReader).memDataReader;
        selection = RBRPacenoteSelectionResolver.PreferLoaded(selection, rbrMemReader.ReadLoadedPacenote(trackNo), trackNo);
        var fileName = GetScriptFileForReplaying(profile, game, track, true, selection);
        if (fileName.EndsWith(FILE_EXTENSION_PACENOTE, StringComparison.OrdinalIgnoreCase)) {
            // *.pacenote
            return base.ReadPacenoteRecord(profile, game, track);
        } else {
            // Match raw records before translating them with the selected definition.
            var notes = rbrMemReader.ReadRawPacenotes();
            selection = RBRPacenoteSelectionResolver.MatchTiedFiles(selection, notes);
            if (selection.FilePath.Length != 0) fileName = selection.FilePath;
            _logger.Info("Reading pacenote from memory for track {0}", track);
            _logger.Info("RBR pacenote selection for {0}: {1}, file: {2}, loaded title: {3}", track, selection.Status, selection.FilePath, selection.LoadedTitle);
            var pacenoteDef = selection.UseCustomDefinition
                ? Convert.ToString(((CommonGameConfigs)game.GameConfigurations[CommonGameConfigs.Name])[RBR.PacenoteDefinitionConfigKey])
                : AppLevelVariables.Instance.GetPath(Path.Combine(Constants.PATH_GAMES, "default.zdb"));
            if (!EnsurePacenoteDefinition(game, pacenoteDef))
                return null;
            game.OnCustomMessage(selection.MessageLevel, selection.FormatMessage(track, I18NLoader.Instance.ResolveByKey));
            var sr = RBRMemDataReader.Translate(notes);
            if (sr?.PacenoteRecords.Count > 0)
            {
                _logger.Info("Pacenotes from memory found for track {0}, {1} records", track, sr.PacenoteRecords.Count);
            }
            else if (fileName.EndsWith(FILE_EXTENSION_INI_PACENOTE, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Info("Reading pacenote from ini file {0} for track {1}", fileName, track);
                sr = ReadPacenoteRecordFromIniFile(fileName);
            }
            else if (fileName.EndsWith(FILE_EXTENSION_DRIVELINE, StringComparison.OrdinalIgnoreCase))
            {
                sr = ReadPacenoteRecordFromDLSFile(fileName);
            }
            else return null;

            if (sr != null)
                sr.PacenoteSourceWarning = selection.SourceWarning(I18NLoader.Instance.ResolveByKey);
            return sr;
        }
        
    }

    internal static bool EnsurePacenoteDefinition(IGame game, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && RBRScriptResource.Instance.DBPath == path)
            return true;
        if (RBRScriptResource.Instance.LoadData(path).GetAwaiter().GetResult())
            return true;

        game.OnCustomMessage(2, string.Format(
            I18NLoader.Instance["game.rbr.message.pacenote_definition_unavailable"], path ?? string.Empty));
        return false;
    }

    internal static bool TryParseStage(string track, out int number, out string name)
    {
        number = -1;
        name = string.Empty;
        if (string.IsNullOrEmpty(track) || track[0] != '[') return false;
        int end = track.IndexOf(']');
        if (end < 2 || !int.TryParse(track.AsSpan(1, end - 1),
            NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return false;
        number = id;
        name = track[(end + 1)..];
        return true;
    }

    // An INI field contains a single number. Accept decimal commas in localized
    // files without ever interpreting a decimal point as a thousands separator.
    internal static bool TryReadIniDistance(string? text, out float distance) =>
        float.TryParse(text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out distance)
        && float.IsFinite(distance);

    internal static bool TryReadIniNote(SectionData section, out RBRRawPacenote note)
    {
        note = default;
        int flag = 0;
        if (!int.TryParse(section.Keys["type"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var type) ||
            !TryReadIniDistance(section.Keys["distance"], out var distance) ||
            (section.Keys.ContainsKey("flag") &&
             !int.TryParse(section.Keys["flag"], NumberStyles.Integer, CultureInfo.InvariantCulture, out flag)))
            return false;
        note = new(type, flag, distance);
        return true;
    }

    public ScriptReader ReadPacenoteRecordFromIniFile(string iniFile)
    {
        if (!File.Exists(iniFile))
        {
            return null;
        }

        var dynamicRecords = new List<DynamicPacenoteRecord>();
        var parser = new FileIniDataParser();
        IniData data = parser.ReadFile(iniFile);

        foreach (var section in data.Sections)
        {
            if (Regex.IsMatch(section.SectionName, "^P[0-9]+$"))
            {
                if (!TryReadIniNote(section, out var note))
                {
                    _logger.Warn("Skipping invalid RBR pacenote section {0}", section.SectionName);
                    continue;
                }

                var record = GetDynamicPacenoteRecord(note.Type, note.Flag, note.Distance);

                if (record != null && !string.IsNullOrEmpty(record.Pacenote))
                {
                    dynamicRecords.Add(record);
                }
            }
        }

        dynamicRecords.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        return ScriptReader.ReadFromDynamicPacenoteRecords(dynamicRecords);
    }
    
    public ScriptReader ReadPacenoteRecordFromDLSFile(string dlsFile) 
    {
        if (!File.Exists(dlsFile))
        {
            return null;
        }

        var dynamicRecords = new List<DynamicPacenoteRecord>();
        using (var fs = File.OpenRead(dlsFile))
        {
            fs.Seek(0x38, SeekOrigin.Begin);
            var offsetType = fs.ReadByte() == 1 ? 0 : 1;

            var offsetFingerPrint = new byte[0x0C];
            var numOfPacenoteRecords = 0;

            var numOfPacenoteOffset = 0x5C;
            while (numOfPacenoteOffset < 0x200)
            {
                fs.Seek(numOfPacenoteOffset, SeekOrigin.Begin);
                var read = fs.Read(offsetFingerPrint, 0, 0x0C);
                // seek back
                fs.Seek(numOfPacenoteOffset, SeekOrigin.Begin);
                if (read < 3)
                {
                    numOfPacenoteRecords = 0;
                    break;
                }

                if (offsetType == 0 || (offsetFingerPrint[0] != 0x00 && offsetFingerPrint[0x04] == 0x00 && offsetFingerPrint[0x08] == 0x1C))
                {
                    numOfPacenoteRecords = BitConverter.ToInt32(offsetFingerPrint.Take(4).ToArray(), 0);
                    break;
                }

                numOfPacenoteOffset += 0x04;
            }

            if (numOfPacenoteRecords <= 0 || numOfPacenoteRecords >= 50000)
            {
                _logger.Error("Invalid number of pacenote records: " + numOfPacenoteRecords);
                return null;
            }

            var dataOffset = numOfPacenoteOffset + 0x20;
            fs.Seek(dataOffset, SeekOrigin.Begin);
            var dword = new byte[4];
            var dataOffsetRead = fs.Read(dword, 0, 4);
            fs.Seek(dataOffset, SeekOrigin.Begin);
            if (dataOffsetRead != 4)
            {
                _logger.Error("Failed to read data offset");
                return null;
            }

            var dataOffsetValue = BitConverter.ToInt32(dword, 0);
            // read pacenotes
            for (var i = 0; i < numOfPacenoteRecords; i++)
            {
                var offset = dataOffsetValue + i * 0x0C; // 32-bit * 4
                fs.Seek(offset, SeekOrigin.Begin);
                dword = new byte[0x0C];
                var pacenoteRecordRead = fs.Read(dword, 0, 0x0C);
                fs.Seek(offset, SeekOrigin.Begin);

                if (pacenoteRecordRead < 0x0C)
                {
                    break;
                }

                var pacenoteType = BitConverter.ToInt32(dword, 0);
                var flag = BitConverter.ToInt32(dword, 0x04);
                var distance = BitConverter.ToSingle(dword, 0x08);
                var record = GetDynamicPacenoteRecord(pacenoteType, flag, distance);

                if (record != null)
                {
                    dynamicRecords.Add(record);
                }
            }
        }

        dynamicRecords.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        return ScriptReader.ReadFromDynamicPacenoteRecords(dynamicRecords);
    }

    private static string getModifiersFromFlag(int flag)
    {
        var modifiers = new List<string>();
        if (flag < 0 || flag > PacenoteModifierMask) {
            return "";
        }
        foreach (var modifierType in getModifierTypesFromFlag(flag))
        {
            var ztmzIds = RBRScriptResource.Instance.ModiferId2ZTMZids[modifierType];
            //it's a list!!! use comma separated string
            modifiers.Add(string.Join(",", from p in ztmzIds select Base.Script.ScriptResource.Instance.FilenameDict[p].First()));
        }
        return string.Join(",", modifiers);
    }

    private static List<int> getModifierTypesFromFlag(int flag)
    {
        if (flag < 0 || flag > PacenoteModifierMask)
        {
            return [];
        }

        return RBRScriptResource.Instance.ModiferId2ZTMZids.Keys
            .Where(modifierType => (flag & modifierType) == modifierType)
            .OrderBy(modifierType => modifierType)
            .ToList();
    }

    public static DynamicPacenoteRecord GetDynamicPacenoteRecord(int ptype, int pflag, float pdistance)
    {
        if (ptype < 0) {
            // wtf is this.
            return null;
        }
        var encoding = DecodePacenoteEncoding(ptype, pflag);
        var effectivePacenoteType = encoding.CustomPacenoteType > 0 &&
                                    RBRScriptResource.Instance.PacenoteId2ZTMZIds.ContainsKey(encoding.CustomPacenoteType)
            ? encoding.CustomPacenoteType
            : encoding.StandardPacenoteType;
        var modifierFlags = encoding.ModifierFlags;
        DynamicPacenoteRecord record = new DynamicPacenoteRecord();
        // remove ID_2_PACENOTE
        if (RBRScriptResource.Instance.PacenoteId2ZTMZIds.ContainsKey(effectivePacenoteType))
        {
            var ztmzIds = RBRScriptResource.Instance.PacenoteId2ZTMZIds[effectivePacenoteType];
            record.Pacenote = string.Join(",", from p in ztmzIds select Base.Script.ScriptResource.Instance.FilenameDict[p].First());
        } else {
            // log warning
            _logger.Warn("Pacenote mapping {0} from RBR to ZTMZ not found, along with flag {1} and distance {2}", effectivePacenoteType, modifierFlags, pdistance);
            if (RBRScriptResource.Instance.PacenotesDict.ContainsKey(effectivePacenoteType)) {
                _logger.Warn("Pacenote type {0} found in RBRScriptResource, which is {1}, but not mapped to ZTMZ", effectivePacenoteType, RBRScriptResource.Instance.PacenotesDict[effectivePacenoteType].First().name);
            } else {
                _logger.Warn("Pacenote type {0} not found in RBRScriptResource", effectivePacenoteType);
            }
        }
        record.Modifier = getModifiersFromFlag(modifierFlags);
        record.Distance = pdistance;
        record.SourceAudioCue = new GamePacenoteAudioCue
        {
            ProviderId = RBRInstalledCodriverAudioProvider.ProviderId,
            PacenoteType = effectivePacenoteType,
            ModifierFlags = modifierFlags,
            ModifierTypes = getModifierTypesFromFlag(modifierFlags)
        };

        if (!string.IsNullOrEmpty(record.Pacenote))
        {
            return record;
        }

        return null;
    }

    internal static RBRPacenoteEncoding DecodePacenoteEncoding(int standardPacenoteType, int encodedFlags)
    {
        var rawFlags = unchecked((uint)encodedFlags);
        var customPacenoteType = (int)((rawFlags >> CustomPacenoteTypeShift) & CustomPacenoteTypeMask);
        var modifierFlags = (int)(rawFlags & PacenoteModifierMask);
        return new RBRPacenoteEncoding(standardPacenoteType, customPacenoteType, modifierFlags);
    }

    public override string GetScriptFileForReplaying(string profile, IGame game, string track, bool fallbackToDefault = true)
        => GetScriptFileForReplaying(profile, game, track, fallbackToDefault, null);

    private string GetScriptFileForReplaying(string profile, IGame game, string track, bool fallbackToDefault,
        RBRPacenoteSelection? selection)
    {
        // 0. try our pacenotes
        var basePacenoteFile = base.GetScriptFileForReplaying(profile, game, track, fallbackToDefault);
        if (!string.IsNullOrEmpty(basePacenoteFile))
        {
            return basePacenoteFile;
        }

        if (!TryParseStage(track, out var trackNo, out var trackName)) return string.Empty;
        // Use the selected file, not an unrelated newer variant.
        selection ??= RBRPacenoteSelectionResolver.Resolve(RBRRootDir, trackName);
        if (!string.IsNullOrEmpty(selection.FilePath))
            return selection.FilePath;

        if (!TrackNoNameMap.ContainsKey(trackNo))
        {
            // BTB track
            return Path.Join(RBRRootDir, BTB_TRACKS_DIR, trackName, FILE_INI_PACENOTE);
        } else {
            // DLS track
            foreach (var suffix in DLS_FILE_SUFFIXES)
            {
                // we dont care about the weather
                var dlsFile = Path.Join(RBRRootDir, TrackNoNameMap[trackNo] + suffix);
                if (File.Exists(dlsFile))
                {
                    return dlsFile;
                }
            }
            return "";
        }
    }

    public override string GetScriptFileForRecording(string profile, IGame game, string track)
    {
        return base.GetScriptFileForRecording(profile, game, track);
    }

    public string GetTrackNameFromConfigById(int trackId)
    {
        if (TrackNoStageNameMap.ContainsKey(trackId))
        {
            return TrackNoStageNameMap[trackId];
        }
        return "";
    }
}
