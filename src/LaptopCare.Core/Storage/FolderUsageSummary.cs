namespace LaptopCare.Core.Storage;

/// <summary>
/// One immediate child folder of the scanned scope. The logical bytes include
/// all included files below that child folder, including nested folders.
/// </summary>
public sealed record FolderUsageGroup(string Name, long LogicalBytes, int FileCount);

/// <summary>
/// In-memory grouping of one scan result by immediate child folder. Files already
/// excluded or deduplicated by the scan are not present in the result and are not
/// counted again. Root-level files are kept separate and always shown.
/// </summary>
public sealed record FolderUsageSummary(
    long RepresentedLogicalBytes,
    int IncludedFileCount,
    long RootLevelLogicalBytes,
    int RootLevelFileCount,
    IReadOnlyList<FolderUsageGroup> TopFolderGroups,
    long OtherFoldersLogicalBytes,
    int OtherFoldersFileCount,
    int OtherFoldersGroupCount,
    int TotalFolderGroupCount,
    int MaximumFolderGroups)
{
    public const int DefaultMaximumFolderGroups = 8;

    public bool HasOtherFolders => OtherFoldersGroupCount > 0;

    public static FolderUsageSummary Create(
        StorageScanResult result,
        int maximumFolderGroups = DefaultMaximumFolderGroups)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (maximumFolderGroups < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumFolderGroups),
                maximumFolderGroups,
                "At least one folder group must be shown.");
        }

        var groups = new Dictionary<string, GroupAccumulator>(StringComparer.OrdinalIgnoreCase);
        long representedBytes = 0;
        var includedFiles = 0;
        long rootBytes = 0;
        var rootFiles = 0;

        foreach (var file in result.Files)
        {
            representedBytes += file.LogicalBytes;
            includedFiles++;

            var relativeFolder = file.RelativePath.Trim('\\', '/');
            if (relativeFolder.Length == 0)
            {
                rootBytes += file.LogicalBytes;
                rootFiles++;
                continue;
            }

            var separator = relativeFolder.IndexOfAny(['\\', '/']);
            var folderName = separator < 0 ? relativeFolder : relativeFolder[..separator];
            if (folderName.Length == 0)
            {
                rootBytes += file.LogicalBytes;
                rootFiles++;
                continue;
            }

            if (!groups.TryGetValue(folderName, out var group))
            {
                group = new GroupAccumulator(folderName);
                groups[folderName] = group;
            }
            else if (string.CompareOrdinal(folderName, group.Name) < 0)
            {
                // Names are grouped case-insensitively on Windows. Pick a stable
                // display spelling independent of file input order.
                group.Name = folderName;
            }

            group.LogicalBytes += file.LogicalBytes;
            group.FileCount++;
        }

        var ordered = groups.Values
            .Select(group => new FolderUsageGroup(group.Name, group.LogicalBytes, group.FileCount))
            .OrderByDescending(group => group.LogicalBytes)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Name, StringComparer.Ordinal)
            .ToArray();
        var top = ordered.Take(maximumFolderGroups).ToArray();
        var remaining = ordered.Skip(maximumFolderGroups).ToArray();

        return new FolderUsageSummary(
            representedBytes,
            includedFiles,
            rootBytes,
            rootFiles,
            top,
            remaining.Sum(group => group.LogicalBytes),
            remaining.Sum(group => group.FileCount),
            remaining.Length,
            ordered.Length,
            maximumFolderGroups);
    }

    private sealed class GroupAccumulator
    {
        public GroupAccumulator(string name)
        {
            Name = name;
        }

        public string Name { get; set; }

        public long LogicalBytes { get; set; }

        public int FileCount { get; set; }
    }
}
