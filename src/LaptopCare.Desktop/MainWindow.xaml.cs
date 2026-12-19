using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ToggleFocusCommand = new RelayCommand(() => ToggleFocusBetweenNavigationAndContent());
        InputBindings.Add(new KeyBinding(ToggleFocusCommand, Key.F6, ModifierKeys.None));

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

    public ICommand ToggleFocusCommand { get; }

    private bool ToggleFocusBetweenNavigationAndContent()
    {
        if (NavList.IsKeyboardFocusWithin)
        {
            return FocusFirstContentControl();
        }

        if (NavList.SelectedItem is not null)
        {
            NavList.ScrollIntoView(NavList.SelectedItem);
        }

        return NavList.Focus();
    }

    private bool FocusFirstContentControl()
    {
        if (ContentScroller.Content is not DependencyObject content)
        {
            return false;
        }

        var target = FindFirstFocusableControl(content);
        return target is not null && target.Focus();
    }

    private static Control? FindFirstFocusableControl(DependencyObject parent)
    {
        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Control control &&
                control.Focusable &&
                control.IsTabStop &&
                control.IsVisible &&
                control.IsEnabled)
            {
                return control;
            }

            var nested = FindFirstFocusableControl(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            await viewModel.InitializeAsync();
            // Let queued layout, binding and render work complete before the opt-in
            // measurement readiness signal is raised for the usable Home dashboard.
            await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ContextIdle);
            (System.Windows.Application.Current as App)?.NotifyStartupReady();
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
