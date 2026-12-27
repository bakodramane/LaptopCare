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
using LaptopCare.Desktop.ViewModels;
using LaptopCare.Desktop.Views;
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
        Pump();
        Assert.True(box.IsKeyboardFocused);
        Assert.Same(selected, storage.SelectedFile);
        Assert.Same(selected, grid.SelectedItem);
        Assert.True(storage.ShowInExplorerCommand.CanExecute(null));
        Assert.InRange(Descendants<DataGridRow>(grid).Count(), 1, 99);

        box.Text = "txt";
        Pump();
        Assert.True(box.IsKeyboardFocused);
        Assert.Null(storage.SelectedFile);
        Assert.Null(grid.SelectedItem);
        Assert.False(storage.ShowInExplorerCommand.CanExecute(null));
        box.Text = "";
        Pump();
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
