using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;

namespace LaptopCare.WindowsTests;

/// <summary>A mixed in-memory tree with repeated names, sizes and dates to exercise ties.</summary>
internal sealed class StorageRowsFixture : IDisposable
{
    public const string Root = @"C:\Fixture";
    public const string OtherRoot = @"C:\Other";
    private static readonly string[] Folders = ["", @"\docs", @"\Media", @"\écrits", @"\a-b", @"\ab"];
    private static readonly string[] Stems = ["apple", "Apple", "éclair", "Zeta", "_temp", "file 10", "file 9", "co-op", "coop"];
    private static readonly string[] Extensions = [".txt", ".LOG", ".log", ".bin", ".Jpg", ""];

    public StorageRowsFixture(int files = 120)
    {
        foreach (var folder in Folders)
        {
            Files.AddFolder(Root + folder);
        }

        for (var i = 0; i < files; i++)
        {
            var path = $@"{Root}{Folders[i % Folders.Length]}\{Stems[i % Stems.Length]}{i / Folders.Length % 40}-{i / 240}{Extensions[i / 3 % Extensions.Length]}";
            Add(path, i % 50 * 512L * 1024, new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero).AddDays(i % 29 * 11), i);
            if (i % 7 == 0)
            {
                Files.Metadata[path] = Files.Metadata[path] with { AllocatedBytes = null };
            }
        }

        Files.AddFolder(OtherRoot);
        Add(OtherRoot + @"\only.txt", 5, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), 1_000_000);

        var clock = new FakeClock();
        var scan = new StorageAnalysisService(Files, clock);
        Storage = new StorageViewModel(Localization,
            new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), clock),
            () => { }, new FolderScopeService(Files), scan,
            new DuplicateDiscoveryService(Files, scan, Files, new FakeFileHashProvider(), clock),
            new DuplicateProposalRevalidationService(Files, scan, Files, clock),
            Picker, Presenter);
        Localization.SetLanguagePreference("en-GB");
    }

    public LocalizationService Localization { get; } = new();

    public FakeStorageFileSystem Files { get; } = new();

    public FakeFolderPicker Picker { get; } = new() { NextFolder = Root };

    public FakeFolderPresenter Presenter { get; } = new();

    public StorageViewModel Storage { get; }

    public void Add(string path, long size, DateTimeOffset modified, int id)
    {
        Files.AddFile(path, size, modified: modified, identity: new FileIdentity(1, 0, (ulong)id + 1));
        if (size <= 4096)
        {
            Files.SetContent(path, new byte[size]);
        }
    }

    public async Task<StorageViewModel> ScanAsync()
    {
        await Storage.PickFolderAsync();
        await Storage.StartScanAsync();
        return Storage;
    }

    public void Dispose() => Storage.Dispose();
}
