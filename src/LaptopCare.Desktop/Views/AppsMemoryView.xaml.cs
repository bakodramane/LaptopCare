using System.ComponentModel;
using System.Windows.Controls;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop.Views;

public partial class AppsMemoryView : UserControl
{
    private AppsMemoryViewModel? _viewModel;

    public AppsMemoryView()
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

        _viewModel = DataContext as AppsMemoryViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        UpdateColumnHeaders();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(AppsMemoryViewModel.T))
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
        InstalledNameColumn.Header = catalog.SoftwareColumnName;
        InstalledVersionColumn.Header = catalog.SoftwareColumnVersion;
        InstalledPublisherColumn.Header = catalog.SoftwareColumnPublisher;
        InstalledDateColumn.Header = catalog.SoftwareColumnInstalled;
        InstalledSizeColumn.Header = catalog.SoftwareColumnSize;
        InstalledScopeColumn.Header = catalog.SoftwareColumnScope;
        InstalledViewColumn.Header = catalog.SoftwareColumnView;
    }
}
