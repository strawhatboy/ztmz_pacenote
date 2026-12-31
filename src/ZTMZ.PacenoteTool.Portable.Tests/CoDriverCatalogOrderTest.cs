using System.Collections.ObjectModel;
using Xunit;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class CoDriverCatalogOrderTest
{
    [Fact]
    public void EveryPackLeadsOnceAndTheRestShuffleDailyButStayPutOnRefresh()
    {
        var ids = Enumerable.Range(1, 23).Select(i => $"id-{i}").ToArray();
        var packages = new ObservableCollection<string>(ids);
        var leaders = new HashSet<string>();
        var start = new DateOnly(2026, 12, 20);
        for (int i = 0; i < packages.Count; i++)
        {
            var day = start.AddDays(i);
            CoDriverCatalogOrder.Apply(packages, id => id, day, uint.MaxValue);
            Assert.True(leaders.Add(packages[0]));
            Assert.Equal(ids.Order(), packages.Order());
            var refreshed = new ObservableCollection<string>(packages.Reverse());
            CoDriverCatalogOrder.Apply(refreshed, id => id, day, uint.MaxValue);
            Assert.Equal(packages.ToArray(), refreshed.ToArray());
            CoDriverCatalogOrder.Apply(refreshed, id => id, day.AddDays(1), uint.MaxValue);
            Assert.NotEqual(packages.Skip(1).Append(packages[0]).ToArray(), refreshed.ToArray());
        }
    }

    [Fact]
    public void MultipleCopiesOfAPackShareOneTurnAndKeepTheirCardsOnRefresh()
    {
        var cards = new ObservableCollection<(string Id, string Path)>
        {
            ("a", "first"), ("b", "second"), ("A", "third"), ("c", "fourth")
        };
        var leaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 3; i++)
        {
            var day = new DateOnly(2026, 12, 30).AddDays(i);
            CoDriverCatalogOrder.Apply(cards, card => card.Id, day, 0);
            Assert.True(leaders.Add(cards[0].Id));
            Assert.Equal(["first", "third"], cards.Where(card => card.Id is "a" or "A").Select(card => card.Path));
            var before = cards.ToArray();
            CoDriverCatalogOrder.Apply(cards, card => card.Id, day, 0);
            Assert.Equal(before, cards.ToArray());
        }
    }
}
