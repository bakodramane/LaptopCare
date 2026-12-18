using System.Windows;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Keep the initial window inside the usable desktop area, including high-DPI
        // displays where the work area is smaller than the default size in DIPs.
        var workArea = SystemParameters.WorkArea;
        if (Width > workArea.Width)
        {
            Width = workArea.Width;
        }

        if (Height > workArea.Height)
        {
            Height = workArea.Height;
        }

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Loaded -= OnLoaded;
        Closed -= OnClosed;
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.Dispose();
        }
    }
}
