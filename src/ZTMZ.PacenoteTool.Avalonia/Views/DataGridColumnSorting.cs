using Avalonia.Controls;

namespace ZTMZ.PacenoteTool.Avalonia.Views;

internal static class DataGridColumnSorting
{
    public static void SetSortKey<TRow, TKey>(this DataGridColumn column, Func<TRow, TKey> key) where TRow : class
    {
        var comparer = Comparer<TKey>.Default;
        column.CustomSortComparer = Comparer<TRow>.Create((left, right) =>
            comparer.Compare(key(left!), key(right!)));
        // The default CanUserSort getter inspects the row type through reflection.
        column.CanUserSort = true;
    }
}
