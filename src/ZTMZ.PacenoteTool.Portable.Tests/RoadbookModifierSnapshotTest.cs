using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WebDashboard;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class RoadbookModifierSnapshotTest
{
    private static PacenotePlaybackSnapshot GroupedCall(string line, string source = "script")
    {
        var reader = ScriptReader.ReadFromLines([line, ScriptReader.ModifierDirective]);
        var record = Assert.Single(reader.PacenoteRecords, r => r.Distance.HasValue);
        return PacenotePlaybackSnapshot.FromRecord(record, source);
    }

    [Fact]
    public void DashboardWireCarriesGroupingForCurrentAndRecentScriptCallsOnly()
    {
        var context = new GameContext();
        var legacy = PacenotePlaybackSnapshot.FromRecord(PacenoteRecord.GetFromLine("1,crest/30"), "script");
        var live = GroupedCall(@"2,care\5_left/long", "live");
        Assert.False(legacy.GroupedModifiers);
        Assert.False(live.GroupedModifiers);
        Assert.All(live.Tokens, t => Assert.False(t.IsPrefix));
        context.CurrentPacenote = legacy;
        context.CurrentPacenote = live;
        context.CurrentPacenote = GroupedCall("3,5_left/long");
        context.CurrentPacenote = GroupedCall(@"4,care\slow\5_left/long/dont_cut,80");

        // Both browser and native Lua clients receive this source-generated payload.
        var wire = JsonSerializer.SerializeToElement(new DashboardMessage
        {
            ["CurrentPacenote"] = context.CurrentPacenote,
            ["RecentPacenotes"] = context.RecentPacenotes
        }, DashboardJsonContext.Default.DashboardMessage);
        var recent = wire.GetProperty("RecentPacenotes");
        for (int i = 0; i < 2; i++)
        {
            Assert.False(recent[i].TryGetProperty("GroupedModifiers", out _));
            Assert.False(recent[i].GetProperty("Tokens")[0].TryGetProperty("IsPrefix", out _));
        }
        Assert.True(recent[2].GetProperty("GroupedModifiers").GetBoolean());
        foreach (var snapshot in new[] { recent[3], wire.GetProperty("CurrentPacenote") })
        {
            Assert.True(snapshot.GetProperty("GroupedModifiers").GetBoolean());
            var tokens = snapshot.GetProperty("Tokens");
            Assert.True(tokens[0].GetProperty("IsPrefix").GetBoolean());
            Assert.True(tokens[1].GetProperty("IsPrefix").GetBoolean());
            Assert.False(tokens[2].TryGetProperty("IsPrefix", out _));
            Assert.Equal("5_left", tokens[2].GetProperty("Token").GetString());
            Assert.Equal("dont_cut", tokens[2].GetProperty("Modifiers")[1].GetString());
        }
    }

    [Fact]
    public void FilteringConnectorsOnlyUngroupsBadgesWhoseOwnerWasRemoved()
    {
        var call = GroupedCall(@"1,care\slow\into/long/dont_cut,brake\and\5_left/onto/short,80");
        var context = new GameContext();
        context.DispatchPacenote(call, true, new Dictionary<string, int>
        {
            ["into"] = Constants.PACENOTE_INTO,
            ["onto"] = Constants.PACENOTE_ONTO,
            ["and"] = Constants.PACENOTE_AND
        });
        var filtered = Assert.Single(context.RecentPacenotes);
        Assert.Equal(call.DispatchId, filtered.DispatchId);
        Assert.True(filtered.GroupedModifiers);
        Assert.Equal(new[] { "care", "slow", "long", "dont_cut", "brake", "5_left", "80" },
            filtered.Tokens.Select(t => t.Token));
        Assert.Equal("brake", Assert.Single(filtered.Tokens, t => t.IsPrefix).Token);
        Assert.Equal("short", Assert.Single(filtered.Tokens[5].Modifiers));
        Assert.All(filtered.Tokens.Take(4), t => Assert.Empty(t.Modifiers));

        // The editor still sees the original calls in playback order.
        Assert.True(call.Tokens[0].IsPrefix);
        Assert.Equal("into", call.Tokens[2].Token);
        Assert.Equal(new[] { "onto", "short" }, call.Tokens[5].Modifiers);
    }
}
