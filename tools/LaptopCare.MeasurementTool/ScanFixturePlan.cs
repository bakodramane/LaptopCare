using System.Globalization;

namespace LaptopCare.MeasurementTool;

public sealed record ScanFixtureItem(string RelativePath, bool IsDirectory, long SizeBytes);

/// <summary>
/// Deterministic synthetic fixture layout. Paths are relative Windows-style paths and
/// are never written to reports. Counts, sizes and resource limits are fixed and checked
/// before any fixture is created.
/// </summary>
public sealed class ScanFixturePlan
{
    public const int DefaultSeed = 20261219;
    public const int DefaultGroupCount = 8;
    public const int DefaultLeafDirectoriesPerGroup = 15;
    public const int DefaultFilesPerLeafDirectory = 50;
    public const int DefaultRootFileCount = 20;
    public const int MinimumFileBytes = 64;
    public const int MaximumFileBytes = 4160;
    public const int MaximumAllowedFileCount = 20000;
    public const int MaximumAllowedDirectoryCount = 2000;
    public const long MaximumAllowedLogicalBytes = 64L * 1024 * 1024;

    private readonly ScanFixtureItem[] _items;

    private ScanFixturePlan(
        int seed,
        int groupCount,
        int leafDirectoriesPerGroup,
        int filesPerLeafDirectory,
        int rootFileCount)
    {
        Seed = seed;
        GroupCount = groupCount;
        LeafDirectoriesPerGroup = leafDirectoriesPerGroup;
        FilesPerLeafDirectory = filesPerLeafDirectory;
        RootFileCount = rootFileCount;

        var items = new List<ScanFixtureItem>();
        var totalBytes = 0L;
        var minBytes = long.MaxValue;
        var maxBytes = 0L;

        for (var group = 0; group < groupCount; group++)
        {
            var groupRelative = string.Create(
                CultureInfo.InvariantCulture,
                $"group-{group:00}");
            items.Add(new ScanFixtureItem(groupRelative, IsDirectory: true, SizeBytes: 0));
            for (var leaf = 0; leaf < leafDirectoriesPerGroup; leaf++)
            {
                var leafRelative = groupRelative + "\\" + string.Create(
                    CultureInfo.InvariantCulture,
                    $"leaf-{leaf:00}");
                items.Add(new ScanFixtureItem(leafRelative, IsDirectory: true, SizeBytes: 0));
                for (var file = 0; file < filesPerLeafDirectory; file++)
                {
                    var size = ComputeFileSize(seed, isRoot: false, group, leaf, file);
                    totalBytes = checked(totalBytes + size);
                    minBytes = Math.Min(minBytes, size);
                    maxBytes = Math.Max(maxBytes, size);
                    items.Add(new ScanFixtureItem(
                        leafRelative + "\\" + string.Create(CultureInfo.InvariantCulture, $"file-{file:000}.bin"),
                        IsDirectory: false,
                        size));
                }
            }
        }

        for (var rootFile = 0; rootFile < rootFileCount; rootFile++)
        {
            var size = ComputeFileSize(seed, isRoot: true, 0, 0, rootFile);
            totalBytes = checked(totalBytes + size);
            minBytes = Math.Min(minBytes, size);
            maxBytes = Math.Max(maxBytes, size);
            items.Add(new ScanFixtureItem(
                string.Create(CultureInfo.InvariantCulture, $"root-{rootFile:000}.dat"),
                IsDirectory: false,
                size));
        }

        FileCount = rootFileCount + (groupCount * leafDirectoriesPerGroup * filesPerLeafDirectory);
        DirectoryCount = 1 + groupCount + (groupCount * leafDirectoriesPerGroup);
        TotalLogicalBytes = totalBytes;
        MinimumObservedFileBytes = totalBytes == 0 ? 0 : minBytes;
        MaximumObservedFileBytes = maxBytes;
        MaximumDepth = 2;
        _items = [.. items];
    }

    public static ScanFixturePlan Default { get; } = Create(
        DefaultSeed,
        DefaultGroupCount,
        DefaultLeafDirectoriesPerGroup,
        DefaultFilesPerLeafDirectory,
        DefaultRootFileCount);

    public int Seed { get; }
    public int GroupCount { get; }
    public int LeafDirectoriesPerGroup { get; }
    public int FilesPerLeafDirectory { get; }
    public int RootFileCount { get; }
    public int FileCount { get; }
    public int DirectoryCount { get; }
    public long TotalLogicalBytes { get; }
    public long MinimumObservedFileBytes { get; }
    public long MaximumObservedFileBytes { get; }
    public int MaximumDepth { get; }

    public ScanFixtureInfo Info => new()
    {
        Seed = Seed,
        GroupCount = GroupCount,
        LeafDirectoriesPerGroup = LeafDirectoriesPerGroup,
        FilesPerLeafDirectory = FilesPerLeafDirectory,
        RootFileCount = RootFileCount,
        FileCount = FileCount,
        DirectoryCount = DirectoryCount,
        TotalLogicalBytes = TotalLogicalBytes,
        MinimumFileBytes = MinimumObservedFileBytes,
        MaximumFileBytes = MaximumObservedFileBytes,
        MaximumDepth = MaximumDepth,
        MaximumAllowedFileCount = MaximumAllowedFileCount,
        MaximumAllowedDirectoryCount = MaximumAllowedDirectoryCount,
        MaximumAllowedLogicalBytes = MaximumAllowedLogicalBytes
    };

    public IReadOnlyList<ScanFixtureItem> Items => _items;

    public ScanFixturePlan WithSeed(int seed) => Create(
        seed,
        GroupCount,
        LeafDirectoriesPerGroup,
        FilesPerLeafDirectory,
        RootFileCount);

    public static ScanFixturePlan Create(
        int seed,
        int groupCount,
        int leafDirectoriesPerGroup,
        int filesPerLeafDirectory,
        int rootFileCount)
    {
        if (groupCount is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(groupCount));
        }

        if (leafDirectoriesPerGroup is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(leafDirectoriesPerGroup));
        }

        if (filesPerLeafDirectory is < 0 or > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(filesPerLeafDirectory));
        }

        if (rootFileCount is < 0 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(rootFileCount));
        }

        var fileCount = rootFileCount + (groupCount * leafDirectoriesPerGroup * filesPerLeafDirectory);
        var directoryCount = 1 + groupCount + (groupCount * leafDirectoriesPerGroup);
        if (fileCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(filesPerLeafDirectory));
        }

        if (fileCount > MaximumAllowedFileCount)
        {
            throw new ArgumentOutOfRangeException(nameof(filesPerLeafDirectory));
        }

        if (directoryCount > MaximumAllowedDirectoryCount)
        {
            throw new ArgumentOutOfRangeException(nameof(leafDirectoriesPerGroup));
        }

        var plan = new ScanFixturePlan(
            seed,
            groupCount,
            leafDirectoriesPerGroup,
            filesPerLeafDirectory,
            rootFileCount);
        if (plan.TotalLogicalBytes > MaximumAllowedLogicalBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(seed));
        }

        return plan;
    }

    private static long ComputeFileSize(int seed, bool isRoot, int group, int leaf, int file)
    {
        unchecked
        {
            var hash = 2166136261u;
            hash = (hash ^ (uint)seed) * 16777619u;
            hash = (hash ^ (isRoot ? 0x9E3779B9u : 0x85EBCA6Bu)) * 16777619u;
            hash = (hash ^ (uint)group) * 16777619u;
            hash = (hash ^ (uint)leaf) * 16777619u;
            hash = (hash ^ (uint)file) * 16777619u;
            hash ^= hash >> 16;
            var range = (uint)(MaximumFileBytes - MinimumFileBytes + 1);
            return MinimumFileBytes + (long)(hash % range);
        }
    }
}
