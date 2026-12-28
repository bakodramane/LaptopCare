using System.Collections;
using System.ComponentModel;
using System.Globalization;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop.Views;

/// <summary>
/// Typed replacement for the reflection-based SortDescriptions comparer. The order is the
/// same; rows that compare equal keep their scan order so the result is deterministic.
/// </summary>
internal sealed class FileResultRowComparer : IComparer
{
    private readonly Comparison<FileResultRow>[] _columns;

    public FileResultRowComparer(CultureInfo culture, IEnumerable<(string Member, ListSortDirection Direction)> columns)
    {
        var text = culture.CompareInfo;
        _columns = columns.Select(column =>
        {
            Comparison<FileResultRow> ascending = column.Member switch
            {
                nameof(FileResultRow.Name) => (a, b) => SortKey.Compare(a.NameSortKey(text), b.NameSortKey(text)),
                nameof(FileResultRow.RelativeFolder) => (a, b) => SortKey.Compare(a.FolderSortKey(text), b.FolderSortKey(text)),
                nameof(FileResultRow.ExtensionKey) => (a, b) => SortKey.Compare(a.ExtensionSortKey(text), b.ExtensionSortKey(text)),
                nameof(FileResultRow.LogicalBytes) => (a, b) => a.LogicalBytes.CompareTo(b.LogicalBytes),
                nameof(FileResultRow.AllocatedSortValue) => (a, b) => a.AllocatedSortValue.CompareTo(b.AllocatedSortValue),
                nameof(FileResultRow.ModifiedSortValue) => (a, b) => a.ModifiedSortValue.CompareTo(b.ModifiedSortValue),
                _ => throw new ArgumentException($"Unknown sort member '{column.Member}'.", nameof(columns)),
            };
            return column.Direction == ListSortDirection.Ascending ? ascending : (a, b) => ascending(b, a);
        }).ToArray();
    }

    public int Compare(object? x, object? y)
    {
        var first = (FileResultRow)x!;
        var second = (FileResultRow)y!;
        foreach (var column in _columns)
        {
            var result = column(first, second);
            if (result != 0)
            {
                return result;
            }
        }

        return first.ScanIndex.CompareTo(second.ScanIndex);
    }
}
