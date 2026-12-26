using System.Linq;
using Xunit;
using ZTMZ.PacenoteTool.Base;

public sealed class ScriptModifierTests
{
    private const string Group = @"care\caution\5_left/dont_cut/tightens_to_2";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectiveAppliesToEntireScriptAndPlaybackKeepsSpokenOrder(bool header)
    {
        const string line = "125.5:" + Group + @",80 > a\b/c # check \ /";
        var lines = header ? new[] { ScriptReader.ModifierDirective, line } : new[] { line, ScriptReader.ModifierDirective };
        var script = ScriptReader.ReadFromLines(lines);
        var record = Assert.Single(script.PacenoteRecords, r => r.Distance.HasValue);
        Assert.Equal(125.5f, record.Distance);
        Assert.Equal(@" a\b/c ", record.RawText);
        Assert.Equal(@"# check \ /", record.Comment);
        var snapshot = PacenotePlaybackSnapshot.FromRecord(record, "script");
        Assert.Equal(new[] { "care", "caution", "5_left", "80" }, snapshot.Tokens.Select(t => t.Token));
        Assert.Equal(new[] { "dont_cut", "tightens_to_2" }, snapshot.Tokens[2].Modifiers);
        Assert.Contains(Group, record.ToString());
        var saved = ScriptReader.ReadFromString(script.ToString());
        var reloaded = Assert.Single(saved.PacenoteRecords, r => r.Distance.HasValue);
        Assert.Equal(record.Pacenotes.Select(n => n.ToString()), reloaded.Pacenotes.Select(n => n.ToString()));
        Assert.Contains(@"a\b/c", reloaded.RawText);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" # ztmz:modifiers=1")]
    [InlineData(" > # ztmz:modifiers=1")]
    [InlineData("\n# ztmz:modifiers=2")]
    public void ExistingScriptsNeverOptInFromInlineCommentsOrOtherVersions(string tail)
    {
        var script = ScriptReader.ReadFromString(@"120,caution\5_left/dont_cut/80" + tail);
        var record = Assert.Single(script.PacenoteRecords, r => r.Distance.HasValue);
        var call = Assert.Single(record.Pacenotes);
        Assert.Equal(@"caution\5_left", call.Note);
        Assert.Equal(new[] { "dont_cut", "80" }, call.Modifiers);
    }
}
