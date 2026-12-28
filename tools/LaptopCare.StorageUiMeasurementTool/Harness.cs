using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.Desktop.Views;
using LaptopCare.UnitTests.Fakes;

namespace LaptopCare.StorageUiMeasurementTool;

internal sealed record ScenarioResult(
    string Name,
    double Milliseconds,
    double ProbeMax,
    double ProbeP95,
    int Notifications,
    int RealisedRows,
    int FinalRows,
    IReadOnlyList<double> InputDelays,
    IReadOnlyList<double> StartDelays);

internal sealed class Harness(Options options)
{
    private const int QuietMilliseconds = 300;
    private const int StallSeconds = 120;
    private const long Mebibyte = 1024 * 1024;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly FakeFolderPicker _picker = new() { NextFolder = Fixture.Root };
    private readonly LocalizationService _localization = new();
    private StorageViewModel _viewModel = null!;
    private StorageView _view = null!;
    private DataGrid _grid = null!;
    private IReadOnlyList<ScannedFile> _all = [];
    private long _marker;
    private long _lastChange;
    private int _notifications;
    private bool _bringIntoView;

    private IReadOnlyCollection<FileResultRow> Rows => (IReadOnlyCollection<FileResultRow>)(object)_viewModel.FileRows;

    public async Task<List<List<ScenarioResult>>> RunAsync()
    {
        _localization.SetLanguagePreference("en-GB");
        var (files, duplicateFiles) = Fixture.Create(options.Rows);
        var clock = new FakeClock();
        var scan = new StorageAnalysisService(files, clock);
        _all = (await scan.ScanAsync(new StorageScanRequest(Fixture.Root, StorageExclusionSet.Empty), null, CancellationToken.None)).Files;
        Require(_all.Count == options.Rows, $"reference scan found {_all.Count} of {options.Rows} files");

        using var viewModel = new StorageViewModel(
            _localization,
            new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), clock),
            () => { },
            new FolderScopeService(files),
            scan,
            new DuplicateDiscoveryService(files, scan, files, new FakeFileHashProvider(), clock),
            new DuplicateProposalRevalidationService(files, scan, files, clock),
            _picker,
            new FakeFolderPresenter());
        _viewModel = viewModel;
        _view = new StorageView { DataContext = viewModel };
        _grid = (DataGrid)_view.FindName("ResultsGrid");
        var window = new Window
        {
            Width = 1100,
            Height = 800,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 14,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(24, 16, 24, 24),
                Focusable = false,
                Content = _view,
            },
        };
        window.Show();
        viewModel.PropertyChanged += OnPropertyChanged;
        ((INotifyCollectionChanged)(object)viewModel.FileRows).CollectionChanged += OnRowsChanged;

        await viewModel.PickFolderAsync();
        var runs = new List<List<ScenarioResult>>();
        for (var run = 1; run <= options.Runs; run++)
        {
            var results = new List<ScenarioResult>
            {
                await DisplayAsync("1 initial display", viewModel.StartScanAsync, _all),
                await EditsAsync("2 edits unsorted", sorted: false),
            };
            await ResetFiltersAsync();
            results.AddRange(
            [
                await LanguageAsync("5 language fr unsorted", "fr"),
                await LanguageAsync("5 language en unsorted", "en-GB"),
                await ClearFiltersAsync(),
                await SortAsync(),
                await EditsAsync("4 edits sorted by name", sorted: true),
            ]);
            await ResetFiltersAsync();
            RequireSortedByName("after resetting filters");
            results.Add(await LanguageAsync("5 language fr sorted", "fr"));
            RequireSortedByName("5 language fr sorted");
            results.Add(await LanguageAsync("5 language en sorted", "en-GB"));
            RequireSortedByName("5 language en sorted");
            Unsort();
            var groups = duplicateFiles / 5;
            results.Add(await DisplayAsync("7 duplicate display", viewModel.FindDuplicatesAsync, _all));
            Require(viewModel.DuplicateRows.Count == duplicateFiles && viewModel.DuplicateGroupHeaderRows.Count == groups,
                $"expected {groups} duplicate groups of five, got {viewModel.DuplicateGroupHeaderRows.Count} groups and {viewModel.DuplicateRows.Count} rows");
            results.Add(await TimedAsync("8 clear results", [], () => _ = viewModel.PickFolderAsync()));
            runs.Add(results);
            Console.WriteLine($"run {run}/{options.Runs} done: {string.Join("; ", results.Select(r => $"{r.Name.Split(' ')[0]}={r.Milliseconds:F0}"))}");
        }

        window.Close();
        return runs;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static double Elapsed(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Raised as the first dispatcher step once a scan has finished: the last one seen
        // while there are no rows separates displaying the results from scanning.
        if (e.PropertyName == nameof(StorageViewModel.HasExplorerStatus) && Rows.Count == 0)
        {
            _marker = Stopwatch.GetTimestamp();
            _notifications = 0;
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _notifications++;
        _lastChange = Stopwatch.GetTimestamp();
        if (_bringIntoView && Rows.Count > 0)
        {
            _bringIntoView = false;
            _dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(_grid.BringIntoView));
        }
    }

    private bool Matches(IReadOnlyList<ScannedFile> expected)
    {
        if (Rows.Count != expected.Count)
        {
            return false;
        }

        var index = 0;
        foreach (var row in Rows)
        {
            if (index >= expected.Count || !string.Equals(row.FullPath, expected[index++].FullPath, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return index == expected.Count;
    }

    private async Task IdleAsync() => await _dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);

    /// <summary>
    /// Returns when ContextIdle was reached with the expected state, having confirmed
    /// that no further row notifications followed in a short quiet period.
    /// </summary>
    private async Task<long> SettleAsync(IReadOnlyList<ScannedFile> expected, Func<bool>? ready = null)
    {
        _lastChange = Stopwatch.GetTimestamp();
        while (true)
        {
            if ((ready?.Invoke() ?? true) && Matches(expected))
            {
                await IdleAsync();
                var settled = Stopwatch.GetTimestamp();
                var seen = _notifications;
                await Task.Delay(QuietMilliseconds);
                await IdleAsync();
                if (seen == _notifications && Matches(expected))
                {
                    return settled;
                }
            }
            else
            {
                await Task.Delay(1);
                Require(Elapsed(_lastChange, Stopwatch.GetTimestamp()) < StallSeconds * 1000,
                    $"FileRows never matched the reference list: {Rows.Count} rows, expected {expected.Count} (count or ordered FullPath differs)");
            }
        }
    }

    private async Task<ScenarioResult> MeasureAsync(
        string name,
        IReadOnlyList<ScannedFile> expected,
        Func<Task<(long Start, long Settled, long ProbeFrom)>> body,
        IReadOnlyList<double>? inputDelays = null,
        IReadOnlyList<double>? startDelays = null)
    {
        var samples = new ConcurrentQueue<(long End, double Latency)>();
        using var stop = new CancellationTokenSource();
        var probe = Task.Factory.StartNew(
            () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var posted = Stopwatch.GetTimestamp();
                    _dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input).Task.Wait();
                    var end = Stopwatch.GetTimestamp();
                    samples.Enqueue((end, Elapsed(posted, end)));
                    Thread.Sleep(5);
                }
            },
            TaskCreationOptions.LongRunning);
        var (start, settled, probeFrom) = await body();
        stop.Cancel();
        await probe;

        // Probes finishing inside the measured window, plus the one that straddles its end.
        var latencies = samples.Where(s => s.End >= probeFrom && s.End - (long)(s.Latency / 1000 * Stopwatch.Frequency) <= settled)
            .Select(s => s.Latency).Order().ToArray();
        var realised = Descendants<DataGridRow>(_grid).Count();
        Require(Matches(expected), $"{name}: FileRows ({Rows.Count}) does not match the reference list ({expected.Count})");
        Require(_grid.Items.Count == expected.Count, $"{name}: ResultsGrid shows {_grid.Items.Count} items, expected {expected.Count}");
        return new ScenarioResult(
            name,
            Elapsed(start, settled),
            latencies.Length == 0 ? 0 : latencies[^1],
            latencies.Length == 0 ? 0 : latencies[Math.Max(0, (int)Math.Ceiling(latencies.Length * 0.95) - 1)],
            _notifications,
            realised,
            Rows.Count,
            inputDelays ?? [],
            startDelays ?? []);
    }

    private Task<ScenarioResult> TimedAsync(string name, IReadOnlyList<ScannedFile> expected, Action action, Func<bool>? ready = null) =>
        MeasureAsync(name, expected, async () =>
        {
            _notifications = 0;
            var start = Stopwatch.GetTimestamp();
            action();
            return (start, await SettleAsync(expected, ready), start);
        });

    private async Task<ScenarioResult> DisplayAsync(string name, Func<Task> operation, IReadOnlyList<ScannedFile> expected)
    {
        var result = await MeasureAsync(name, expected, async () =>
        {
            _marker = 0;
            _bringIntoView = true;
            await operation();
            var settled = await SettleAsync(expected);
            Require(_marker != 0, $"{name}: the start marker was never raised");
            return (_marker, settled, _marker);
        });
        _grid.BringIntoView();
        await IdleAsync();
        return result;
    }

    private Task<ScenarioResult> LanguageAsync(string name, string language) =>
        TimedAsync(name, _all, () => _localization.SetLanguagePreference(language));

    private async Task ResetFiltersAsync()
    {
        _viewModel.ClearFiltersCommand.Execute(null);
        await SettleAsync(_all);
    }

    private TextBox FilterBox(string automationName) =>
        Descendants<TextBox>(_view).Single(box => AutomationProperties.GetName(box) == automationName);

    private async Task<ScenarioResult> ClearFiltersAsync()
    {
        await ResetFiltersAsync();
        FilterBox(_viewModel.T.FolderFilterMinMiB).Text = "100";
        FilterBox(_viewModel.T.FolderFilterExtensions).Text = "csv";
        await SettleAsync(Reference("100", "csv"));
        return await TimedAsync("6 clear filters", _all, () => _viewModel.ClearFiltersCommand.Execute(null));
    }

    private void Unsort()
    {
        // The default sort lives in Items.SortDescriptions, the custom one on the view. A view that
        // remembers its sorted columns ignores those whose SortDirection is cleared below.
        _grid.Items.SortDescriptions.Clear();
        ((ListCollectionView)CollectionViewSource.GetDefaultView(_grid.ItemsSource)).CustomSort = null;
        foreach (var column in _grid.Columns)
        {
            column.SortDirection = null;
        }
    }

    private async Task<ScenarioResult> SortAsync()
    {
        _grid.BringIntoView();
        await IdleAsync();
        var header = Descendants<DataGridColumnHeader>(_grid).First(h => h.Column?.SortMemberPath == "Name");
        var click = typeof(DataGridColumnHeader).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("DataGridColumnHeader.OnClick was not found");
        var result = await TimedAsync("3 sort by name", _all, () => click.Invoke(header, null), () => _grid.Columns.Any(column => column.SortDirection is not null));
        RequireSortedByName("3 sort by name");
        return result;
    }

    /// <summary>Reference result for the two text filters; invalid input leaves everything visible.</summary>
    private IReadOnlyList<ScannedFile> Reference(string minimum, string extensions)
    {
        var parts = extensions.Split(',', StringSplitOptions.RemoveEmptyEntries);
        long? bytes = null;
        if (minimum.Length > 0)
        {
            if (!int.TryParse(minimum, out var mebibytes))
            {
                return _all;
            }

            bytes = mebibytes * Mebibyte;
        }

        if (parts.Contains("*"))
        {
            return _all;
        }

        var set = parts.Length == 0 ? null : parts.Select(part => "." + part).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new StorageFileFilter(bytes, Extensions: set).Apply(_all);
    }

    /// <summary>Typing and backspacing in both boxes, ending on a distinctive narrow filter.</summary>
    private (bool Minimum, string Text)[] EditSequence()
    {
        string[] minimum = ["1", "10", "100", "1000", "100", "10x", "10", "1", ""];
        string[] extensions = ["j", "jp", "jpg", "jpg,", "jpg,l", "jpg,lo", "jpg,log", "jpg,lo", "jpg,", "jpg", "jp", "j", "*", ""];
        var cycle = minimum.Select(text => (true, text)).Concat(extensions.Select(text => (false, text))).ToArray();
        return Enumerable.Range(0, options.Edits - 2).Select(i => cycle[i % cycle.Length])
            .Append((false, "png")).Append((true, "1")).ToArray();
    }

    private void RequireUnsorted(string scenario)
    {
        var view = (ListCollectionView)CollectionViewSource.GetDefaultView(_grid.ItemsSource);
        Require(
            view.CustomSort is null && _grid.Items.SortDescriptions.Count == 0 &&
            _grid.Columns.All(column => column.SortDirection is null) &&
            _grid.Items.Cast<FileResultRow>().SequenceEqual(Rows),
            $"{scenario}: the results are not unsorted");
    }

    // Guards against a lost sort looking like a speed-up.
    private void RequireSortedByName(string scenario)
    {
        var culture = CollectionViewSource.GetDefaultView(_grid.ItemsSource).Culture ?? CultureInfo.InvariantCulture;
        string? previous = null;
        foreach (var row in _grid.Items.Cast<FileResultRow>())
        {
            Require(previous is null || culture.CompareInfo.Compare(previous, row.Name) <= 0,
                $"{scenario}: the results are not ordered by name");
            previous = row.Name;
        }
    }

    private async Task<ScenarioResult> EditsAsync(string name, bool sorted)
    {
        await ResetFiltersAsync();
        if (!sorted)
        {
            Unsort();
            RequireUnsorted(name);
        }
        _grid.BringIntoView();
        await IdleAsync();
        var edits = EditSequence();
        var minimumBox = FilterBox(_viewModel.T.FolderFilterMinMiB);
        var extensionBox = FilterBox(_viewModel.T.FolderFilterExtensions);
        var expected = Reference("1", "png");
        var started = new double[edits.Length];
        var applied = new double[edits.Length];
        var completed = 0;
        var result = await MeasureAsync(
            name,
            expected,
            async () =>
            {
                _notifications = 0;
                var start = Stopwatch.GetTimestamp();
                long Scheduled(int i) => start + (long)(i * options.IntervalMs * (Stopwatch.Frequency / 1000.0));
                var typing = Task.Factory.StartNew(
                    () =>
                    {
                        for (var i = 0; i < edits.Length; i++)
                        {
                            var index = i;
                            var wait = Elapsed(Stopwatch.GetTimestamp(), Scheduled(index));
                            if (wait > 0)
                            {
                                Thread.Sleep((int)Math.Ceiling(wait));
                            }

                            _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                            {
                                started[index] = Elapsed(Scheduled(index), Stopwatch.GetTimestamp());
                                (edits[index].Minimum ? minimumBox : extensionBox).Text = edits[index].Text;
                                applied[index] = Elapsed(Scheduled(index), Stopwatch.GetTimestamp());
                                completed++;
                            }));
                        }
                    },
                    TaskCreationOptions.LongRunning);
                await typing;
                var settled = await SettleAsync(expected, () => completed == edits.Length);

                // Final latency counts from the last edit's scheduled post moment; probes cover all the typing.
                return (Scheduled(edits.Length - 1), settled, start);
            },
            applied,
            started);
        if (sorted)
        {
            RequireSortedByName(name);
        }

        return result;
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
}
