using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// An observable collection that can swap its whole content with a single Reset, so bound
/// views refresh (and re-sort) once instead of once per item.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IReadOnlyList<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
