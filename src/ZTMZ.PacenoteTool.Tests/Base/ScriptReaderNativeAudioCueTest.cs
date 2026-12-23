using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Tests.Base;

public sealed class ScriptReaderNativeAudioCueTest
{
    [Fact]
    public void DynamicRecordPreservesOneCueAcrossMultipleMappedTokens()
    {
        var cue = CreateCue(5);

        var record = PacenoteRecord.FromCrewChiefPacenoteRecord(new DynamicPacenoteRecord
        {
            Distance = 100,
            Pacenote = "corner_6_left,detail_plus",
            Modifier = "none",
            SourceAudioCue = cue
        });

        Assert.Equal(2, record.Pacenotes.Count);
        var span = Assert.Single(record.SourceAudioCueSpans);
        Assert.Equal(0, span.PacenoteStartIndex);
        Assert.Equal(2, span.PacenoteCount);
        Assert.Same(cue, span.Cue);
    }

    [Theory]
    [InlineData(10, "detail_into")]
    [InlineData(15, "detail_and")]
    [InlineData(30, "30")]
    [InlineData(350, "350")]
    [InlineData(550, "500")]
    [InlineData(551, "600")]
    public void DynamicGapKeepsShortLinksAndUsesNearestLongDistance(int gap, string expected)
    {
        var reader = ScriptReader.ReadFromDynamicPacenoteRecords(
        [
            new() { Distance = 100, Pacenote = "distance_call" },
            new() { Distance = 100 + gap, Pacenote = "crest" }
        ]);
        var notes = reader.PacenoteRecords.SelectMany(row => row.Pacenotes).ToArray();
        Assert.Equal([expected, "crest"], notes.Select(note => note.Note));
        Assert.Empty(notes.Last().Modifiers);
    }

    [Theory]
    [InlineData("keep_left", "3_right", 10, "keep_left 3_right")]
    [InlineData("from_right", "3_left", 10, "from_right 3_left")]
    [InlineData("3_left", "4_right", 0, "3_left 4_right")]
    [InlineData("left_acute", "3_right", 20, "left_acute detail_and 3_right")]
    [InlineData("3_left,plus", "4_right", 10, "3_left plus detail_into 4_right")]
    public void DynamicLinksDistinguishCornerSequencesFromLineInstructions(string first, string second, int gap, string expected)
    {
        var reader = ScriptReader.ReadFromDynamicPacenoteRecords(
        [
            new() { Distance = 100, Pacenote = first },
            new() { Distance = 100 + gap, Pacenote = second }
        ]);
        Assert.Equal(expected.Split(' '), reader.PacenoteRecords.SelectMany(row => row.Pacenotes).Select(note => note.Note));
    }

    [Fact]
    public void ExplicitLinkDoesNotTriggerASecondGeneratedLink()
    {
        var reader = ScriptReader.ReadFromDynamicPacenoteRecords(
        [
            new() { Distance = 100, Pacenote = "3_left" },
            new() { Distance = 105, Pacenote = "and" },
            new() { Distance = 110, Pacenote = "4_right" }
        ]);
        Assert.Equal(["3_left", "and", "4_right"], reader.PacenoteRecords.SelectMany(row => row.Pacenotes).Select(note => note.Note));
    }

    [Fact]
    public void SameDistanceMergeOffsetsEachSourceCueSpan()
    {
        var firstCue = CreateCue(5);
        var secondCue = CreateCue(6);
        var reader = ScriptReader.ReadFromDynamicPacenoteRecords(
        [
            new DynamicPacenoteRecord
            {
                Distance = 100,
                Pacenote = "corner_6_left,detail_plus",
                Modifier = "none",
                SourceAudioCue = firstCue
            },
            new DynamicPacenoteRecord
            {
                Distance = 100,
                Pacenote = "corner_6_right",
                Modifier = "none",
                SourceAudioCue = secondCue
            }
        ]);

        var merged = Assert.Single(reader.PacenoteRecords);
        Assert.Equal(3, merged.Pacenotes.Count);
        Assert.Collection(
            merged.SourceAudioCueSpans,
            span =>
            {
                Assert.Equal(0, span.PacenoteStartIndex);
                Assert.Equal(2, span.PacenoteCount);
                Assert.Same(firstCue, span.Cue);
            },
            span =>
            {
                Assert.Equal(2, span.PacenoteStartIndex);
                Assert.Equal(1, span.PacenoteCount);
                Assert.Same(secondCue, span.Cue);
            });
    }

    private static GamePacenoteAudioCue CreateCue(int pacenoteType) => new()
    {
        ProviderId = "test",
        PacenoteType = pacenoteType
    };
}
