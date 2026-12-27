using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.Desktop;

public partial class MainWindow : Window
{
    private MainViewModel? _attachedViewModel;
    private bool _initialFocusApplied;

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
        Activated += OnActivated;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += OnClosed;
        DataContextChanged += OnDataContextChanged;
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

    private void FocusInitialNavigation()
    {
        if (_initialFocusApplied)
        {
            return;
        }

        NavList.Focus();
        if (Keyboard.Focus(NavList) is not null)
        {
            _initialFocusApplied = true;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        FocusInitialNavigation();
        if (DataContext is MainViewModel viewModel)
        {
            await viewModel.InitializeAsync();
            if (!IsLoaded || Dispatcher.HasShutdownStarted)
            {
                return;
            }

            // Let queued layout, binding and render work complete before the opt-in
            // measurement readiness signal is raised for the usable Home dashboard.
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (IsLoaded && ReferenceEquals(_attachedViewModel, viewModel))
                {
                    (System.Windows.Application.Current as App)?.NotifyStartupReady();
                }
            }));
        }
    }

    private void OnActivated(object? sender, EventArgs e) => FocusInitialNavigation();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // The focused ListBox handles Page Up/Down for its own selection before the
        // window InputBindings run. Handle the Ctrl+Page shortcuts in the preview phase
        // so they work from the navigation rail and from every page control.
        if (Keyboard.Modifiers != ModifierKeys.Control ||
            e.Key is not (Key.PageUp or Key.PageDown) ||
            DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var command = e.Key == Key.PageDown ? viewModel.NextPageCommand : viewModel.PreviousPageCommand;
        if (!command.CanExecute(null))
        {
            return;
        }

        command.Execute(null);
        e.Handled = true;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_attachedViewModel is not null)
        {
            _attachedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _attachedViewModel = e.NewValue as MainViewModel;
        if (_attachedViewModel is not null)
        {
            _attachedViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(MainViewModel.SelectedPage), StringComparison.Ordinal))
        {
            return;
        }

        // A keyboard page change replaces the focused page content. Move focus to the
        // new page's first enabled control instead of leaving focus on the removed element.
        // A page change from the navigation rail keeps focus in the rail.
        if (!ContentScroller.IsKeyboardFocusWithin)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            new Action(() =>
            {
                if (IsLoaded)
                {
                    FocusFirstContentControl();
                }
            }));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Loaded -= OnLoaded;
        Activated -= OnActivated;
        PreviewKeyDown -= OnPreviewKeyDown;
        Closed -= OnClosed;
        DataContextChanged -= OnDataContextChanged;
        if (_attachedViewModel is not null)
        {
            _attachedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _attachedViewModel = null;
        }

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.Dispose();
        }
    }
}
