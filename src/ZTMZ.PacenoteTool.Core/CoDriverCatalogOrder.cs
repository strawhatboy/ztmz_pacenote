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
        var ordered = packages.OrderBy(packageId, StringComparer.Ordinal).ToArray();
        var first = (int)(((long)day.DayNumber + offset) % ordered.Length);
        for (var i = 0; i < ordered.Length; i++)
        {
            var next = ordered[(first + i) % ordered.Length];
            var from = packages.IndexOf(next);
            if (from != i) packages.Move(from, i);
        }
    }
}
