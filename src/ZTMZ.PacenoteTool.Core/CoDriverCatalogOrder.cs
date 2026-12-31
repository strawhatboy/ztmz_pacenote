using System;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ZTMZ.PacenoteTool.Core;

public static class CoDriverCatalogOrder
{
    // Use the same local offset in WPF and Avalonia across restarts.
    private static readonly uint ProfileOffset = BinaryPrimitives.ReadUInt32LittleEndian(
        SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName + "\n" + Environment.UserName)));

    public static void Apply<T>(ObservableCollection<T> packages, Func<T, string> packageId) =>
        Apply(packages, packageId, DateOnly.FromDateTime(DateTime.Today), ProfileOffset);

    internal static void Apply<T>(ObservableCollection<T> packages, Func<T, string> packageId, DateOnly day, uint offset)
    {
        if (packages.Count < 2) return;
        // Local copies of one pack share its turn at the top. Keep their relative order.
        var ordered = packages.GroupBy(packageId, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        if (ordered.Length < 2) return;

        // Retain the fair daily rotation for first place, then shuffle all remaining packs.
        // A fixed daily seed keeps refreshes and restarts consistent across both clients.
        var first = (int)(((long)day.DayNumber + offset) % ordered.Length);
        (ordered[0], ordered[first]) = (ordered[first], ordered[0]);
        new Random(unchecked((int)offset) ^ day.DayNumber).Shuffle(ordered.AsSpan(1));

        var index = 0;
        foreach (var next in ordered.SelectMany(group => group))
        {
            var from = packages.IndexOf(next);
            if (from != index) packages.Move(from, index);
            index++;
        }
    }
}
