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
