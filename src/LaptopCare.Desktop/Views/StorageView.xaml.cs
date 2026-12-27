using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop.Views;

public partial class StorageView : UserControl
{
    private StorageViewModel? _viewModel;

    public StorageView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as StorageViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        UpdateColumnHeaders();
    }

    private void OnFilterSummaryUpdated(object sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (sender is TextBlock { IsVisible: true } summary &&
            AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(summary)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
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
