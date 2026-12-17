using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class StorageAnalysisTests
{
    private const string Root = "C:\\Scope";

    [Fact]
    public async Task Scan_RecursesAndComputesLogicalAllocatedAndFolderTotals()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFolder($"{Root}\\Sub");
        fake.AddFile($"{Root}\\a.txt", 100, 4096, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), new FileIdentity(1, 0, 1));
        fake.AddFile($"{Root}\\Sub\\b.JPG", 300, 512, DateTimeOffset.Parse("2026-02-01T00:00:00Z"), new FileIdentity(1, 0, 2));
        fake.AddFile($"{Root}\\Sub\\c", 50, 1024, DateTimeOffset.Parse("2026-03-01T00:00:00Z"), new FileIdentity(1, 0, 3));
        var clock = new FakeClock();
        var service = new StorageAnalysisService(fake, clock);

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(Root, result.RootPath);
        Assert.Equal(clock.UtcNow, result.StartedAtUtc);
        Assert.Equal(clock.UtcNow, result.CompletedAtUtc);
        Assert.Equal(3, result.Totals.FileCount);
        Assert.Equal(2, result.Totals.DirectoryCount);
        Assert.Equal(450, result.Totals.LogicalBytes);
        Assert.Equal(5632, result.Totals.AllocatedBytes);
        Assert.Equal(0, result.Totals.AllocatedUnknownFileCount);
        Assert.Equal(0, result.Totals.IdentityUnknownFileCount);
        Assert.Equal(0, result.Totals.DeduplicatedFileCount);
        Assert.Equal(0, result.SkippedTotalCount);
        Assert.False(result.SkippedListTruncated);
        Assert.Equal(FolderScopeRejectionReason.None, result.RejectionReason);

        var rootFile = result.Files.Single(file => file.Name == "a.txt");
        Assert.Equal(string.Empty, rootFile.RelativePath);
        Assert.Equal(".txt", rootFile.Extension);
        var nestedFile = result.Files.Single(file => file.Name == "b.JPG");
        Assert.Equal("Sub", nestedFile.RelativePath);
        Assert.Equal(".JPG", nestedFile.Extension);
        Assert.Equal(512, nestedFile.AllocatedBytes);
        Assert.NotNull(nestedFile.Identity);
        Assert.False(service.IsScanning);
        Assert.Equal(0, fake.ActiveOperations);
    }

    [Fact]
    public async Task Scan_SkipsPolicyExcludedProtectedAndPlaceholderItemsWithoutReadingThem()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFile($"{Root}\\keep.txt", 100, 4096, identity: new FileIdentity(1, 0, 1));

        fake.AddFolder($"{Root}\\Link", reparse: true);
        fake.AddFile($"{Root}\\Link\\loop.txt", 999);
        fake.AddFolder($"{Root}\\CloudFolder", offline: true);
        fake.AddFile($"{Root}\\CloudFolder\\cloud.bin", 999);
        fake.AddEntryOnly($"{Root}\\cloud-only.dat", StorageEntryKind.File, offline: true, sizeHint: 999);
        fake.AddEntryOnly($"{Root}\\link-file.dat", StorageEntryKind.File, reparse: true, sizeHint: 999);

        fake.AddFolder($"{Root}\\Protected");
        fake.AddFile($"{Root}\\Protected\\system.dat", 999);
        fake.ProtectedRoots.Add($"{Root}\\Protected");

        fake.AddFolder($"{Root}\\node_modules");
        fake.AddFile($"{Root}\\node_modules\\package.js", 999);
        fake.AddFolder($"{Root}\\logs");
        fake.AddFile($"{Root}\\logs\\old.log", 999);

        Assert.True(StorageExclusionSet.TryCreate(Root, ["node_modules", "logs"], out var exclusions, out _));
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, exclusions), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal("keep.txt", Assert.Single(result.Files).Name);
        Assert.Equal(1, fake.MetadataReadCount);
        Assert.Equal(1, fake.EnumerateCallCount);
        Assert.Equal(1, result.Totals.DirectoryCount);
        Assert.Equal(7, result.SkippedTotalCount);
        Assert.Equal(2, result.SkippedCounts[StorageSkipReason.ReparsePoint]);
        Assert.Equal(2, result.SkippedCounts[StorageSkipReason.OfflinePlaceholder]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ProtectedLocation]);
        Assert.Equal(2, result.SkippedCounts[StorageSkipReason.Excluded]);
        Assert.Contains(result.SkippedItems, item => item.FullPath == $"{Root}\\Link" && item.Reason == StorageSkipReason.ReparsePoint && item.IsDirectory);
        Assert.Contains(result.SkippedItems, item => item.FullPath == $"{Root}\\cloud-only.dat" && item.Reason == StorageSkipReason.OfflinePlaceholder);
    }

    [Fact]
    public async Task Scan_IsolatesPermissionFileAndDirectoryFailuresAsPartial()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFolder($"{Root}\\Good");
        fake.AddFile($"{Root}\\Good\\good.txt", 100);
        fake.AddFolder($"{Root}\\DeniedFolder");
        fake.DirectoryErrors[$"{Root}\\DeniedFolder"] = new UnauthorizedAccessException("denied");
        fake.AddFolder($"{Root}\\BrokenFolder");
        fake.DirectoryErrors[$"{Root}\\BrokenFolder"] = new IOException("broken");

        fake.AddEntryOnly($"{Root}\\denied.txt", StorageEntryKind.File, sizeHint: 10);
        fake.FileErrors[$"{Root}\\denied.txt"] = new UnauthorizedAccessException();
        fake.AddEntryOnly($"{Root}\\missing.txt", StorageEntryKind.File, sizeHint: 10);
        fake.FileErrors[$"{Root}\\missing.txt"] = new FileNotFoundException();
        fake.AddEntryOnly($"{Root}\\changed.txt", StorageEntryKind.File, sizeHint: 10);
        fake.FileErrors[$"{Root}\\changed.txt"] = new StorageFileChangedException();
        fake.AddEntryOnly($"{Root}\\unknown.txt", StorageEntryKind.File, sizeHint: 10);
        fake.FileErrors[$"{Root}\\unknown.txt"] = new InvalidOperationException("unexpected");

        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Partial, result.Outcome);
        Assert.Equal("good.txt", Assert.Single(result.Files).Name);
        Assert.Equal(2, result.SkippedCounts[StorageSkipReason.PermissionDenied]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.FileAccessFailed]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.Disappeared]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ChangedDuringScan]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.Unknown]);
        Assert.Equal(6, result.SkippedTotalCount);
        Assert.Contains(result.SkippedItems, item => item.FullPath == $"{Root}\\DeniedFolder" && item.Reason == StorageSkipReason.PermissionDenied);
        Assert.Contains(result.SkippedItems, item => item.FullPath == $"{Root}\\changed.txt" && item.Reason == StorageSkipReason.ChangedDuringScan);
        Assert.Contains(result.SkippedItems, item => item.FullPath == $"{Root}\\missing.txt" && item.Reason == StorageSkipReason.Disappeared);
    }

    [Fact]
    public async Task Scan_ShowsAllocatedTotalUnknownWhenAnyIncludedFileIsUnknown()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFile($"{Root}\\known.bin", 100, 4096, identity: new FileIdentity(1, 0, 1));
        var unknown = new StorageEntry(
            $"{Root}\\unknown.bin",
            "unknown.bin",
            StorageEntryKind.File,
            false,
            false,
            200,
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        fake.AttachEntry(Root, unknown);
        fake.Metadata[unknown.FullPath] = new StorageFileMetadata(
            200,
            null,
            unknown.LastWriteTimeHintUtc!.Value,
            new FileIdentity(1, 0, 2));
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(300, result.Totals.LogicalBytes);
        Assert.Null(result.Totals.AllocatedBytes);
        Assert.Equal(1, result.Totals.AllocatedUnknownFileCount);
        Assert.Null(result.Files.Single(file => file.Name == "unknown.bin").AllocatedBytes);
        Assert.Equal(4096, result.Files.Single(file => file.Name == "known.bin").AllocatedBytes);
    }

    [Fact]
    public async Task Scan_DeduplicatesFileIdentityAndReportsUnknownIdentity()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFile($"{Root}\\a.bin", 100, identity: new FileIdentity(7, 1, 2));
        fake.AddFile($"{Root}\\hardlink.bin", 100, identity: new FileIdentity(7, 1, 2));
        fake.AddFile($"{Root}\\no-identity.bin", 50, identity: null);
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(2, result.Files.Count);
        Assert.Equal(150, result.Totals.LogicalBytes);
        Assert.Equal(2, result.Totals.FileCount);
        Assert.Equal(1, result.Totals.DeduplicatedFileCount);
        Assert.Equal(1, result.Totals.IdentityUnknownFileCount);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.DuplicateIdentity]);
        Assert.Contains(result.SkippedItems, item => item.Reason == StorageSkipReason.DuplicateIdentity);
        Assert.Contains(result.Files, file => file.Identity is null && file.Name == "no-identity.bin");
        Assert.Single(result.Files, file => file.Identity == new FileIdentity(7, 1, 2));
    }

    [Fact]
    public async Task Scan_PreCancelledTokenDoesNotInspectOrEnumerate()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        var service = new StorageAnalysisService(fake, new FakeClock());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, cts.Token);

        Assert.Equal(StorageScanOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Files);
        Assert.Equal(0, fake.InspectRootCallCount);
        Assert.Equal(0, fake.EnumerateCallCount);
        Assert.False(service.IsScanning);
    }

    [Fact]
    public async Task Scan_CancellationDuringFileReadReturnsCancelledAndDisposesWorkers()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        for (var index = 0; index < 10; index++)
        {
            fake.AddFile($"{Root}\\file{index}.bin", 100 + index, identity: new FileIdentity(1, 0, (ulong)index + 1));
        }

        using var cts = new CancellationTokenSource();
        var triggered = 0;
        fake.MetadataHandler = (entry, token) =>
        {
            if (Interlocked.Exchange(ref triggered, 1) == 0)
            {
                cts.Cancel();
            }

            token.ThrowIfCancellationRequested();
            return new StorageFileMetadata(100, 100, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), null);
        };
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, cts.Token);

        Assert.Equal(StorageScanOutcome.Cancelled, result.Outcome);
        Assert.True(result.Files.Count <= 1);
        Assert.False(service.IsScanning);
        Assert.Equal(0, fake.ActiveOperations);
    }

    [Fact]
    public async Task Scan_RejectsOverlappingScansAndAllowsLaterScan()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFile($"{Root}\\a.txt", 100);
        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        fake.MetadataHandler = (entry, cancellationToken) =>
        {
            entered.Set();
            gate.Wait(cancellationToken);
            return new StorageFileMetadata(100, 100, entry.LastWriteTimeHintUtc!.Value, null);
        };
        var service = new StorageAnalysisService(fake, new FakeClock());
        var request = new StorageScanRequest(Root, StorageExclusionSet.Empty);

        var first = service.ScanAsync(request, null, CancellationToken.None);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(service.IsScanning);
        await Assert.ThrowsAsync<StorageScanInProgressException>(
            () => service.ScanAsync(request, null, CancellationToken.None));

        gate.Set();
        var firstResult = await first;

        Assert.Equal(StorageScanOutcome.Complete, firstResult.Outcome);
        Assert.False(service.IsScanning);

        var secondResult = await service.ScanAsync(request, null, CancellationToken.None);
        Assert.Equal(StorageScanOutcome.Complete, secondResult.Outcome);
        Assert.Single(secondResult.Files);
    }

    [Fact]
    public async Task Scan_BoundsConcurrentOperationsAndReportsFinalProgress()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        var totalBytes = 0L;
        for (var directory = 0; directory < 12; directory++)
        {
            fake.AddFolder($"{Root}\\dir{directory}");
            for (var file = 0; file < 4; file++)
            {
                var size = 100 + (directory * 10) + file;
                totalBytes += size;
                fake.AddFile($"{Root}\\dir{directory}\\file{file}.bin", size);
            }
        }

        fake.MetadataHandler = (entry, cancellationToken) =>
        {
            Thread.Sleep(15);
            cancellationToken.ThrowIfCancellationRequested();
            return new StorageFileMetadata(
                entry.SizeHint ?? 0,
                entry.SizeHint ?? 0,
                entry.LastWriteTimeHintUtc!.Value,
                null);
        };
        var progress = new CollectingProgress<StorageScanProgress>();
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 4),
            progress,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(48, result.Files.Count);
        Assert.InRange(fake.MaximumConcurrentOperations, 2, 4);
        Assert.Equal(0, fake.ActiveOperations);
        Assert.NotEmpty(progress.Values);
        var last = progress.Values[^1];
        Assert.Equal(48, last.FilesScanned);
        Assert.Equal(13, last.DirectoriesScanned);
        Assert.Equal(totalBytes, last.LogicalBytes);
        Assert.True(progress.Values.Count <= 49);
    }

    [Theory]
    [InlineData("relative\\path", FolderScopeRejectionReason.RelativePath)]
    [InlineData("C:\\Scope", FolderScopeRejectionReason.ProtectedLocation)]
    [InlineData("C:\\Scope", FolderScopeRejectionReason.ReparsePoint)]
    [InlineData("C:\\Scope", FolderScopeRejectionReason.OfflinePlaceholder)]
    [InlineData("C:\\Scope", FolderScopeRejectionReason.NotFixedDrive)]
    public async Task Scan_RejectedRootReturnsInaccessibleWithoutEnumeration(
        string root,
        FolderScopeRejectionReason expectedReason)
    {
        var fake = new FakeStorageFileSystem
        {
            RootProbe = expectedReason switch
            {
                FolderScopeRejectionReason.ProtectedLocation => FixedProbe() with { IsProtectedLocation = true },
                FolderScopeRejectionReason.ReparsePoint => FixedProbe() with { IsReparsePoint = true },
                FolderScopeRejectionReason.OfflinePlaceholder => FixedProbe() with { IsOfflinePlaceholder = true },
                FolderScopeRejectionReason.NotFixedDrive => FixedProbe() with { LocationKind = StorageLocationKind.Removable },
                _ => FixedProbe(),
            },
        };
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Inaccessible, result.Outcome);
        Assert.Equal(expectedReason, result.RejectionReason);
        Assert.Equal(0, fake.EnumerateCallCount);
    }

    [Fact]
    public async Task Scan_RootInspectionAndEnumerationFailuresAreInaccessible()
    {
        var root = "C:\\Scope";
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.InspectRootHandler = (_, _) => throw new UnauthorizedAccessException();
        var service = new StorageAnalysisService(fake, new FakeClock());

        var inspectFailure = await service.ScanAsync(
            new StorageScanRequest(root, StorageExclusionSet.Empty),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Inaccessible, inspectFailure.Outcome);
        Assert.Equal(FolderScopeRejectionReason.Inaccessible, inspectFailure.RejectionReason);
        Assert.Equal(0, fake.EnumerateCallCount);

        fake.InspectRootHandler = null;
        fake.AddFolder(root);
        fake.DirectoryErrors[root] = new UnauthorizedAccessException();
        var enumerationFailure = await service.ScanAsync(
            new StorageScanRequest(root, StorageExclusionSet.Empty),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Inaccessible, enumerationFailure.Outcome);
        Assert.Equal(FolderScopeRejectionReason.Inaccessible, enumerationFailure.RejectionReason);
        Assert.Empty(enumerationFailure.Files);
        Assert.Equal(1, enumerationFailure.SkippedCounts[StorageSkipReason.PermissionDenied]);
        Assert.Contains(enumerationFailure.SkippedItems, item => item.FullPath == root && item.IsDirectory);
    }

    [Fact]
    public async Task Scan_StructuredDirectoryRejectionSkipsQueueAndRejectsRoot()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.AddFolder($"{Root}\\Queue");
        fake.AddFile($"{Root}\\keep.txt", 10);
        fake.DirectoryErrors[$"{Root}\\Queue"] = new StorageDirectoryRejectedException(
            StorageSkipReason.ReparsePoint,
            FolderScopeRejectionReason.ReparsePoint,
            "changed");
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal("keep.txt", Assert.Single(result.Files).Name);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ReparsePoint]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == $"{Root}\\Queue" && item.Reason == StorageSkipReason.ReparsePoint && item.IsDirectory);

        var rootFake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        rootFake.AddFolder(Root);
        rootFake.DirectoryErrors[Root] = new StorageDirectoryRejectedException(
            StorageSkipReason.ReparsePoint,
            FolderScopeRejectionReason.ReparsePoint,
            "root replaced");
        var rootService = new StorageAnalysisService(rootFake, new FakeClock());

        var rootResult = await rootService.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Inaccessible, rootResult.Outcome);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, rootResult.RejectionReason);
        Assert.Empty(rootResult.Files);
        Assert.Equal(1, rootResult.SkippedCounts[StorageSkipReason.ReparsePoint]);
    }

    [Fact]
    public async Task Scan_CapsStoredSkippedItemsButKeepsCompleteCounts()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        for (var index = 0; index < StorageAnalysisService.MaximumStoredSkippedItems + 5; index++)
        {
            fake.AddEntryOnly($"{Root}\\offline{index}.dat", StorageEntryKind.File, offline: true, sizeHint: 10);
        }

        var service = new StorageAnalysisService(fake, new FakeClock());
        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Empty(result.Files);
        Assert.Equal(StorageAnalysisService.MaximumStoredSkippedItems + 5, result.SkippedTotalCount);
        Assert.Equal(StorageAnalysisService.MaximumStoredSkippedItems, result.SkippedItems.Count);
        Assert.True(result.SkippedListTruncated);
        Assert.Equal(StorageAnalysisService.MaximumStoredSkippedItems + 5, result.SkippedCounts[StorageSkipReason.OfflinePlaceholder]);
    }

    [Fact]
    public async Task Scan_SkipsEntryOutsideScopeAsInvalidEntry()
    {
        var fake = new FakeStorageFileSystem { RootProbe = FixedProbe() };
        fake.AddFolder(Root);
        fake.EnumerateHandler = (directory, _) =>
        [
            new StorageEntry(
                "C:\\Other\\escape.txt",
                "escape.txt",
                StorageEntryKind.File,
                false,
                false,
                10,
                DateTimeOffset.Parse("2026-01-01T00:00:00Z")),
        ];
        var service = new StorageAnalysisService(fake, new FakeClock());

        var result = await service.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Partial, result.Outcome);
        Assert.Empty(result.Files);
        Assert.Equal(0, fake.MetadataReadCount);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.InvalidEntry]);
    }

    private static StorageRootProbe FixedProbe() => new(
        Exists: true,
        IsDirectory: true,
        LocationKind: StorageLocationKind.FixedDrive,
        IsReparsePoint: false,
        IsOfflinePlaceholder: false,
        IsProtectedLocation: false);
}
