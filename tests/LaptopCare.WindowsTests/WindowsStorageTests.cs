using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;
using LaptopCare.Windows;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class WindowsStorageTests
{
    [Fact]
    public async Task ScanFixture_JunctionLoopIsSkippedAndRejectedAsRoot()
    {
        using var fixture = new TempFixture();
        var sub = WindowsPath.Combine(fixture.Root, "Sub");
        var junction = WindowsPath.Combine(fixture.Root, "Loop");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(sub));
        File.WriteAllBytes(WindowsPath.ToExtendedPath(WindowsPath.Combine(sub, "inside.txt")), new byte[64]);
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(junction));
        TestNative.CreateJunction(junction, fixture.Root);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var rootValidation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(rootValidation.IsValid);

        var junctionValidation = await scopeService.ValidateAsync(junction, [], CancellationToken.None);
        Assert.False(junctionValidation.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, junctionValidation.Reason);

        var service = new StorageAnalysisService(fileSystem, new SystemClock());
        var result = await service.ScanAsync(
            new StorageScanRequest(rootValidation.NormalizedPath, rootValidation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.Equal("inside.txt", file.Name);
        Assert.NotNull(file.Identity);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ReparsePoint]);
        Assert.Contains(result.SkippedItems, item => item.FullPath == junction && item.IsDirectory && item.Reason == StorageSkipReason.ReparsePoint);
        Assert.Equal(2, result.Totals.DirectoryCount);
    }

    [Fact]
    public async Task ScanFixture_HardLinksAreDeduplicatedByVolumeAndFileId()
    {
        using var fixture = new TempFixture();
        var original = WindowsPath.Combine(fixture.Root, "original.bin");
        var link = WindowsPath.Combine(fixture.Root, "hardlink.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(original), new byte[1234]);
        TestNative.CreateHardLink(link, original);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.NotNull(file.Identity);
        Assert.Equal(1234, file.LogicalBytes);
        Assert.Equal(1234, result.Totals.LogicalBytes);
        Assert.Equal(1, result.Totals.DeduplicatedFileCount);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.DuplicateIdentity]);
    }

    [Fact]
    public async Task ScanFixture_HandlesUnicodeNamesAndLongPaths()
    {
        using var fixture = new TempFixture();
        var unicodeFolder = WindowsPath.Combine(fixture.Root, "café-日本語-😀");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(unicodeFolder));
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(unicodeFolder, "résumé-数据.txt")),
            new byte[12]);

        var longFolder = fixture.Root;
        for (var index = 0; index < 5; index++)
        {
            longFolder = WindowsPath.Combine(longFolder, $"long-segment-{index}-{new string('x', 48)}");
            Directory.CreateDirectory(WindowsPath.ToExtendedPath(longFolder));
        }

        var longFile = WindowsPath.Combine(longFolder, "long-file.txt");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(longFile), new byte[20]);
        Assert.True(longFile.Length > 260);

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        Assert.Equal(2, result.Files.Count);
        Assert.Contains(result.Files, file => file.Name == "résumé-数据.txt" && file.LogicalBytes == 12);
        var longEntry = Assert.Single(result.Files, file => file.Name == "long-file.txt");
        Assert.True(longEntry.FullPath.Length > 260);
        Assert.NotEmpty(longEntry.RelativePath);
        Assert.Equal(32, result.Totals.LogicalBytes);
    }

    [Fact]
    public async Task ScanFixture_ReportsSparseLogicalAndAllocatedSizesSeparately()
    {
        using var fixture = new TempFixture();
        var sparsePath = WindowsPath.Combine(fixture.Root, "sparse.bin");
        using (var stream = new FileStream(
                   WindowsPath.ToExtendedPath(sparsePath),
                   FileMode.CreateNew,
                   FileAccess.Write,
                   FileShare.None))
        {
            TestNative.SetSparse(stream.SafeFileHandle);
            stream.SetLength(1024 * 1024);
            stream.WriteByte(7);
            stream.Flush(flushToDisk: true);
        }

        var fileSystem = new WindowsStorageFileSystem();
        var scopeService = new FolderScopeService(fileSystem);
        var validation = await scopeService.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.Equal(1024 * 1024, file.LogicalBytes);
        Assert.NotNull(file.AllocatedBytes);
        Assert.True(file.AllocatedBytes!.Value < file.LogicalBytes);
        Assert.Equal(file.LogicalBytes, result.Totals.LogicalBytes);
        Assert.Equal(file.AllocatedBytes, result.Totals.AllocatedBytes);
    }

    [Fact]
    public void ReadFileMetadata_DetectsAFileChangedAfterEnumeration()
    {
        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "changing.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), new byte[10]);
        var fileSystem = new WindowsStorageFileSystem();
        var entry = new StorageEntry(
            path,
            "changing.bin",
            StorageEntryKind.File,
            IsReparsePoint: false,
            IsOfflinePlaceholder: false,
            SizeHint: 5,
            LastWriteTimeHintUtc: null);

        Assert.Throws<StorageFileChangedException>(
            () => fileSystem.ReadFileMetadata(entry, CancellationToken.None));
    }

    [Fact]
    public void PlaceholderAttributes_AreClassifiedWithoutOpeningUserCloudFiles()
    {
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.Offline));
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes((FileAttributes)0x00040000));
        Assert.True(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes((FileAttributes)0x00400000));
        Assert.False(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.Normal));
        Assert.False(WindowsStorageFileSystem.IsOfflinePlaceholderAttributes(FileAttributes.ReparsePoint));
        Assert.True(WindowsStorageFileSystem.IsReparsePointAttributes(FileAttributes.ReparsePoint));
        Assert.False(WindowsStorageFileSystem.IsReparsePointAttributes(FileAttributes.Normal));

        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "plain.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), [1, 2, 3]);
        var fileSystem = new WindowsStorageFileSystem();
        var entry = Assert.Single(fileSystem.Enumerate(fixture.Root, CancellationToken.None));
        Assert.False(entry.IsOfflinePlaceholder);
        Assert.False(entry.IsReparsePoint);

        var metadata = fileSystem.ReadFileMetadata(entry, CancellationToken.None);
        Assert.Equal(3, metadata.LogicalBytes);
        Assert.NotNull(metadata.Identity);
    }

    [Fact]
    public async Task Scope_RejectsProtectedSystemDirectory()
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.True(WindowsPath.TryNormalizeLocalPath(windowsDirectory, out var normalized));
        var service = new FolderScopeService(new WindowsStorageFileSystem());

        var validation = await service.ValidateAsync(normalized, [], CancellationToken.None);

        Assert.False(validation.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ProtectedLocation, validation.Reason);
    }

    [Fact]
    public async Task FolderPresenter_RejectsUntrustedAndMissingPathsWithoutOpeningExplorer()
    {
        var presenter = new WindowsFolderPresenter();

        var network = await presenter.ShowInExplorerAsync("\\\\server\\share\\file.txt", CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, network.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, network.ErrorCategory);

        var relative = await presenter.ShowInExplorerAsync("relative\\file.txt", CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, relative.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, relative.ErrorCategory);

        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var protectedPath = Path.Combine(windowsDirectory, "win.ini");
        var protectedResult = await presenter.ShowInExplorerAsync(protectedPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, protectedResult.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, protectedResult.ErrorCategory);

        using var fixture = new TempFixture();
        var directoryPath = WindowsPath.Combine(fixture.Root, "Folder");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(directoryPath));
        var directoryResult = await presenter.ShowInExplorerAsync(directoryPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, directoryResult.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, directoryResult.ErrorCategory);

        var missingPath = WindowsPath.Combine(fixture.Root, "missing.txt");
        var missing = await presenter.ShowInExplorerAsync(missingPath, CancellationToken.None);
        Assert.Equal(LaunchStatus.Unavailable, missing.Status);
        Assert.Equal(ErrorCategory.NotFound, missing.ErrorCategory);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = await presenter.ShowInExplorerAsync(missingPath, cts.Token);
        Assert.Equal(LaunchStatus.Failed, cancelled.Status);
        Assert.Equal(ErrorCategory.Cancelled, cancelled.ErrorCategory);
    }

    [Fact]
    public async Task Scope_RejectsChildBeneathJunctionAndNestedAncestorJunction()
    {
        using var fixture = new TempFixture();
        var allowed = WindowsPath.Combine(fixture.Root, "Allowed");
        var outside = WindowsPath.Combine(fixture.Root, "Outside");
        var allowedChild = WindowsPath.Combine(allowed, "Child");
        var outsideChild = WindowsPath.Combine(outside, "Child");
        var safe = WindowsPath.Combine(allowed, "Safe");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(allowedChild));
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(outsideChild));
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(safe));
        var alias = WindowsPath.Combine(allowed, "Alias");
        var nestedAlias = WindowsPath.Combine(safe, "NestedAlias");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(alias));
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(nestedAlias));
        TestNative.CreateJunction(alias, outside);
        TestNative.CreateJunction(nestedAlias, outside);

        var service = new FolderScopeService(new WindowsStorageFileSystem());

        var directChild = await service.ValidateAsync(WindowsPath.Combine(alias, "Child"), [], CancellationToken.None);
        Assert.False(directChild.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, directChild.Reason);

        var nestedChild = await service.ValidateAsync(WindowsPath.Combine(nestedAlias, "Child"), [], CancellationToken.None);
        Assert.False(nestedChild.IsValid);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, nestedChild.Reason);

        var normal = await service.ValidateAsync(allowed, [], CancellationToken.None);
        Assert.True(normal.IsValid);
    }

    [Fact]
    public async Task Scan_QueuedDirectoryReplacedByJunctionDoesNotExposeOutsideFiles()
    {
        using var fixture = new TempFixture();
        using var outsideFixture = new TempFixture();
        var queue = WindowsPath.Combine(fixture.Root, "Queue");
        var keep = WindowsPath.Combine(fixture.Root, "keep.txt");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(queue));
        File.WriteAllBytes(WindowsPath.ToExtendedPath(keep), [1, 2, 3]);
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(outsideFixture.Root, "secret.txt")),
            new byte[64]);
        var swapped = 0;
        var wrapper = new MutatingStorageFileSystem(new WindowsStorageFileSystem())
        {
            BeforeEnumerate = directory =>
            {
                if (WindowsPath.IsSamePath(directory, queue) && Interlocked.Exchange(ref swapped, 1) == 0)
                {
                    Directory.Delete(WindowsPath.ToExtendedPath(queue), recursive: false);
                    Directory.CreateDirectory(WindowsPath.ToExtendedPath(queue));
                    TestNative.CreateJunction(queue, outsideFixture.Root);
                }
            },
        };
        var service = new StorageAnalysisService(wrapper, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(fixture.Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
        var file = Assert.Single(result.Files);
        Assert.Equal("keep.txt", file.Name);
        Assert.DoesNotContain(result.Files, candidate => candidate.Name == "secret.txt");
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ReparsePoint]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == queue && item.Reason == StorageSkipReason.ReparsePoint && item.IsDirectory);
    }

    [Fact]
    public async Task Scan_RootReplacedByJunctionAfterValidationIsInaccessible()
    {
        using var fixture = new TempFixture();
        using var outsideFixture = new TempFixture();
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(outsideFixture.Root, "secret.txt")),
            new byte[32]);
        var swapped = 0;
        var wrapper = new MutatingStorageFileSystem(new WindowsStorageFileSystem())
        {
            AfterInspectRoot = root =>
            {
                if (WindowsPath.IsSamePath(root, fixture.Root) && Interlocked.Exchange(ref swapped, 1) == 0)
                {
                    Directory.Delete(WindowsPath.ToExtendedPath(fixture.Root), recursive: false);
                    Directory.CreateDirectory(WindowsPath.ToExtendedPath(fixture.Root));
                    TestNative.CreateJunction(fixture.Root, outsideFixture.Root);
                }
            },
        };
        var service = new StorageAnalysisService(wrapper, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(fixture.Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Inaccessible, result.Outcome);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, result.RejectionReason);
        Assert.Empty(result.Files);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == fixture.Root && item.Reason == StorageSkipReason.ReparsePoint && item.IsDirectory);
    }

    [Fact]
    public async Task Scan_FileReplacedByJunctionIsSkippedWithoutReadingTarget()
    {
        using var fixture = new TempFixture();
        using var outsideFixture = new TempFixture();
        var file = WindowsPath.Combine(fixture.Root, "file.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(file), new byte[16]);
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(outsideFixture.Root, "secret.txt")),
            new byte[64]);
        var swapped = 0;
        var wrapper = new MutatingStorageFileSystem(new WindowsStorageFileSystem())
        {
            BeforeMetadata = entry =>
            {
                if (WindowsPath.IsSamePath(entry.FullPath, file) && Interlocked.Exchange(ref swapped, 1) == 0)
                {
                    File.Delete(WindowsPath.ToExtendedPath(file));
                    Directory.CreateDirectory(WindowsPath.ToExtendedPath(file));
                    TestNative.CreateJunction(file, outsideFixture.Root);
                }
            },
        };
        var service = new StorageAnalysisService(wrapper, new SystemClock());

        var result = await service.ScanAsync(
            new StorageScanRequest(fixture.Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(StorageScanOutcome.Partial, result.Outcome);
        Assert.Empty(result.Files);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ChangedDuringScan]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == file && item.Reason == StorageSkipReason.ChangedDuringScan && !item.IsDirectory);
    }

    [Fact]
    public async Task FolderPresenter_RejectsFileBeneathJunctionWithoutOpeningExplorer()
    {
        using var fixture = new TempFixture();
        var allowed = WindowsPath.Combine(fixture.Root, "Allowed");
        var outside = WindowsPath.Combine(fixture.Root, "Outside");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(allowed));
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(outside));
        var target = WindowsPath.Combine(outside, "target.txt");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(target), [1, 2, 3]);
        var alias = WindowsPath.Combine(allowed, "Alias");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(alias));
        TestNative.CreateJunction(alias, outside);

        var presenter = new WindowsFolderPresenter();
        var result = await presenter.ShowInExplorerAsync(WindowsPath.Combine(alias, "target.txt"), CancellationToken.None);

        Assert.Equal(LaunchStatus.Blocked, result.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, result.ErrorCategory);
    }

    [Fact]
    public void InspectRoot_HonoursCancellation()
    {
        using var fixture = new TempFixture();
        var fileSystem = new WindowsStorageFileSystem();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => fileSystem.InspectRoot(fixture.Root, cts.Token));
    }

    [Fact]
    public async Task DuplicateFixture_FindsIdenticalAndEmptyFilesButNotHardLinks()
    {
        using var fixture = new TempFixture();
        var content = Enumerable.Range(0, 64).Select(index => (byte)index).ToArray();
        var a = WindowsPath.Combine(fixture.Root, "a.bin");
        var nested = WindowsPath.Combine(fixture.Root, "nested");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(nested));
        var b = WindowsPath.Combine(nested, "b.bin");
        var different = WindowsPath.Combine(fixture.Root, "different.bin");
        var empty1 = WindowsPath.Combine(fixture.Root, "empty1.bin");
        var empty2 = WindowsPath.Combine(fixture.Root, "empty2.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(a), content);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(b), content);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(different), content.Reverse().ToArray());
        File.WriteAllBytes(WindowsPath.ToExtendedPath(empty1), []);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(empty2), []);
        TestNative.CreateHardLink(WindowsPath.Combine(fixture.Root, "a-hardlink.bin"), a);

        var fileSystem = new WindowsStorageFileSystem();
        var scope = new FolderScopeService(fileSystem);
        var validation = await scope.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var clock = new SystemClock();
        var analysis = new StorageAnalysisService(fileSystem, clock);
        var duplicates = new DuplicateDiscoveryService(
            fileSystem,
            analysis,
            fileSystem,
            new Sha256FileHashProvider(),
            clock);

        var result = await duplicates.DiscoverAsync(
            new DuplicateDiscoveryRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(2, result.Groups.Count);
        var contentGroup = Assert.Single(result.Groups, group => group.LogicalBytes > 0);
        Assert.Equal(DuplicateComparisonStatus.ConfirmedIdentical, contentGroup.ComparisonStatus);
        Assert.Equal(2, contentGroup.Files.Count);
        Assert.Equal(2, contentGroup.Files.Select(file => file.Identity).Distinct().Count());
        Assert.Contains(contentGroup.Files, file => file.Name == "b.bin");
        Assert.DoesNotContain(contentGroup.Files, file => file.Name == "different.bin");
        Assert.Single(contentGroup.Files, file => file.Name is "a.bin" or "a-hardlink.bin");
        var emptyGroup = Assert.Single(result.Groups, group => group.LogicalBytes == 0);
        Assert.Equal(DuplicateComparisonStatus.ConfirmedEmpty, emptyGroup.ComparisonStatus);
        Assert.Equal(2, emptyGroup.Files.Count);
        Assert.Equal(1, result.Scan.Totals.DeduplicatedFileCount);
        Assert.Equal(1, result.Scan.SkippedCounts[StorageSkipReason.DuplicateIdentity]);
    }

    [Fact]
    public async Task ContentReader_ValidatesIdentityScopeAndShareMode()
    {
        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "safe.bin");
        var content = new byte[] { 1, 2, 3, 4, 5 };
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), content);
        var fileSystem = new WindowsStorageFileSystem();
        var scan = await ScanFixtureAsync(fixture, fileSystem);
        var file = Assert.Single(scan.Files);

        using (var stream = fileSystem.OpenContent(file, fixture.Root, CancellationToken.None))
        {
            var buffer = new byte[content.Length];
            stream.Content.ReadExactly(buffer);
            Assert.Equal(content, buffer);
            stream.VerifyUnchanged();
            Assert.ThrowsAny<IOException>(() =>
            {
                using var writer = new FileStream(
                    WindowsPath.ToExtendedPath(path),
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.ReadWrite);
            });
        }

        using (var writer = new FileStream(
                   WindowsPath.ToExtendedPath(path),
                   FileMode.Open,
                   FileAccess.Write,
                   FileShare.ReadWrite))
        {
            writer.WriteByte(9);
        }

        var wrongIdentity = file with { Identity = new FileIdentity(1234, 56, 789) };
        Assert.Throws<StorageFileChangedException>(
            () => fileSystem.OpenContent(wrongIdentity, fixture.Root, CancellationToken.None));

        var outsideRoot = WindowsPath.Combine(fixture.Root, "Other");
        var outside = Assert.Throws<StorageFileContentRejectedException>(
            () => fileSystem.OpenContent(file, outsideRoot, CancellationToken.None));
        Assert.Equal(StorageSkipReason.InvalidEntry, outside.Reason);

        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var protectedFile = file with { FullPath = WindowsPath.Combine(windowsDirectory, "win.ini") };
        var protectedError = Assert.Throws<StorageFileContentRejectedException>(
            () => fileSystem.OpenContent(protectedFile, windowsDirectory, CancellationToken.None));
        Assert.Equal(StorageSkipReason.ProtectedLocation, protectedError.Reason);
    }

    [Fact]
    public void ContentReader_RejectsAncestorJunctionWithoutReadingTarget()
    {
        using var fixture = new TempFixture();
        using var outsideFixture = new TempFixture();
        var allowed = WindowsPath.Combine(fixture.Root, "Allowed");
        var alias = WindowsPath.Combine(allowed, "Alias");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(alias));
        var target = WindowsPath.Combine(outsideFixture.Root, "target.txt");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(target), [1, 2, 3]);
        TestNative.CreateJunction(alias, outsideFixture.Root);

        var fileSystem = new WindowsStorageFileSystem();
        var expected = new ScannedFile(
            WindowsPath.Combine(alias, "target.txt"),
            "Alias",
            "target.txt",
            ".txt",
            3,
            3,
            DateTimeOffset.UtcNow,
            new FileIdentity(1, 0, 1));

        var error = Assert.Throws<StorageFileContentRejectedException>(
            () => fileSystem.OpenContent(expected, allowed, CancellationToken.None));
        Assert.Equal(StorageSkipReason.ReparsePoint, error.Reason);
    }

    [Fact]
    public async Task ContentReader_RejectsReplacedFileAndReplacedDirectoryJunction()
    {
        using var fixture = new TempFixture();
        using var outsideFixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "file.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), [1, 2, 3, 4]);
        var fileSystem = new WindowsStorageFileSystem();
        var scan = await ScanFixtureAsync(fixture, fileSystem);
        var scanned = Assert.Single(scan.Files);

        File.Delete(WindowsPath.ToExtendedPath(path));
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), [4, 3, 2, 1]);
        Assert.Throws<StorageFileChangedException>(
            () => fileSystem.OpenContent(scanned, fixture.Root, CancellationToken.None));

        var folder = WindowsPath.Combine(fixture.Root, "Folder");
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(folder));
        var nestedFile = WindowsPath.Combine(folder, "target.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(nestedFile), [5, 6, 7, 8]);
        var nestedScan = await ScanFixtureAsync(fixture, fileSystem);
        var nestedScanned = Assert.Single(nestedScan.Files, file => file.Name == "target.bin");
        Directory.Delete(WindowsPath.ToExtendedPath(folder), recursive: true);
        Directory.CreateDirectory(WindowsPath.ToExtendedPath(folder));
        File.WriteAllBytes(
            WindowsPath.ToExtendedPath(WindowsPath.Combine(outsideFixture.Root, "target.bin")),
            [8, 7, 6, 5]);
        TestNative.CreateJunction(folder, outsideFixture.Root);

        var replacedDirectory = Assert.Throws<StorageFileContentRejectedException>(
            () => fileSystem.OpenContent(nestedScanned, fixture.Root, CancellationToken.None));
        Assert.Equal(StorageSkipReason.ReparsePoint, replacedDirectory.Reason);
    }

    [Fact]
    public async Task ContentReader_BlocksOpenWhileWriterHandleIsOpen()
    {
        using var fixture = new TempFixture();
        var path = WindowsPath.Combine(fixture.Root, "changing.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(path), Enumerable.Repeat((byte)1, 16).ToArray());
        var fileSystem = new WindowsStorageFileSystem();
        var scan = await ScanFixtureAsync(fixture, fileSystem);
        var scanned = Assert.Single(scan.Files);

        using (var writer = new FileStream(
                   WindowsPath.ToExtendedPath(path),
                   FileMode.Open,
                   FileAccess.ReadWrite,
                   FileShare.ReadWrite))
        {
            Assert.ThrowsAny<IOException>(
                () => fileSystem.OpenContent(scanned, fixture.Root, CancellationToken.None));
            Assert.Equal(16, writer.Length);
        }

        using var content = fileSystem.OpenContent(scanned, fixture.Root, CancellationToken.None);
        content.VerifyUnchanged();
    }

    [Fact]
    public async Task DuplicateFixture_FileReplacedBeforeContentReadIsSkipped()
    {
        using var fixture = new TempFixture();
        var a = WindowsPath.Combine(fixture.Root, "a.bin");
        var b = WindowsPath.Combine(fixture.Root, "b.bin");
        File.WriteAllBytes(WindowsPath.ToExtendedPath(a), [7, 7, 7, 7]);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(b), [7, 7, 7, 7]);
        var real = new WindowsStorageFileSystem();
        var swapped = 0;
        var wrapper = new MutatingContentFileSystem(real)
        {
            BeforeOpenContent = file =>
            {
                if (file.Name == "b.bin" && Interlocked.Exchange(ref swapped, 1) == 0)
                {
                    File.Delete(WindowsPath.ToExtendedPath(b));
                    File.WriteAllBytes(WindowsPath.ToExtendedPath(b), [8, 8, 8, 8]);
                }
            },
        };
        var scope = new FolderScopeService(wrapper);
        var validation = await scope.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var clock = new SystemClock();
        var analysis = new StorageAnalysisService(wrapper, clock);
        var duplicates = new DuplicateDiscoveryService(
            wrapper,
            analysis,
            wrapper,
            new Sha256FileHashProvider(),
            clock);

        var result = await duplicates.DiscoverAsync(
            new DuplicateDiscoveryRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Partial, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ChangedDuringScan]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == b && item.Reason == StorageSkipReason.ChangedDuringScan);
    }

    [Fact]
    public async Task DuplicateRevalidationFixture_PassesUnchangedReleasesHandlesAndRejectsMissingFile()
    {
        using var fixture = new TempFixture();
        var a = WindowsPath.Combine(fixture.Root, "a.bin");
        var b = WindowsPath.Combine(fixture.Root, "b.bin");
        var content = Enumerable.Range(0, 128).Select(index => (byte)index).ToArray();
        File.WriteAllBytes(WindowsPath.ToExtendedPath(a), content);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(b), content.ToArray());
        var fileSystem = new WindowsStorageFileSystem();
        var clock = new SystemClock();
        var analysis = new StorageAnalysisService(fileSystem, clock);
        var duplicates = new DuplicateDiscoveryService(
            fileSystem,
            analysis,
            fileSystem,
            new Sha256FileHashProvider(),
            clock);
        var scope = new FolderScopeService(fileSystem);
        var validation = await scope.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var discovery = await duplicates.DiscoverAsync(
            new DuplicateDiscoveryRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);
        Assert.Equal(DuplicateDiscoveryOutcome.Complete, discovery.Outcome);
        var group = Assert.Single(discovery.Groups);
        var candidate = Assert.Single(group.Files, file => file.Name == "a.bin");
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(discovery);
        var plan = session.Current!;
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(group.Index, candidate, true));
        var revalidation = new DuplicateProposalRevalidationService(fileSystem, analysis, fileSystem, clock);

        var passed = await revalidation.RevalidateAsync(plan, CancellationToken.None);
        var passedGroup = Assert.Single(passed.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Passed, passed.Outcome);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Passed, passedGroup.Outcome);
        Assert.Equal(1, plan.SelectedCount);

        // Handles must be released before a delete can succeed.
        File.Delete(WindowsPath.ToExtendedPath(a));
        var missing = await revalidation.RevalidateAsync(plan, CancellationToken.None);
        var missingGroup = Assert.Single(missing.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, missing.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.Missing, missingGroup.FailureReason);
        Assert.Equal(DuplicateRevalidationRole.ProposedCandidate, missingGroup.FailedRole);
        Assert.Equal(a, missingGroup.FailedPath);
        Assert.Equal(1, plan.SelectedCount);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(a), content);
    }

    [Fact]
    public async Task DuplicateRevalidationFixture_RejectsChangedComparisonCopy()
    {
        using var fixture = new TempFixture();
        var a = WindowsPath.Combine(fixture.Root, "a.bin");
        var b = WindowsPath.Combine(fixture.Root, "b.bin");
        var content = Enumerable.Repeat((byte)5, 256).ToArray();
        File.WriteAllBytes(WindowsPath.ToExtendedPath(a), content);
        File.WriteAllBytes(WindowsPath.ToExtendedPath(b), content.ToArray());
        var fileSystem = new WindowsStorageFileSystem();
        var clock = new SystemClock();
        var analysis = new StorageAnalysisService(fileSystem, clock);
        var duplicates = new DuplicateDiscoveryService(
            fileSystem,
            analysis,
            fileSystem,
            new Sha256FileHashProvider(),
            clock);
        var scope = new FolderScopeService(fileSystem);
        var validation = await scope.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var discovery = await duplicates.DiscoverAsync(
            new DuplicateDiscoveryRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);
        var group = Assert.Single(discovery.Groups);
        var candidate = Assert.Single(group.Files, file => file.Name == "a.bin");
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(discovery);
        var plan = session.Current!;
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(group.Index, candidate, true));
        var revalidation = new DuplicateProposalRevalidationService(fileSystem, analysis, fileSystem, clock);

        var original = await revalidation.RevalidateAsync(plan, CancellationToken.None);
        Assert.Equal(DuplicateRevalidationOutcome.Passed, original.Outcome);

        // Change the unselected comparison copy with the same length but different bytes.
        File.WriteAllBytes(WindowsPath.ToExtendedPath(b), content.Reverse().ToArray());
        var changed = await revalidation.RevalidateAsync(plan, CancellationToken.None);
        var changedGroup = Assert.Single(changed.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, changed.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.ChangedOrReplaced, changedGroup.FailureReason);
        Assert.Equal(DuplicateRevalidationRole.UnselectedComparisonCopy, changedGroup.FailedRole);
        Assert.Equal(b, changedGroup.FailedPath);
        Assert.Equal(1, plan.SelectedCount);
    }

    private static async Task<StorageScanResult> ScanFixtureAsync(TempFixture fixture, IStorageFileSystem fileSystem)
    {
        var scope = new FolderScopeService(fileSystem);
        var validation = await scope.ValidateAsync(fixture.Root, [], CancellationToken.None);
        Assert.True(validation.IsValid);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());
        return await service.ScanAsync(
            new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);
    }

    private sealed class MutatingContentFileSystem : IStorageFileSystem, IStorageContentReader
    {
        private readonly IStorageFileSystem _inner;
        private readonly IStorageContentReader _contentReader;

        public MutatingContentFileSystem(WindowsStorageFileSystem inner)
        {
            _inner = inner;
            _contentReader = inner;
        }

        public Action<ScannedFile>? BeforeOpenContent { get; set; }

        public StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken) =>
            _inner.InspectRoot(normalizedPath, cancellationToken);

        public IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken) =>
            _inner.Enumerate(normalizedDirectory, cancellationToken);

        public StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken) =>
            _inner.ReadFileMetadata(entry, cancellationToken);

        public bool IsProtectedLocation(string normalizedPath) =>
            _inner.IsProtectedLocation(normalizedPath);

        public IStorageContentStream OpenContent(
            ScannedFile expectedFile,
            string rootPath,
            CancellationToken cancellationToken)
        {
            BeforeOpenContent?.Invoke(expectedFile);
            return _contentReader.OpenContent(expectedFile, rootPath, cancellationToken);
        }
    }

    private sealed class MutatingStorageFileSystem : IStorageFileSystem
    {
        private readonly IStorageFileSystem _inner;

        public MutatingStorageFileSystem(IStorageFileSystem inner)
        {
            _inner = inner;
        }

        public Action<string>? AfterInspectRoot { get; set; }

        public Action<string>? BeforeEnumerate { get; set; }

        public Action<StorageEntry>? BeforeMetadata { get; set; }

        public StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken)
        {
            var probe = _inner.InspectRoot(normalizedPath, cancellationToken);
            AfterInspectRoot?.Invoke(normalizedPath);
            return probe;
        }

        public IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken)
        {
            BeforeEnumerate?.Invoke(normalizedDirectory);
            return _inner.Enumerate(normalizedDirectory, cancellationToken);
        }

        public StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken)
        {
            BeforeMetadata?.Invoke(entry);
            return _inner.ReadFileMetadata(entry, cancellationToken);
        }

        public bool IsProtectedLocation(string normalizedPath) =>
            _inner.IsProtectedLocation(normalizedPath);
    }

    private sealed class TempFixture : IDisposable
    {
        public TempFixture()
        {
            var rawRoot = Path.Combine(Path.GetTempPath(), "LaptopCareTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(rawRoot);
            if (!WindowsPath.TryNormalizeLocalPath(rawRoot, out var normalized))
            {
                throw new InvalidOperationException("The test temp path is not a local drive path.");
            }

            Root = normalized;
        }

        public string Root { get; }

        public void Dispose()
        {
            var extended = WindowsPath.ToExtendedPath(Root);
            if (!Directory.Exists(extended))
            {
                return;
            }

            var attributes = File.GetAttributes(extended);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                TestNative.RemoveDirectory(Root);
                return;
            }

            DeleteContents(Root);
            Directory.Delete(extended, recursive: false);
        }

        private static void DeleteContents(string normalizedDirectory)
        {
            var extendedDirectory = WindowsPath.ToExtendedPath(normalizedDirectory);
            foreach (var rawEntry in Directory.EnumerateFileSystemEntries(extendedDirectory))
            {
                var entry = WindowsPath.StripExtendedPrefix(rawEntry);
                var attributes = File.GetAttributes(rawEntry);
                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (isDirectory)
                    {
                        TestNative.RemoveDirectory(entry);
                    }
                    else
                    {
                        File.Delete(rawEntry);
                    }

                    continue;
                }

                if (isDirectory)
                {
                    DeleteContents(entry);
                    Directory.Delete(WindowsPath.ToExtendedPath(entry), recursive: false);
                }
                else
                {
                    File.SetAttributes(rawEntry, FileAttributes.Normal);
                    File.Delete(rawEntry);
                }
            }
        }
    }

    private static class TestNative
    {
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareReadWriteDelete = 0x7;
        private const uint OpenExisting = 3;
        private const uint FileFlagBackupSemantics = 0x02000000;
        private const uint FileFlagOpenReparsePoint = 0x00200000;
        private const uint FsctlSetReparsePoint = 0x000900A4;
        private const uint FsctlSetSparse = 0x000900C4;
        private const uint IoReparseTagMountPoint = 0xA0000003;

        public static void CreateJunction(string junctionPath, string targetPath)
        {
            var junction = WindowsPath.TryNormalizeLocalPath(junctionPath, out var normalizedJunction)
                ? normalizedJunction
                : junctionPath;
            var target = WindowsPath.TryNormalizeLocalPath(targetPath, out var normalizedTarget)
                ? normalizedTarget
                : targetPath;

            using var handle = CreateFileW(
                WindowsPath.ToExtendedPath(junction),
                GenericWrite,
                FileShareReadWriteDelete,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
            var print = Encoding.Unicode.GetBytes(target);
            var reparseDataLength = 8 + substitute.Length + 2 + print.Length + 2;
            var totalLength = 8 + reparseDataLength;
            var buffer = Marshal.AllocHGlobal(totalLength);
            try
            {
                Marshal.Copy(new byte[totalLength], 0, buffer, totalLength);
                Marshal.WriteInt32(buffer, 0, unchecked((int)IoReparseTagMountPoint));
                Marshal.WriteInt16(buffer, 4, (short)reparseDataLength);
                Marshal.WriteInt16(buffer, 6, 0);
                Marshal.WriteInt16(buffer, 8, 0);
                Marshal.WriteInt16(buffer, 10, (short)substitute.Length);
                Marshal.WriteInt16(buffer, 12, (short)(substitute.Length + 2));
                Marshal.WriteInt16(buffer, 14, (short)print.Length);
                Marshal.Copy(substitute, 0, IntPtr.Add(buffer, 16), substitute.Length);
                Marshal.Copy(print, 0, IntPtr.Add(buffer, 16 + substitute.Length + 2), print.Length);

                if (!DeviceIoControl(
                        handle,
                        FsctlSetReparsePoint,
                        buffer,
                        (uint)totalLength,
                        IntPtr.Zero,
                        0,
                        out _,
                        IntPtr.Zero))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public static void CreateHardLink(string linkPath, string existingPath)
        {
            if (!CreateHardLinkW(linkPath, existingPath, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void RemoveDirectory(string normalizedPath)
        {
            if (!RemoveDirectoryW(WindowsPath.ToExtendedPath(normalizedPath)))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        public static void SetSparse(SafeFileHandle handle)
        {
            if (!DeviceIoControl(
                    handle,
                    FsctlSetSparse,
                    IntPtr.Zero,
                    0,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            uint nInBufferSize,
            IntPtr lpOutBuffer,
            uint nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLinkW(
            string lpFileName,
            string lpExistingFileName,
            IntPtr lpSecurityAttributes);
    }
}
