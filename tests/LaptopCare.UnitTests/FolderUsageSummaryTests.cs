using LaptopCare.Core.Storage;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class FolderUsageSummaryTests
{
    private const string Root = "C:\\Scope";

    [Fact]
    public void Create_GroupsNestedFilesByImmediateChildFolderAndKeepsRootFilesSeparate()
    {
        var result = Result(
            File("Alpha", "a.txt", 100),
            File(@"Alpha\Nested", "b.txt", 200),
            File("Beta", "c.bin", 300),
            File("Gamma", "d.bin", 300),
            File(string.Empty, "root.txt", 50));

        var summary = FolderUsageSummary.Create(result);

        Assert.Equal(950, summary.RepresentedLogicalBytes);
        Assert.Equal(5, summary.IncludedFileCount);
        Assert.Equal(50, summary.RootLevelLogicalBytes);
        Assert.Equal(1, summary.RootLevelFileCount);
        Assert.Equal(["Alpha", "Beta", "Gamma"], summary.TopFolderGroups.Select(group => group.Name));
        var alpha = summary.TopFolderGroups[0];
        Assert.Equal(300, alpha.LogicalBytes);
        Assert.Equal(2, alpha.FileCount);
        Assert.Equal(300, summary.TopFolderGroups[1].LogicalBytes);
        Assert.Equal(300, summary.TopFolderGroups[2].LogicalBytes);
        Assert.False(summary.HasOtherFolders);
        Assert.Equal(0, summary.OtherFoldersLogicalBytes);
        Assert.Equal(0, summary.OtherFoldersFileCount);
        Assert.Equal(0, summary.OtherFoldersGroupCount);
        Assert.Equal(3, summary.TotalFolderGroupCount);
        Assert.Equal(FolderUsageSummary.DefaultMaximumFolderGroups, summary.MaximumFolderGroups);
    }

    [Fact]
    public void Create_LimitsLargestFoldersAndCombinesRemainderIntoOtherFolders()
    {
        var result = Result(
            File("A", "a.bin", 500),
            File("B", "b.bin", 400),
            File("C", "c1.bin", 200),
            File("C", "c2.bin", 100),
            File("D", "d.bin", 200),
            File("E", "e.bin", 100),
            File(string.Empty, "root.bin", 50));

        var summary = FolderUsageSummary.Create(result, maximumFolderGroups: 2);

        Assert.Equal(1550, summary.RepresentedLogicalBytes);
        Assert.Equal(7, summary.IncludedFileCount);
        Assert.Equal(["A", "B"], summary.TopFolderGroups.Select(group => group.Name));
        Assert.True(summary.HasOtherFolders);
        Assert.Equal(600, summary.OtherFoldersLogicalBytes);
        Assert.Equal(4, summary.OtherFoldersFileCount);
        Assert.Equal(3, summary.OtherFoldersGroupCount);
        Assert.Equal(5, summary.TotalFolderGroupCount);
        Assert.Equal(2, summary.MaximumFolderGroups);
        Assert.Equal(50, summary.RootLevelLogicalBytes);
        Assert.Equal(1, summary.RootLevelFileCount);
    }

    [Fact]
    public void Create_UsesDeterministicOrderForTiedFolderSizesAndCaseInsensitiveGrouping()
    {
        var forward = Result(
            File("zeta", "a.bin", 100),
            File("Alpha", "b.bin", 100),
            File("beta", "c.bin", 100),
            File("alpha", "d.bin", 100));
        var reverse = Result(
            File("alpha", "d.bin", 100),
            File("beta", "c.bin", 100),
            File("Alpha", "b.bin", 100),
            File("zeta", "a.bin", 100));

        var first = FolderUsageSummary.Create(forward, maximumFolderGroups: 2);
        var second = FolderUsageSummary.Create(reverse, maximumFolderGroups: 2);

        Assert.Equal(["Alpha", "beta"], first.TopFolderGroups.Select(group => group.Name));
        Assert.Equal(["Alpha", "beta"], second.TopFolderGroups.Select(group => group.Name));
        Assert.Equal(100, first.OtherFoldersLogicalBytes);
        Assert.Equal(1, first.OtherFoldersFileCount);
        Assert.Equal(1, first.OtherFoldersGroupCount);
        var merged = Assert.Single(first.TopFolderGroups, group => group.Name == "Alpha");
        Assert.Equal(200, merged.LogicalBytes);
        Assert.Equal(2, merged.FileCount);
    }

    [Fact]
    public void Create_HandlesEmptyAndZeroByteResults()
    {
        var empty = FolderUsageSummary.Create(Result());

        Assert.Equal(0, empty.RepresentedLogicalBytes);
        Assert.Equal(0, empty.IncludedFileCount);
        Assert.Empty(empty.TopFolderGroups);
        Assert.Equal(0, empty.RootLevelLogicalBytes);
        Assert.Equal(0, empty.RootLevelFileCount);
        Assert.False(empty.HasOtherFolders);
        Assert.Equal(0, empty.TotalFolderGroupCount);

        var zeroBytes = FolderUsageSummary.Create(Result(
            File("EmptyFolder", "empty.txt", 0),
            File(string.Empty, "root-empty.txt", 0)));

        Assert.Equal(0, zeroBytes.RepresentedLogicalBytes);
        Assert.Equal(2, zeroBytes.IncludedFileCount);
        var group = Assert.Single(zeroBytes.TopFolderGroups);
        Assert.Equal("EmptyFolder", group.Name);
        Assert.Equal(0, group.LogicalBytes);
        Assert.Equal(1, group.FileCount);
        Assert.Equal(0, zeroBytes.RootLevelLogicalBytes);
        Assert.Equal(1, zeroBytes.RootLevelFileCount);
        Assert.False(zeroBytes.HasOtherFolders);
    }

    [Theory]
    [InlineData(StorageScanOutcome.Partial)]
    [InlineData(StorageScanOutcome.Cancelled)]
    public void Create_CountsOnlyIncludedFilesAndLeavesSkippedItemsUnestimated(StorageScanOutcome outcome)
    {
        var skippedCounts = new Dictionary<StorageSkipReason, int>
        {
            [StorageSkipReason.PermissionDenied] = 2,
            [StorageSkipReason.DuplicateIdentity] = 3,
        };
        var result = Result(
            [
                File("Good", "g.bin", 100),
                File(string.Empty, "root.bin", 20),
            ],
            outcome,
            skippedCounts,
            skippedTotal: 5);

        var summary = FolderUsageSummary.Create(result);

        Assert.Equal(120, summary.RepresentedLogicalBytes);
        Assert.Equal(2, summary.IncludedFileCount);
        Assert.Equal("Good", Assert.Single(summary.TopFolderGroups).Name);
        Assert.Equal(100, summary.TopFolderGroups[0].LogicalBytes);
        Assert.Equal(20, summary.RootLevelLogicalBytes);
        Assert.Equal(1, summary.RootLevelFileCount);
        Assert.DoesNotContain(summary.TopFolderGroups, group => group.Name == "Skipped");
    }

    [Fact]
    public void Create_DoesNotCountFilesAlreadyDeduplicatedByTheScan()
    {
        var skippedCounts = new Dictionary<StorageSkipReason, int>
        {
            [StorageSkipReason.DuplicateIdentity] = 1,
        };
        var result = Result(
            [
                File("Folder", "kept.bin", 300),
                File("Folder", "unique.bin", 100),
            ],
            StorageScanOutcome.Complete,
            skippedCounts,
            1);

        var summary = FolderUsageSummary.Create(result);

        Assert.Equal(1, result.Totals.DeduplicatedFileCount);
        Assert.Equal(400, summary.RepresentedLogicalBytes);
        Assert.Equal(2, summary.IncludedFileCount);
        Assert.Equal(400, Assert.Single(summary.TopFolderGroups).LogicalBytes);
    }

    [Fact]
    public void Create_IsIndependentOfOtherResultsAndRejectsInvalidLimit()
    {
        var first = FolderUsageSummary.Create(Result(File("Old", "old.bin", 100)));
        var second = FolderUsageSummary.Create(Result(File("New", "new.bin", 50)));

        Assert.Equal("Old", Assert.Single(first.TopFolderGroups).Name);
        Assert.Equal("New", Assert.Single(second.TopFolderGroups).Name);
        Assert.Equal(100, first.RepresentedLogicalBytes);
        Assert.Equal(50, second.RepresentedLogicalBytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => FolderUsageSummary.Create(Result(), 0));
    }

    private static ScannedFile File(string relativeFolder, string name, long bytes)
    {
        var fullPath = relativeFolder.Length == 0
            ? WindowsPath.Combine(Root, name)
            : WindowsPath.Combine(WindowsPath.Combine(Root, relativeFolder), name);
        return new ScannedFile(
            fullPath,
            relativeFolder,
            name,
            WindowsPath.GetExtension(name),
            bytes,
            bytes,
            DateTimeOffset.UnixEpoch,
            null);
    }

    private static StorageScanResult Result(
        params ScannedFile[] files) =>
        Result(files, StorageScanOutcome.Complete, new Dictionary<StorageSkipReason, int>(), 0);

    private static StorageScanResult Result(
        IReadOnlyList<ScannedFile> files,
        StorageScanOutcome outcome,
        IReadOnlyDictionary<StorageSkipReason, int> skippedCounts,
        int skippedTotal) =>
        new(
            Root,
            outcome,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            files,
            new FolderTotals(
                files.Count,
                1,
                files.Sum(file => file.LogicalBytes),
                files.Sum(file => file.AllocatedBytes ?? 0),
                0,
                files.Count,
                skippedCounts.GetValueOrDefault(StorageSkipReason.DuplicateIdentity)),
            [],
            skippedCounts,
            skippedTotal,
            false,
            FolderScopeRejectionReason.None);
}
