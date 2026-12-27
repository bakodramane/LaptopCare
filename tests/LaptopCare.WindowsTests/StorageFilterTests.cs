using System.Collections.Specialized;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class StorageFilterTests
{
    [Fact]
    public async Task MaximumEndDate_IsInclusiveWithoutOverflow()
    {
        using var fixture = new Fixture();
        var storage = await fixture.ScanAsync();
        storage.FilterModifiedTo = DateTime.MaxValue.Date;

        Assert.False(storage.HasFilterError);
        Assert.Equal(2, storage.FileRows.Count);
    }

    [Theory]
    [InlineData("en-GB", "Invalid filter")]
    [InlineData("fr", "Filtre non valide")]
    public async Task InvalidInput_ShowsAllFilesAndExplainsFallback(string language, string expected)
    {
        using var fixture = new Fixture();
        var storage = await fixture.ScanAsync();
        fixture.Localization.SetLanguagePreference(language);
        storage.FilterExtensions = ".txt";
        Assert.Single(storage.FileRows);
        storage.FilterMinMiB = "8796093022208";
        Assert.True(storage.HasFilterError);
        Assert.Equal(2, storage.FileRows.Count);
        Assert.Contains(expected, storage.FilterSummaryText);
        Assert.Contains("2", storage.FilterSummaryText);
        storage.FilterMinMiB = "";
        Assert.False(storage.HasFilterError);
        Assert.Single(storage.FileRows);
        storage.FilterModifiedFrom = new DateTime(2026, 2, 1);
        storage.FilterModifiedTo = new DateTime(2026, 1, 1);
        Assert.True(storage.HasFilterError);
        Assert.Equal(2, storage.FileRows.Count);
        Assert.Contains(expected, storage.FilterSummaryText);
        storage.ClearFiltersCommand.Execute(null);
        Assert.False(storage.HasFilterError);
        Assert.DoesNotContain(expected, storage.FilterSummaryText);
        Assert.Equal(2, storage.FileRows.Count);
    }

    [Fact]
    public async Task ValidationHelp_FollowsTheAffectedFieldsAndLanguage()
    {
        using var fixture = new Fixture();
        var storage = await fixture.ScanAsync();
        storage.FilterMaxMiB = "-1";
        Assert.NotEmpty(storage.MaxSizeFilterError);
        Assert.Empty(storage.MinSizeFilterError);
        Assert.Empty(storage.DateFilterError);
        Assert.Empty(storage.ExtensionFilterError);

        storage.FilterMaxMiB = "1";
        storage.FilterMinMiB = "2";
        Assert.NotEmpty(storage.MinSizeFilterError);
        Assert.Equal(storage.MinSizeFilterError, storage.MaxSizeFilterError);
        storage.FilterMinMiB = "";
        storage.FilterExtensions = "bad*.txt";
        Assert.Empty(storage.MinSizeFilterError);
        Assert.Empty(storage.MaxSizeFilterError);
        var englishError = storage.ExtensionFilterError;
        Assert.NotEmpty(englishError);
        fixture.Localization.SetLanguagePreference("fr");
        Assert.NotEqual(englishError, storage.ExtensionFilterError);
        Assert.Contains("Filtre non valide", storage.FilterSummaryText);
        storage.FilterExtensions = "";
        storage.FilterModifiedFrom = new DateTime(2026, 2, 1);
        storage.FilterModifiedTo = new DateTime(2026, 1, 1);
        Assert.Empty(storage.ExtensionFilterError);
        Assert.NotEmpty(storage.DateFilterError);
        storage.ClearFiltersCommand.Execute(null);
        Assert.Empty(storage.DateFilterError);
    }

    [Fact]
    public async Task HiddenSelection_CannotBePresentedOrRestoredByClear()
    {
        using var fixture = new Fixture();
        var storage = await fixture.ScanAsync();
        storage.SelectedFile = storage.FileRows.Single(row => row.Name == "a.txt");
        var reads = fixture.Files.MetadataReadCount;
        storage.FilterExtensions = ".bin";
        Assert.Null(storage.SelectedFile);
        Assert.False(storage.ShowInExplorerCommand.CanExecute(null));
        await storage.ShowInExplorerAsync();
        Assert.Empty(fixture.Presenter.Calls);
        Assert.Equal(300, Assert.Single(storage.FolderUsageRows).LogicalBytes);
        Assert.Equal(reads, fixture.Files.MetadataReadCount);
        storage.ClearFiltersCommand.Execute(null);
        Assert.Null(storage.SelectedFile);
        storage.SelectedFile = storage.FileRows.Single(row => row.Name == "b.bin");
        await storage.ShowInExplorerAsync();
        Assert.Equal(@"C:\Fixture\b.bin", Assert.Single(fixture.Presenter.Calls));
    }

    [Fact]
    public async Task EachEdit_RaisesOneReset_AndReusesRows()
    {
        using var fixture = new StorageRowsFixture();
        var storage = await fixture.ScanAsync();
        var instance = storage.FileRows;
        var all = storage.FileRows.ToHashSet<FileResultRow>(ReferenceEqualityComparer.Instance);
        var changes = new List<NotifyCollectionChangedAction>();
        storage.FileRows.CollectionChanged += (_, e) => changes.Add(e.Action);

        Action[] edits =
        [
            () => storage.FilterExtensions = "l",
            () => storage.FilterExtensions = "log",
            () => storage.FilterMinMiB = "3",
            () => storage.FilterMaxMiB = "10",
            () => storage.FilterModifiedFrom = new DateTime(2024, 3, 1),
            () => storage.FilterModifiedTo = new DateTime(2024, 9, 1),
            () => storage.FilterMinMiB = "x",
            () => storage.ClearFiltersCommand.Execute(null),
        ];
        foreach (var edit in edits)
        {
            changes.Clear();
            edit();
            Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(changes));
            Assert.All(storage.FileRows, row => Assert.Contains(row, all));
        }

        Assert.Same(instance, storage.FileRows);
        Assert.Equal(all.Count, storage.FileRows.Count);
    }

    [Theory]
    [InlineData(StorageScanOutcome.Complete)]
    [InlineData(StorageScanOutcome.Partial)]
    [InlineData(StorageScanOutcome.Cancelled)]
    [InlineData(null)]
    public async Task FilterCombinations_MatchTheReferencePredicate(StorageScanOutcome? outcome)
    {
        using var fixture = new StorageRowsFixture(outcome is null ? 0 : 300);
        if (outcome == StorageScanOutcome.Partial)
        {
            fixture.Files.DirectoryErrors[StorageRowsFixture.Root + @"\docs"] = new UnauthorizedAccessException();
        }
        else if (outcome == StorageScanOutcome.Cancelled)
        {
            var reads = 0;
            fixture.Files.MetadataHandler = (entry, _) =>
            {
                if (Interlocked.Increment(ref reads) == 150)
                {
                    fixture.Storage.CancelScan();
                }

                return fixture.Files.Metadata[entry.FullPath];
            };
        }

        var storage = await fixture.ScanAsync();
        Assert.Equal(fixture.Localization.Current.FolderOutcomeText(outcome ?? StorageScanOutcome.Complete), storage.OutcomeText);
        var all = storage.FileRows.Select(row => row.File).ToArray();
        Assert.Equal(all.OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase), all);
        Assert.Equal(outcome is null, all.Length == 0);

        const long MiB = 1024 * 1024;
        var from = new DateTime(2024, 3, 1);
        var to = new DateTime(2024, 9, 1);
        Assert.True(StorageDateRange.TryGetUtcBounds(from, to, TimeZoneInfo.Local, out var fromUtc, out var beforeUtc));
        (string Text, long? Bytes)[] minimums = [("", null), ("3", 3 * MiB), ("0.5", MiB / 2), ("bad", null)];
        (string Text, long? Bytes)[] maximums = [("", null), ("10", 10 * MiB)];
        (string Text, string[]? Set)[] extensions =
            [("", null), ("log", [".log"]), ("*.JPG; txt", [".jpg", ".txt"]), ("none", [".none"]), ("bad*", null)];
        foreach (var minimum in minimums)
        {
            foreach (var maximum in maximums)
            {
                foreach (var extension in extensions)
                {
                    foreach (var dated in new[] { false, true })
                    {
                        storage.FilterMinMiB = minimum.Text;
                        storage.FilterMaxMiB = maximum.Text;
                        storage.FilterExtensions = extension.Text;
                        storage.FilterModifiedFrom = dated ? from : null;
                        storage.FilterModifiedTo = dated ? to : null;

                        var invalid = minimum.Text == "bad" || extension.Text == "bad*";
                        var filter = invalid
                            ? StorageFileFilter.All
                            : new StorageFileFilter(
                                minimum.Bytes,
                                maximum.Bytes,
                                extension.Set?.ToHashSet(StringComparer.OrdinalIgnoreCase),
                                dated ? fromUtc : null,
                                dated ? beforeUtc : null);
                        var expected = filter.Apply(all);
                        Assert.Equal(invalid, storage.HasFilterError);
                        Assert.Equal(expected.Select(file => file.FullPath), storage.FileRows.Select(row => row.FullPath));
                        Assert.Equal(
                            invalid
                                ? fixture.Localization.Current.Format("Folder.FilterInvalidSummaryFormat", all.Length)
                                : fixture.Localization.Current.FolderResultsSummary(expected.Count, all.Length),
                            storage.FilterSummaryText);
                    }
                }
            }
        }
    }

    [Fact]
    public async Task LocalDates_AreInclusive_AndTheLastDayStaysOpen()
    {
        using var fixture = new StorageRowsFixture(0);
        static DateTimeOffset Local(DateTime time) => new(time, TimeZoneInfo.Local.GetUtcOffset(time));
        var day = new DateTime(2025, 6, 15);
        fixture.Add(StorageRowsFixture.Root + @"\a-before", 1, Local(day.AddSeconds(-1)), 1);
        fixture.Add(StorageRowsFixture.Root + @"\b-start", 1, Local(day), 2);
        fixture.Add(StorageRowsFixture.Root + @"\c-end", 1, Local(day.AddDays(1).AddSeconds(-1)), 3);
        fixture.Add(StorageRowsFixture.Root + @"\d-after", 1, Local(day.AddDays(1)), 4);
        fixture.Add(StorageRowsFixture.Root + @"\e-last", 1, new DateTimeOffset(9999, 12, 30, 12, 0, 0, TimeSpan.Zero), 5);
        var storage = await fixture.ScanAsync();

        storage.FilterModifiedFrom = day;
        storage.FilterModifiedTo = day;
        Assert.Equal(["b-start", "c-end"], storage.FileRows.Select(row => row.Name));
        storage.FilterModifiedTo = DateTime.MaxValue.Date;
        Assert.False(storage.HasFilterError);
        Assert.Equal(["b-start", "c-end", "d-after", "e-last"], storage.FileRows.Select(row => row.Name));
    }

    [Fact]
    public async Task RapidEdits_NewFolderAndDisposal_LeaveNoStaleRows()
    {
        using var fixture = new StorageRowsFixture();
        var storage = await fixture.ScanAsync();
        foreach (var text in new[] { "l", "lo", "log", "lo", "l", "", "t", "tx", "txt" })
        {
            storage.FilterExtensions = text;
        }

        Assert.NotEmpty(storage.FileRows);
        Assert.All(storage.FileRows, row => Assert.Equal(".txt", row.ExtensionKey));
        storage.ClearFiltersCommand.Execute(null);
        Assert.Equal(120, storage.FileRows.Count);
        storage.SelectedFile = storage.FileRows[0];

        fixture.Picker.NextFolder = StorageRowsFixture.OtherRoot;
        await storage.PickFolderAsync();
        Assert.Empty(storage.FileRows);
        Assert.Null(storage.SelectedFile);
        Assert.False(storage.ShowInExplorerCommand.CanExecute(null));
        storage.FilterExtensions = "txt";
        Assert.Empty(storage.FileRows);
        await storage.StartScanAsync();
        Assert.Equal("only.txt", Assert.Single(storage.FileRows).Name);
        Assert.Null(storage.SelectedFile);

        var changes = 0;
        storage.FileRows.CollectionChanged += (_, _) => changes++;
        storage.Dispose();
        fixture.Localization.SetLanguagePreference("fr");
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task LanguageSwitch_KeepsFilterAndSelection_WithTextFromTheNewCatalogue()
    {
        using var fixture = new StorageRowsFixture();
        var storage = await fixture.ScanAsync();
        storage.FilterExtensions = "txt";
        var old = storage.FileRows.First(row => row.File.AllocatedBytes is null);
        var english = fixture.Localization.Current.CommonUnknown;
        storage.SelectedFile = old;
        var paths = storage.FileRows.Select(row => row.FullPath).ToArray();

        fixture.Localization.SetLanguagePreference("fr");

        var french = fixture.Localization.Current.CommonUnknown;
        Assert.NotEqual(english, french);
        Assert.Equal("txt", storage.FilterExtensions);
        Assert.Equal(paths, storage.FileRows.Select(row => row.FullPath));
        var selected = Assert.IsType<FileResultRow>(storage.SelectedFile);
        Assert.NotSame(old, selected);
        Assert.Contains(selected, storage.FileRows);
        Assert.Equal(old.FullPath, selected.FullPath);
        Assert.Equal(french, selected.AllocatedSizeText);
        // Text is formatted on first read but from the catalogue the row was built with.
        Assert.Equal(english, old.AllocatedSizeText);
        storage.ClearFiltersCommand.Execute(null);
        Assert.Same(selected, storage.SelectedFile);
    }

    [Fact]
    public async Task Filtering_ReadsNothing_AndKeepsUsageAndProposals()
    {
        using var fixture = new StorageRowsFixture(0);
        var modified = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        fixture.Add(StorageRowsFixture.Root + @"\one.txt", 64, modified, 1);
        fixture.Add(StorageRowsFixture.Root + @"\two.bin", 64, modified, 2);
        await fixture.Storage.PickFolderAsync();
        await fixture.Storage.FindDuplicatesAsync();
        var storage = fixture.Storage;
        storage.DuplicateRows[0].IsProposedCandidate = true;
        var proposals = storage.DuplicateRows.ToArray();
        var summary = storage.DuplicatePlanSummaryText;
        var usage = storage.FolderUsageRows.ToArray();
        var reads = (fixture.Files.MetadataReadCount, fixture.Files.ContentOpenCount, fixture.Files.EnumerateCallCount);

        storage.FilterExtensions = "txt";
        storage.FilterMinMiB = "1";
        storage.ClearFiltersCommand.Execute(null);

        Assert.Equal(reads, (fixture.Files.MetadataReadCount, fixture.Files.ContentOpenCount, fixture.Files.EnumerateCallCount));
        Assert.Equal(usage, storage.FolderUsageRows);
        Assert.Equal(proposals, storage.DuplicateRows);
        Assert.True(storage.DuplicateRows[0].IsProposedCandidate);
        Assert.Equal(summary, storage.DuplicatePlanSummaryText);
    }

    private sealed class Fixture : IDisposable
    {
        private const string Root = @"C:\Fixture";
        private readonly StorageViewModel _storage;
        public LocalizationService Localization { get; } = new();
        public FakeStorageFileSystem Files { get; } = new();
        public FakeFolderPresenter Presenter { get; } = new();

        public Fixture()
        {
            Files.AddFolder(Root);
            Files.AddFile(Root + @"\a.txt", 100);
            Files.AddFile(Root + @"\b.bin", 200);
            var clock = new FakeClock();
            var scan = new StorageAnalysisService(Files, clock);
            _storage = new StorageViewModel(Localization,
                new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), clock),
                () => { }, new FolderScopeService(Files), scan,
                new DuplicateDiscoveryService(Files, scan, Files, new FakeFileHashProvider(), clock),
                new DuplicateProposalRevalidationService(Files, scan, Files, clock),
                new FakeFolderPicker { NextFolder = Root }, Presenter);
        }

        public async Task<StorageViewModel> ScanAsync()
        {
            await _storage.PickFolderAsync();
            await _storage.StartScanAsync();
            Assert.Equal(2, _storage.FileRows.Count);
            return _storage;
        }

        public void Dispose() => _storage.Dispose();
    }
}
