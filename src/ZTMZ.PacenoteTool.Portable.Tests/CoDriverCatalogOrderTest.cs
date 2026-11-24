using System.Collections.ObjectModel;
using Xunit;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class CoDriverCatalogOrderTest
{
    [Fact]
    public void EveryPackLeadsOnceAndRefreshPreservesTheDailyOrder()
    {
        var packages = new ObservableCollection<string>(Enumerable.Range(1, 23).Select(i => $"id-{i}"));
        var leaders = new HashSet<string>();
        var start = new DateOnly(2026, 12, 20);
        for (int i = 0; i < packages.Count; i++)
        {
            var day = start.AddDays(i);
            CoDriverCatalogOrder.Apply(packages, id => id, day, uint.MaxValue);
            Assert.True(leaders.Add(packages[0]));
            var refreshed = new ObservableCollection<string>(packages.Reverse());
            CoDriverCatalogOrder.Apply(refreshed, id => id, day, uint.MaxValue);
            Assert.Equal(packages.ToArray(), refreshed.ToArray());
            CoDriverCatalogOrder.Apply(refreshed, id => id, day.AddDays(1), uint.MaxValue);
            Assert.Equal(packages.Skip(1).Append(packages[0]), refreshed);
        }
    }
}
