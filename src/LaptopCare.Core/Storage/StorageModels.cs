namespace LaptopCare.Core.Storage;

public enum StorageLocationKind
{
    FixedDrive,
    Network,
    Removable,
    Other,
    Missing,
}

public enum FolderScopeRejectionReason
{
    None,
    EmptyPath,
    RelativePath,
    NetworkOrDevicePath,
    InvalidPath,
    NotFixedDrive,
    NotFound,
    NotDirectory,
    ProtectedLocation,
    ReparsePoint,
    OfflinePlaceholder,
    Inaccessible,
    TraversalNotVerified,
    InvalidExclusion,
}

public sealed record StorageRootProbe(
    bool Exists,
    bool IsDirectory,
    StorageLocationKind LocationKind,
    bool IsReparsePoint,
    bool IsOfflinePlaceholder,
    bool IsProtectedLocation,
    bool IsTraversalVerified = true);

public sealed record FolderScopeValidation(
    bool IsValid,
    string NormalizedPath,
    FolderScopeRejectionReason Reason,
    StorageExclusionSet Exclusions,
    string? InvalidExclusion)
{
    public static FolderScopeValidation Invalid(
        string normalizedPath,
        FolderScopeRejectionReason reason,
        StorageExclusionSet? exclusions = null,
        string? invalidExclusion = null) =>
        new(false, normalizedPath, reason, exclusions ?? StorageExclusionSet.Empty, invalidExclusion);
}

public enum StorageEntryKind
{
    File,
    Directory,
}

/// <summary>
/// One entry returned by directory enumeration. Attributes and hints must be read
/// without opening or hydrating the item.
/// </summary>
public sealed record StorageEntry(
    string FullPath,
    string Name,
    StorageEntryKind Kind,
    bool IsReparsePoint,
    bool IsOfflinePlaceholder,
    long? SizeHint,
    DateTimeOffset? LastWriteTimeHintUtc);

public readonly record struct FileIdentity(ulong VolumeSerial, ulong FileIdHigh, ulong FileIdLow);

public sealed record StorageFileMetadata(
    long LogicalBytes,
    long? AllocatedBytes,
    DateTimeOffset LastModifiedUtc,
    FileIdentity? Identity);

public enum StorageSkipReason
{
    Excluded,
    ReparsePoint,
    OfflinePlaceholder,
    ProtectedLocation,
    PermissionDenied,
    FileAccessFailed,
    Disappeared,
    ChangedDuringScan,
    DuplicateIdentity,
    IdentityUnknown,
    InvalidEntry,
    Unknown,
}

public enum StorageScanOutcome
{
    Complete,
    Partial,
    Cancelled,
    Inaccessible,
}

public sealed record SkippedStorageItem(string FullPath, StorageSkipReason Reason, bool IsDirectory);

public sealed record ScannedFile(
    string FullPath,
    string RelativePath,
    string Name,
    string Extension,
    long LogicalBytes,
    long? AllocatedBytes,
    DateTimeOffset LastModifiedUtc,
    FileIdentity? Identity);

public sealed record FolderTotals(
    int FileCount,
    int DirectoryCount,
    long LogicalBytes,
    long? AllocatedBytes,
    int AllocatedUnknownFileCount,
    int IdentityUnknownFileCount,
    int DeduplicatedFileCount);

public sealed record StorageScanProgress(
    long FilesScanned,
    long DirectoriesScanned,
    long LogicalBytes);

public sealed record StorageScanResult(
    string RootPath,
    StorageScanOutcome Outcome,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<ScannedFile> Files,
    FolderTotals Totals,
    IReadOnlyList<SkippedStorageItem> SkippedItems,
    IReadOnlyDictionary<StorageSkipReason, int> SkippedCounts,
    int SkippedTotalCount,
    bool SkippedListTruncated,
    FolderScopeRejectionReason RejectionReason);

public sealed record StorageScanRequest(
    string RootPath,
    StorageExclusionSet Exclusions,
    int MaxConcurrency = 4);

public enum DuplicateDiscoveryOutcome
{
    Complete,
    Partial,
    Cancelled,
    Inaccessible,
}

public enum DuplicateComparisonStatus
{
    ConfirmedIdentical,
    ConfirmedEmpty,
}

/// <summary>
/// A confirmed group of distinct files with identical content. Members are never
/// ordered or marked as an original, and hard links to the same file are excluded.
/// </summary>
public sealed record DuplicateGroup(
    int Index,
    long LogicalBytes,
    DuplicateComparisonStatus ComparisonStatus,
    IReadOnlyList<ScannedFile> Files);

public sealed record DuplicateDiscoveryProgress(
    int CandidateFileCount,
    int FilesHashed,
    long LogicalBytesHashed);

public sealed record DuplicateDiscoveryResult(
    string RootPath,
    DuplicateDiscoveryOutcome Outcome,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    StorageScanResult Scan,
    int SizeCandidateFileCount,
    int HashedFileCount,
    int HashCollisionBucketCount,
    int UnmatchedCandidateFileCount,
    IReadOnlyList<DuplicateGroup> Groups,
    IReadOnlyList<SkippedStorageItem> SkippedItems,
    IReadOnlyDictionary<StorageSkipReason, int> SkippedCounts,
    int SkippedTotalCount,
    bool SkippedListTruncated,
    FolderScopeRejectionReason RejectionReason)
{
    public int ConfirmedGroupCount => Groups.Count;

    public int ConfirmedFileCount => Groups.Sum(group => group.Files.Count);

    public long PotentialSharedLogicalBytes => Groups.Sum(group => group.LogicalBytes);
}

public sealed record DuplicateDiscoveryRequest(
    string RootPath,
    StorageExclusionSet Exclusions,
    int MaxConcurrency = 4);

public sealed record StorageFileFilter(
    long? MinimumLogicalBytes = null,
    long? MaximumLogicalBytes = null,
    IReadOnlySet<string>? Extensions = null,
    DateTimeOffset? ModifiedFromUtc = null,
    DateTimeOffset? ModifiedBeforeUtc = null)
{
    public static StorageFileFilter All { get; } = new();

    public bool Matches(ScannedFile file)
    {
        if (MinimumLogicalBytes is { } minimum && file.LogicalBytes < minimum)
        {
            return false;
        }

        if (MaximumLogicalBytes is { } maximum && file.LogicalBytes > maximum)
        {
            return false;
        }

        if (Extensions is { Count: > 0 } &&
            !Extensions.Contains(file.Extension.Length == 0 ? string.Empty : file.Extension.ToLowerInvariant()))
        {
            return false;
        }

        if (ModifiedFromUtc is { } from && file.LastModifiedUtc < from)
        {
            return false;
        }

        if (ModifiedBeforeUtc is { } before && file.LastModifiedUtc >= before)
        {
            return false;
        }

        return true;
    }

    public IReadOnlyList<ScannedFile> Apply(IEnumerable<ScannedFile> files) =>
        files.Where(Matches).ToArray();
}
