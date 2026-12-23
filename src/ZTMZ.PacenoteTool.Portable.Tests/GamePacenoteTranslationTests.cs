using Microsoft.Data.Sqlite;
using Xunit;
using ZTMZ.PacenoteTool.AC;
using ZTMZ.PacenoteTool.Base.Script;
using ZTMZ.PacenoteTool.KT;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class GamePacenoteTranslationTests
{
    private static HashSet<string> ReadVocabulary()
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(AppContext.BaseDirectory, "TestData", "official-data.zdb"),
            Mode = SqliteOpenMode.ReadOnly
        }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT filename FROM pacenote_filenames";
        using var rows = query.ExecuteReader();
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        while (rows.Read()) tokens.Add(rows.GetString(0));
        return tokens;
    }

    [Fact]
    public void OfflineDistancesMatchThePackagedDatabase()
    {
        var official = ReadVocabulary().Where(t => t.All(char.IsAsciiDigit) && t.Length >= 2).OrderBy(int.Parse);
        Assert.Equal(official, PacenoteDistance.StandardTokens);
    }

    [Theory]
    [InlineData("KeepRight-Into-LeftAcuteHP", "keep_right into left_acute")]
    [InlineData("RightAcuteHP-And-LeftOpenHP", "right_acute and open_hairpin_left")]
    [InlineData("RightOpenHP-OpensLate", "open_hairpin_right opens late")]
    [InlineData("LeftKink-RightKink", "slight_left slight_right")]
    [InlineData("LeftChicaneEntry-RightChicaneEntry", "left_entry_chicane right_entry_chicane")]
    [InlineData("UnderBridge-OverBridge", "under_bridge over_bridge")]
    [InlineData("Dist550-Left3-Into-Left3-Dist560", "500 3_left into 3_left 600")]
    [InlineData("RocksInside-And-RocksOutside", "rocks_inside and rocks_outside")]
    [InlineData(" s_ResetPause1 - TightensLate - Pause0.25s - Tighten6 ", "tightens late tightens_to_6")]
    public void AcrLiveAndOfflineUseOrderedDatabaseTokens(string source, string expected)
    {
        var vocabulary = ReadVocabulary();
        Assert.True(ACRPacenoteTokenMap.TryMap(source, vocabulary, out var tokens));
        Assert.Equal(expected.Split(' '), tokens);
        Assert.All(tokens, token => Assert.Contains(token, vocabulary));
        var record = ACRPacenoteTokenTranslator.Translate([source]);
        Assert.Equal(tokens, record.Pacenotes.Select(note => note.Note));
    }

    [Fact]
    public void AcrRejectsInvalidCompoundsWithoutLosingAdjacentCalls()
    {
        var record = ACRPacenoteTokenTranslator.Translate(
            ["Left3", "Dist-40", "Dist5", "Right4-Unknown", "Pause1", "Into", "Left3"]);
        Assert.Equal(["3_left", "into", "3_left"], record.Pacenotes.Select(note => note.Note));
    }

    [Theory]
    [InlineData("m10", "20")]
    [InlineData("m575", "600")]
    [InlineData("ROUNDABOUT_1STEXIT", "roundabout/exit/1")]
    [InlineData("ROUNDABOUT_3RDEXIT", "roundabout/exit/3")]
    [InlineData("ROUNDABOUT_5THEXIT", "roundabout/exit/5")]
    [InlineData("DANGER", "double_caution")]
    [InlineData("BUMPY", "bumps")]
    [InlineData("sign_out", "sign/outside")]
    [InlineData("bush_in", "bush/inside")]
    [InlineData("hay", "bales")]
    [InlineData("building_out", "house/outside")]
    public void KtAliasesMapAgainstPackagedTokens(string atom, string expected)
    {
        Assert.True(WrcGenerationsTokenMapper.TryMap(atom, ReadVocabulary(), out var actual));
        Assert.Equal(expected.Split('/'), actual);
    }

    [Fact]
    public void Wrc9PreservesDirectionsAndGradesThroughTheWholeBlock()
    {
        var catalog = WrcGenerationsPacenoteCatalog.Parse("""
            PaceNotes = {
              CHICANE_RIGHT = { DetailedSound = "Atom_CHICANE_RIGHT" },
              CHICANE_RIGHTENTRY = { DetailedSound = "Atom_CHICANE_RIGHTENTRY" },
              LEFT_RIGHT_4 = { DetailedSound = "Atom_LEFT_RIGHT_4" },
              RIGHT_LEFT_6 = { DetailedSound = "Atom_RIGHT_LEFT_6" },
              DONUT = { DetailedSound = "Atom_DONUT" },
            }
            """, """
            PaceNoteBlocks = {
              Block_0001 = { "CHICANE_RIGHT", "LEFT_RIGHT_4", "DONUT", "RIGHT_LEFT_6", "CHICANE_RIGHTENTRY" },
            }
            """);
        const string resource = "DATA:/SOUNDS/VOICE/EN/PACENOTES/MALE/BLOCK_0001.PAF";
        var vocabulary = ReadVocabulary();
        var decoder = new Wrc9LivePacenoteDecoder(catalog, vocabulary);
        Assert.True(decoder.TryDecode(1, 2, resource, out var result));
        Assert.Equal("left_entry_chicane/twisty_left/4/reverse_donut/twisty_right/6/right_entry_chicane", result!.Record.RawText);
        vocabulary.Remove("reverse_donut");
        Assert.False(decoder.TryDecode(1, 2, resource, out _));
    }

    [Fact]
    public void Wrc7ResolvesSharedSoundsAndHonoursIndividualModeSettings()
    {
        var catalog = Wrc7PacenoteCatalog.Parse("""
            PaceNotes = {
              BUMPS = { DetailedSound = "PN_Bumps", AccessibleSound = "PN_Bumps" },
              BUMPY = { DetailedSound = "PN_Bumps", AccessibleSound = "PN_Bumps" },
              DANGER = { DetailedSound = "PN_Danger", AccessibleSound = "PN_Danger" },
              danger2 = { DetailedSound = "PN_Danger", AccessibleSound = "PN_Danger" },
              tightens_4 = { DetailedSound = "PN_Tighten4", AccessibleSound = "PN_Tighten3" },
              tightens_6 = { DetailedSound = "PN_Tighten6", AccessibleSound = "PN_Tighten4" },
              tightens_8 = { DetailedSound = "PN_Tighten8", AccessibleSound = "PN_Tighten5" },
              tree_in = { DetailedSound = "PN_TreeIn", AccessibleSound = "", Category = "DANGER" },
              _and = { DetailedSound = "PN_And", AccessibleSound = "PN_And" },
            }
            PaceNotesMerging = {
              PN_And = {
                PN_TreeInt = "PN_AndTreeIn",
                PN_JumpMaybe_01 = "PN_AndJumpMaybe_01",
                PN_Tighten8 = "PN_AndTighten8",
              },
            }
            """);
        var decoder = new Wrc7LivePacenoteDecoder(catalog, ReadVocabulary());
        string? Decode(string sound, bool? mode) =>
            decoder.TryDecode(1, 2, sound, mode, out var note) ? note!.Record.RawText : null;

        Assert.Equal("bumps", Decode("PN_Bumps", null));
        Assert.Equal("double_caution", Decode("PN_Danger", null));
        Assert.Equal("tightens_to_3", Decode("PN_Tighten4", false));
        Assert.Equal("tightens_to_4", Decode("PN_Tighten4", true));
        Assert.Null(Decode("PN_Tighten4", null));
        Assert.Equal("and/tightens_to_5", Decode("PN_AndTighten8", false));
        Assert.Equal("and/tree_inside", Decode("PN_AndTreeIn", false));
        Assert.Null(Decode("PN_AndTreeIn", true));
        Assert.Equal("and/jump_maybe", Decode("PN_AndJumpMaybe_01", false));
        Assert.Null(Decode("PN_JumpMaybe_01", false));
    }
}
