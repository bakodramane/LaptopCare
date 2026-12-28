using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop.Views;

public partial class StorageView : UserControl
{
    private StorageViewModel? _viewModel;

    // Sorted result columns, primary first.
    private readonly List<DataGridColumn> _sortColumns = [];

    public StorageView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            // Leaving the page: the boxes are still bound here, so keep what was typed.
            OnPendingInputRequested(this, EventArgs.Empty);
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.PendingInputRequested -= OnPendingInputRequested;
        }

        _viewModel = DataContext as StorageViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.PendingInputRequested += OnPendingInputRequested;

            // The collection view outlives this control. DataGrid drops the default sort when a
            // new grid attaches, so drop the custom one too: it would have no header arrow.
            if (CollectionViewSource.GetDefaultView(_viewModel.FileRows) is ListCollectionView { CustomSort: not null } view)
            {
                view.CustomSort = null;
            }
        }

        UpdateColumnHeaders();
    }

    // The filter boxes delay their updates so that a burst of typing filters once. WPF does
    // not deliver a delayed value when focus leaves, so do that here and on request.
    private void OnFilterLostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) =>
        Deliver((TextBox)sender);

    private void OnPendingInputRequested(object? sender, EventArgs e)
    {
        Deliver(FilterMinBox);
        Deliver(FilterMaxBox);
        Deliver(FilterExtensionsBox);
    }

    private static void Deliver(TextBox box)
    {
        if (box.GetBindingExpression(TextBox.TextProperty) is { IsDirty: true } binding)
        {
            binding.UpdateSource();
        }
    }

    private void OnFilterSummaryUpdated(object sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (sender is TextBlock { IsVisible: true } summary &&
            AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(summary)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    // Same column behaviour as DataGrid's default sort, but with a typed comparer: the
    // default reads values by reflection, which is too slow for large results.
    private void OnResultsSorting(object sender, DataGridSortingEventArgs e)
    {
        if (CollectionViewSource.GetDefaultView(ResultsGrid.ItemsSource) is not ListCollectionView view)
        {
            return;
        }

        e.Handled = true;
        var column = e.Column;
        var direction = column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;
        _sortColumns.RemoveAll(sorted => sorted.SortDirection is null);
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            foreach (var sorted in _sortColumns.Where(sorted => sorted != column))
            {
                sorted.SortDirection = null;
            }

            _sortColumns.Clear();
        }

        if (!_sortColumns.Contains(column))
        {
            _sortColumns.Add(column);
        }

        view.CustomSort = new FileResultRowComparer(
            view.Culture,
            _sortColumns.Select(sorted => (sorted.SortMemberPath, sorted == column ? direction : sorted.SortDirection!.Value)));
        column.SortDirection = direction;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(StorageViewModel.T))
        {
            UpdateColumnHeaders();
        }
    }

    private void UpdateColumnHeaders()
    {
        if (_viewModel is null)
        {
            return;
        }

        var catalog = _viewModel.T;
        NameColumn.Header = catalog.FolderColumnName;
        FolderColumn.Header = catalog.FolderColumnFolder;
        ExtensionColumn.Header = catalog.FolderColumnExtension;
        LogicalColumn.Header = catalog.FolderColumnLogical;
        AllocatedColumn.Header = catalog.FolderColumnAllocated;
        ModifiedColumn.Header = catalog.FolderColumnModified;
        DuplicateProposalColumn.Header = catalog.FolderDuplicatePlanColumnPropose;
        DuplicateGroupColumn.Header = catalog.FolderDuplicateColumnGroup;
        DuplicatePathColumn.Header = catalog.FolderDuplicateColumnPath;
        DuplicateSizeColumn.Header = catalog.FolderDuplicateColumnSize;
        DuplicateStatusColumn.Header = catalog.FolderDuplicateColumnStatus;
    }
}
