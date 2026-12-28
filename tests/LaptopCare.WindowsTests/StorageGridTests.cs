using System.Collections.Specialized;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Services;
using LaptopCare.Desktop;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.Desktop.Views;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

[Collection(nameof(WpfUiTestHost))]
public sealed class StorageGridTests
{
    private static readonly string[] SortMembers =
        ["Name", "RelativeFolder", "ExtensionKey", "LogicalBytes", "AllocatedSortValue", "ModifiedSortValue"];

    [Fact]
    public void LargeResult_IsVirtualised_KeepsVisibleSelectionAndFocus() => WithView(3000, (fixture, view, grid) =>
    {
        var storage = fixture.Storage;
        Assert.Equal(3000, grid.Items.Count);
        Assert.InRange(Descendants<DataGridRow>(grid).Count(), 1, 99);

        var box = Descendants<TextBox>(view).Single(item => AutomationProperties.GetName(item) == storage.T.FolderFilterExtensions);
        var selected = storage.FileRows.First(row => row.ExtensionKey == ".bin");
        grid.SelectedItem = selected;
        Assert.Same(selected, storage.SelectedFile);
        Assert.True(box.Focus());

        box.Text = "bin";
        WaitUntil(() => storage.FilterExtensions == "bin");
        Assert.True(box.IsKeyboardFocused);
        Assert.Same(selected, storage.SelectedFile);
        Assert.Same(selected, grid.SelectedItem);
        Assert.True(storage.ShowInExplorerCommand.CanExecute(null));
        Assert.InRange(Descendants<DataGridRow>(grid).Count(), 1, 99);

        box.Text = "txt";
        WaitUntil(() => storage.FilterExtensions == "txt");
        Assert.True(box.IsKeyboardFocused);
        Assert.Null(storage.SelectedFile);
        Assert.Null(grid.SelectedItem);
        Assert.False(storage.ShowInExplorerCommand.CanExecute(null));
        box.Text = "";
        WaitUntil(() => storage.FilterExtensions == "");
        Assert.Null(storage.SelectedFile);
    });

    [Fact]
    public void EachColumn_SortsLikeTheDefaultSortInBothDirections() => WithView(600, (fixture, _, grid) =>
    {
        foreach (var member in SortMembers)
        {
            Click(grid, member);
            AssertSorted(fixture.Storage, grid, (member, ListSortDirection.Ascending));
            Click(grid, member);
            AssertSorted(fixture.Storage, grid, (member, ListSortDirection.Descending));
        }
    });

    [Fact]
    public void Sort_SurvivesFilterLanguageClearAndRescan_AndShiftAddsColumns() => WithView(600, (fixture, _, grid) =>
    {
        var storage = fixture.Storage;
        Click(grid, "ExtensionKey");
        Click(grid, "LogicalBytes", shift: true);
        Click(grid, "LogicalBytes", shift: true);
        (string, ListSortDirection)[] sort =
            [("ExtensionKey", ListSortDirection.Ascending), ("LogicalBytes", ListSortDirection.Descending)];
        AssertSorted(storage, grid, sort);

        // Toggling the primary column with Shift keeps its priority.
        Click(grid, "ExtensionKey", shift: true);
        sort[0] = ("ExtensionKey", ListSortDirection.Descending);
        AssertSorted(storage, grid, sort);

        storage.FilterMinMiB = "3";
        Pump();
        AssertSorted(storage, grid, sort);
        fixture.Localization.SetLanguagePreference("fr");
        Pump();
        AssertSorted(storage, grid, sort);
        storage.ClearFiltersCommand.Execute(null);
        Pump();
        AssertSorted(storage, grid, sort);
        Wait(storage.StartScanAsync());
        Assert.Equal(600, grid.Items.Count);
        AssertSorted(storage, grid, sort);

        // A plain click replaces the multiple column sort.
        Click(grid, "Name");
        AssertSorted(storage, grid, ("Name", ListSortDirection.Ascending));
    });

    [Fact]
    public void TypingBurst_PublishesFarFewerTimesThanEdits_AndEndsWithTheLastText() => WithView(600, (fixture, view, _) =>
    {
        var storage = fixture.Storage;
        var box = (TextBox)view.FindName("FilterExtensionsBox");
        var expected = storage.FileRows.Where(row => row.ExtensionKey == ".txt").Select(row => row.FullPath).ToArray();
        Assert.NotEmpty(expected);
        var resets = CountChanges(storage);
        string[] typed = ["l", "lo", "log", "log,", "log,t", "log,tx", "log,txt", "log,tx", "log,t", "log,", "log", "lo", "l", "", "t", "tx", "txt"];
        Assert.True(box.Focus());
        foreach (var text in typed)
        {
            box.Text = text;
            Pump();
        }

        WaitUntil(() => storage.FilterExtensions == "txt");
        Settle();
        Assert.InRange(resets(), 1, typed.Length / 3);
        Assert.Equal(expected, storage.FileRows.Select(row => row.FullPath));
    });

    [Fact]
    public void PendingText_IsDeliveredWhenFocusLeaves_AndBeforeShowingInExplorer() => WithView(60, (fixture, view, grid) =>
    {
        var storage = fixture.Storage;
        var box = (TextBox)view.FindName("FilterExtensionsBox");
        Assert.True(box.Focus());
        box.Text = "bin";
        Assert.Equal("", storage.FilterExtensions);
        Assert.True(((TextBox)view.FindName("FilterMinBox")).Focus());
        Assert.Equal("bin", storage.FilterExtensions);
        Assert.All(storage.FileRows, row => Assert.Equal(".bin", row.ExtensionKey));

        grid.SelectedItem = storage.FileRows[0];
        Assert.True(box.Focus());
        box.Text = "txt";
        Wait(storage.ShowInExplorerAsync());
        Assert.Equal("txt", storage.FilterExtensions);
        Assert.Empty(fixture.Presenter.Calls);
    });

    [Fact]
    public void ClearFilters_DiscardsPendingText_WhenItsValueWasAlreadyEmpty() => WithView(60, (fixture, view, _) =>
    {
        var storage = fixture.Storage;
        var box = (TextBox)view.FindName("FilterExtensionsBox");
        var resets = CountChanges(storage);
        Assert.True(box.Focus());
        box.Text = "bin";
        storage.ClearFiltersCommand.Execute(null);
        Assert.Equal("", box.Text);
        Settle();
        Assert.True(box.IsKeyboardFocused);
        Assert.Equal("", box.Text);
        Assert.Equal("", storage.FilterExtensions);
        Assert.Equal(60, storage.FileRows.Count);
        Assert.Equal(1, resets());
    });

    [Fact]
    public void PendingText_SurvivesLanguageSwitchRescanAndNewFolder() => WithView(60, (fixture, view, _) =>
    {
        var storage = fixture.Storage;
        var box = (TextBox)view.FindName("FilterExtensionsBox");
        Assert.True(box.Focus());

        void AssertApplied(string text)
        {
            Assert.Equal(text, box.Text);
            Assert.Equal(text, storage.FilterExtensions);
            Assert.All(storage.FileRows, row => Assert.Equal("." + text, row.ExtensionKey));
        }

        box.Text = "bin";
        fixture.Localization.SetLanguagePreference("fr");
        AssertApplied("bin");
        Assert.NotEmpty(storage.FileRows);

        box.Text = "txt";
        Wait(storage.StartScanAsync());
        AssertApplied("txt");
        Assert.NotEmpty(storage.FileRows);

        box.Text = "log";
        fixture.Picker.NextFolder = StorageRowsFixture.OtherRoot;
        Wait(storage.PickFolderAsync());
        AssertApplied("log");
        Assert.Empty(storage.FileRows);
        Wait(storage.StartScanAsync());
        AssertApplied("log");
        Assert.Empty(storage.FileRows);
    });

    [Fact]
    public void PendingText_PublishesNothingAfterDisposal() => WithView(60, (fixture, view, _) =>
    {
        var storage = fixture.Storage;
        var box = (TextBox)view.FindName("FilterExtensionsBox");
        var resets = CountChanges(storage);
        Assert.True(box.Focus());
        box.Text = "bin";
        storage.Dispose();
        WaitUntil(() => storage.FilterExtensions == "bin");
        Settle();
        Assert.Equal(0, resets());
        Assert.Equal(60, storage.FileRows.Count);
    });

    [Fact]
    public void NavigatingAwayAndBack_LeavesResultsUnsortedWithoutArrows_AndFilterTextConsistent() =>
        WpfUiTestHost.Run(
            () =>
            {
                using var fixture = new StorageRowsFixture(60);
                var clock = new FakeClock();
                var activity = new InMemoryActivityStore();
                var memory = new FakeMemoryInfoProvider();
                var scan = new StorageAnalysisService(fixture.Files, clock);
                using var main = new MainViewModel(
                    fixture.Localization,
                    new InMemorySettingsStore(),
                    activity,
                    new DashboardService(clock, new FakeDriveInfoProvider(), memory),
                    new MaintenanceActionService(new FakePlatformLauncher(), activity, clock),
                    memory,
                    new FakeProcessUsageProvider(),
                    new InstalledSoftwareService(new FakeInstalledSoftwareReader(), clock),
                    new FolderScopeService(fixture.Files),
                    scan,
                    new DuplicateDiscoveryService(fixture.Files, scan, fixture.Files, new FakeFileHashProvider(), clock),
                    new DuplicateProposalRevalidationService(fixture.Files, scan, fixture.Files, clock),
                    fixture.Picker,
                    fixture.Presenter,
                    new FakeClipboard(),
                    new FakeDiagnosticReportSaveBoundary(),
                    clock);
                var window = new MainWindow { DataContext = main };
                try
                {
                    window.Show();
                    var storage = main.Storage;
                    main.SelectedPage = storage;
                    Pump();
                    Wait(storage.PickFolderAsync());
                    Wait(storage.StartScanAsync());
                    DataGrid Grid() => Descendants<DataGrid>(window).Single(item => item.Name == "ResultsGrid");
                    string[] Shown() => Grid().Items.Cast<FileResultRow>().Select(row => row.FullPath).ToArray();
                    void LeaveAndReturn()
                    {
                        var before = Grid();
                        main.SelectedPage = main.Home;
                        Pump();
                        main.SelectedPage = storage;
                        Pump();
                        Assert.NotSame(before, Grid());
                    }

                    var scanOrder = Shown();
                    Grid().BringIntoView();
                    Pump();
                    Click(Grid(), "Name");
                    Click(Grid(), "Name");
                    Assert.NotEqual(scanOrder, Shown());
                    LeaveAndReturn();
                    Assert.Equal(scanOrder, Shown());
                    Assert.All(Grid().Columns, column => Assert.Null(column.SortDirection));
                    Grid().BringIntoView();
                    Pump();
                    Click(Grid(), "LogicalBytes", shift: true);
                    AssertSorted(storage, Grid(), ("LogicalBytes", ListSortDirection.Ascending));

                    // Text still delayed when the page changes is either applied or discarded, never half.
                    var box = Descendants<TextBox>(window).Single(item => item.Name == "FilterExtensionsBox");
                    Assert.True(box.Focus());
                    box.Text = "bin";
                    LeaveAndReturn();
                    Settle();
                    box = Descendants<TextBox>(window).Single(item => item.Name == "FilterExtensionsBox");
                    Assert.Equal("bin", box.Text);
                    Assert.Equal("bin", storage.FilterExtensions);
                    Assert.All(storage.FileRows, row => Assert.Equal(".bin", row.ExtensionKey));
                }
                finally
                {
                    window.Close();
                }
            },
            TimeSpan.FromSeconds(90));

    private static Func<int> CountChanges(StorageViewModel storage)
    {
        var changes = 0;
        ((INotifyCollectionChanged)storage.FileRows).CollectionChanged += (_, _) => changes++;
        return () => changes;
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The delayed filter text was not delivered.");
            Thread.Sleep(5);
            Pump();
        }

        Pump();
    }

    // Outlasts any delayed binding update, so that an unwanted late one would be seen.
    private static void Settle()
    {
        var until = DateTime.UtcNow.AddMilliseconds(600);
        WaitUntil(() => DateTime.UtcNow >= until);
    }

    private static void AssertSorted(StorageViewModel storage, DataGrid grid, params (string Member, ListSortDirection Direction)[] sort)
    {
        foreach (var column in grid.Columns)
        {
            var expectedDirection = sort.Where(item => item.Member == column.SortMemberPath)
                .Select(item => (ListSortDirection?)item.Direction).SingleOrDefault();
            Assert.Equal(expectedDirection, column.SortDirection);
        }

        // WPF's own SortDescriptions order over the same rows is the reference.
        var reference = new ListCollectionView(storage.FileRows.ToList())
        {
            Culture = CollectionViewSource.GetDefaultView(grid.ItemsSource).Culture,
        };
        foreach (var (member, direction) in sort)
        {
            reference.SortDescriptions.Add(new SortDescription(member, direction));
        }

        var actual = grid.Items.Cast<FileResultRow>().ToArray();
        object Key(FileResultRow row) => string.Join('\u0001', sort.Select(item =>
            typeof(FileResultRow).GetProperty(item.Member)!.GetValue(row)));
        Assert.Equal(reference.Cast<FileResultRow>().Select(Key), actual.Select(Key));

        // Ties keep scan order.
        for (var i = 1; i < actual.Length; i++)
        {
            if (Key(actual[i - 1]).Equals(Key(actual[i])))
            {
                Assert.True(actual[i - 1].ScanIndex < actual[i].ScanIndex);
            }
        }
    }

    private static void Click(DataGrid grid, string member, bool shift = false)
    {
        var header = Descendants<DataGridColumnHeader>(grid).First(item => item.Column?.SortMemberPath == member);
        var click = typeof(DataGridColumnHeader).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var keys = new byte[256];
        Assert.True(GetKeyboardState(keys));
        var previous = keys[0x10];
        var previousLeft = keys[0xA0];
        keys[0x10] = keys[0xA0] = shift ? (byte)0x80 : (byte)0;
        Assert.True(SetKeyboardState(keys));
        try
        {
            Assert.Equal(shift, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            click.Invoke(header, null);
        }
        finally
        {
            keys[0x10] = previous;
            keys[0xA0] = previousLeft;
            SetKeyboardState(keys);
        }

        Pump();
    }

    private static void WithView(int files, Action<StorageRowsFixture, StorageView, DataGrid> test) =>
        WpfUiTestHost.Run(
            () =>
            {
                using var fixture = new StorageRowsFixture(files);
                var view = new StorageView { DataContext = fixture.Storage };
                var window = new Window
                {
                    Width = 1000,
                    Height = 700,
                    Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = view },
                };
                try
                {
                    window.Show();
                    Wait(fixture.ScanAsync());
                    var grid = (DataGrid)view.FindName("ResultsGrid");
                    grid.BringIntoView();
                    Pump();
                    test(fixture, view, grid);
                }
                finally
                {
                    window.Close();
                }
            },
            TimeSpan.FromSeconds(90));

    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted)
        {
            Assert.True(DateTime.UtcNow < deadline, "The storage operation did not complete.");
            Pump();
        }

        task.GetAwaiter().GetResult();
        Pump();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] keys);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keys);
}
