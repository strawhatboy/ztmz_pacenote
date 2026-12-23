using Xunit;
using ZTMZ.PacenoteTool.BeamNG;

namespace ZTMZ.PacenoteTool.Tests.BeamNG;

public class BeamNGPacenoteTranslatorTest
{
    private static readonly string[] Vocabulary =
    [
        "into", "and", "crest", "jump", "4_left", "3_left", "5_right", "dont_cut", "over_crest", "1_right", "6_right", "right_acute", "long", "extra_long",
        "left", "keep_left", "keep_right", "keep_in", "hairpin_left", "open_hairpin_left",
        "20", "30", "40", "50", "60", "80", "90", "100", "150", "200", "500", "1000", "1250"
    ];

    private static string[] Calls(BeamNGRallyPacenote note)
    {
        var translated = BeamNGPacenoteTranslator.Translate(note, Vocabulary);
        Assert.Empty(translated.UnrecognizedWords);
        return translated.Record.Pacenotes.Select(p => p.Note).ToArray();
    }

    private static BeamNGRallyPacenoteStructured Crest() => new()
    {
        Items = { ["2"] = new() { Type = "crest" } }
    };

    [Fact]
    public void WirePacketKeepsAuthoredOrderAndDoesNotReadThePreviewTwice()
    {
        Assert.True(BeamNGRallyBridgePacket.TryParse("""
            {"magic":"ZTMZ_BNG_RALLY","protocolVersion":1,"type":"stage",
             "pacenote":{"text":"into four left 60 jump","distanceBefore":"into","distanceAfter":"60",
               "distanceBeforeModifier":true,"distanceBeforeMeters":25,"distanceAfterMeters":146,
               "structured":{"items":{"5":{"type":"jump"},"4":{"type":"corner","direction":-1,"intensity":140}}}}}
            """u8, out var packet));
        Assert.Equal(["into", "4_left", "60", "jump"], Calls(packet!.Pacenote!));
    }

    [Theory]
    [InlineData("and", "60", "and crest 60")]
    [InlineData("into", "150", "into crest 150")]
    [InlineData("in", "80", "into crest 80")]
    [InlineData("en", "1 50", "into crest 150")]
    [InlineData("para", "1 punto 2 5 km", "and crest 1250")]
    [InlineData("30", "1 km", "30 crest 1000")]
    [InlineData("", "100", "crest 100")]
    [InlineData("", "200", "crest 200")]
    [InlineData("#", "<none>", "crest")]
    [InlineData("<none>", "#", "crest")]
    [InlineData("", "", "crest")]
    public void AuthoredFieldsOverrideMeasuredGapsAndPreview(string before, string after, string expected)
    {
        Assert.Equal(expected.Split(' '), Calls(new()
        {
            Text = "and crest 100", Structured = Crest(),
            DistanceBefore = before, DistanceAfter = after,
            DistanceBeforeMeters = 10, DistanceAfterMeters = 90, DistanceToMeters = 500
        }));
    }

    [Theory]
    [InlineData(4.9, 44, "crest 40")]
    [InlineData(5, 56, "into crest 60")]
    [InlineData(19.9, 99, "into crest 100")]
    [InlineData(20, 125, "and crest 150")]
    [InlineData(39.9, 182, "and crest 200")]
    [InlineData(-1, -1, "crest")]
    [InlineData(0, 0, "crest")]
    public void LegacyBridgeUsesStandardGapThresholds(float before, float after, string expected)
    {
        Assert.Equal(expected.Split(' '), Calls(new()
        {
            Structured = Crest(), DistanceBeforeMeters = before, DistanceAfterMeters = after,
            DistanceToMeters = 500
        }));
    }

    [Theory]
    [InlineData("and crest 60", "and crest 60")]
    [InlineData("in crest 80", "into crest 80")]
    [InlineData("into crest 150", "into crest 150")]
    [InlineData("crest 1 point 2 5 km", "crest 1250")]
    public void LegacyPreviewAndEnglishFreeformKeepEachCallOnce(string text, string expected)
    {
        Assert.Equal(expected.Split(' '), Calls(new() { Structured = Crest(), Text = text }));
        Assert.Equal(expected.Split(' '), Calls(new()
        {
            AudioMode = "freeform", SourceText = text, DistanceBeforeMeters = 12, DistanceAfterMeters = 150,
            Structured = new() { Items = { ["2"] = new() { Type = "jump" } } }
        }));
    }

    [Fact]
    public void MissingExactDistanceNeverTurnsIntoSeveralUnrelatedNumbers()
    {
        var result = BeamNGPacenoteTranslator.Translate(
            new BeamNGRallyPacenote { Structured = Crest(), DistanceAfter = "1 point 7 5 km" },
            ["crest", "1", "5", "7", "1000"]);
        Assert.Equal(["crest", "1000"], result.Record.Pacenotes.Select(p => p.Note));
        Assert.Empty(result.UnrecognizedWords);
    }

    [Theory]
    [InlineData("10", "number_60")]
    [InlineData("60", "number_60")]
    [InlineData("550", "500")]
    [InlineData("551", "600")]
    [InlineData("599", "600")]
    [InlineData("600", "600")]
    public void ClosestDistanceUsesOneClipForStructuredAndFreeformCalls(string distance, string expected)
    {
        string[] tokens = ["crest", "1", "7", "4_left", "600", "number_60", "500"];
        var structured = BeamNGPacenoteTranslator.Translate(new BeamNGRallyPacenote
        {
            Structured = Crest(), DistanceBefore = distance, DistanceAfter = distance
        }, tokens);
        var freeform = BeamNGPacenoteTranslator.Translate($"{distance} crest {distance}", tokens);
        foreach (var result in new[] { structured, freeform })
        {
            Assert.Empty(result.UnrecognizedWords);
            Assert.Equal([expected, "crest", expected], result.Record.Pacenotes.Select(p => p.Note));
        }
    }

    [Fact]
    public void CornerGradesNeverSubstituteForMissingDistances()
    {
        var result = BeamNGPacenoteTranslator.Translate(
            new BeamNGRallyPacenote { Structured = Crest(), DistanceAfter = "80" }, ["crest", "1", "7", "4_left"]);
        Assert.Equal("crest", Assert.Single(result.Record.Pacenotes).Note);
        Assert.Equal("distance:80", Assert.Single(result.UnrecognizedWords));
    }

    [Fact]
    public void LanguageNeutralCallsTakePriorityOverLocalizedDisplay()
    {
        Assert.Equal(["and", "crest", "60"], Calls(new()
        {
            Structured = Crest(), SourceLanguage = "de-de", Text = "Kuppe", DistanceBefore = "and", DistanceAfter = "60"
        }));
    }

    [Fact]
    public void KeepsDirectionAndOpenHairpinDistinctFromOrdinaryCalls()
    {
        Assert.Equal(["left", "keep_left", "keep_right", "keep_in", "open_hairpin_left", "hairpin_left"],
            Calls(new() { SourceText = "left keep left keep right keep in open hairpin left hairpin left" }));
        Assert.Equal(["keep_left", "open_hairpin_left", "jump", "80"], Calls(new()
        {
            Structured = new() { Items = {
                ["2"] = new() { Type = "keepLeft" },
                ["4"] = new() { Type = "corner", Descriptor = "openHairpin", Direction = -1, Intensity = 140, ArcMeters = 120 },
                ["5"] = new() { Type = "jump" }
            } },
            DistanceAfter = "80"
        }));
    }

    [Theory]
    [InlineData("6 right 1 50", "6_right 150")]
    [InlineData("right 1 50", "1_right 50")]
    [InlineData("right one 50", "1_right 50")]
    [InlineData("tight hairpin right 60", "right_acute 60")]
    public void FreeformDistancesCannotChangeTheCorner(string text, string expected)
    {
        Assert.Equal(expected.Split(' '), Calls(new() { SourceText = text }));
    }

    [Fact]
    public void LegacyDirectionFirstGradeDoesNotBecomePartOfTheDistance()
    {
        Assert.Equal(["1_right", "50"], Calls(new()
        {
            Text = "right 1 50",
            Structured = new() { Items = {
                ["4"] = new() { Type = "corner", Direction = 1, Intensity = 30 }
            } }
        }));
    }

    [Theory]
    [InlineData("into 5 right", "into 5_right")]
    [InlineData("60 6 right don't cut over crest", "60 6_right dont_cut over_crest")]
    [InlineData("into 5 right | crest", "into 5_right crest")]
    [InlineData("into 5 right | and crest", "into 5_right and crest")]
    public void OldAutomaticNotebookUsesAuthoredCallsInsteadOfConflictingProjection(string text, string expected)
    {
        Assert.Equal(expected.Split(' '), Calls(new()
        {
            AudioMode = "1", Text = text, SourceLanguage = "english",
            Structured = new() { Items = {
                ["4"] = new() { Type = "corner", Direction = -1, Intensity = 140 }
            } }
        }));
    }

    [Fact]
    public void OldAutomaticStructuredNotebookKeepsGeometryAndSuppressedLink()
    {
        Assert.Equal(["4_left", "60"], Calls(new()
        {
            AudioMode = "1", Text = """{ "medium left", "60" }""", DistanceBeforeMeters = 12,
            Structured = new() { Items = {
                ["4"] = new() { Type = "corner", Direction = -1, Intensity = 140 }
            } }
        }));
    }

    [Fact]
    public void LegacyPreviewDoesNotDuplicateIntoModifier()
    {
        Assert.Equal(["into", "crest"], Calls(new()
        {
            Text = """{ "into crest" }""",
            Structured = new() { Items = { ["2"] = new() { Type = "intoCrest" } } }
        }));
    }

    [Fact]
    public void RiskMovesGradeOneStepAndKeepsPhysicalLength()
    {
        Assert.Equal(["3_left", "long"], Calls(new()
        {
            Structured = new() { Items = {
                ["4"] = new() { Type = "corner", Direction = -1, Intensity = 140, ArcMeters = 120, RiskIntensity = 2 }
            } }
        }));
    }
}
