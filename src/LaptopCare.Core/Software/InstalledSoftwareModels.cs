namespace LaptopCare.Core.Software;

public enum InstalledSoftwareScope
{
    CurrentUser,
    AllUsers,
}

public enum InstalledSoftwareRegistryView
{
    Registry64,
    Registry32,
}

public enum InstalledSoftwareOutcome
{
    Complete,
    Partial,
    Cancelled,
}

public enum InstalledSoftwareSkipReason
{
    Unnamed,
    SystemComponent,
    UpdateEntry,
    AccessDenied,
    ReadFailed,
    Unknown,
}

/// <summary>
/// One read-only uninstall registry entry as returned by a platform reader. String
/// values are raw and are parsed or normalized by the application service.
/// </summary>
public sealed record InstalledSoftwareRecord(
    InstalledSoftwareScope Scope,
    InstalledSoftwareRegistryView View,
    string KeyName,
    string? DisplayName,
    string? DisplayVersion,
    string? Publisher,
    string? InstallDate,
    long? EstimatedSizeKb,
    bool IsSystemComponent,
    string? ParentKeyName,
    string? ReleaseType);

/// <summary>
/// An entry or registry source that could not be read. KeyName is null for a
/// source-level failure.
/// </summary>
public sealed record InstalledSoftwareIssue(
    InstalledSoftwareScope Scope,
    InstalledSoftwareRegistryView View,
    string? KeyName,
    InstalledSoftwareSkipReason Reason);

public sealed record InstalledSoftwareReadResult(
    IReadOnlyList<InstalledSoftwareRecord> Records,
    IReadOnlyList<InstalledSoftwareIssue> Issues);

/// <summary>
/// One normalized installed application. Null metadata is unknown, never a zero
/// value. EstimatedSizeBytes comes from the registry's KB estimate and is not
/// guaranteed reclaimable space.
/// </summary>
public sealed record InstalledApplication(
    string Name,
    string? Version,
    string? Publisher,
    DateOnly? InstallDate,
    long? EstimatedSizeBytes,
    InstalledSoftwareScope Scope,
    InstalledSoftwareRegistryView View);

public sealed record InstalledSoftwareInventoryResult(
    InstalledSoftwareOutcome Outcome,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<InstalledApplication> Applications,
    int DuplicateViewAliasCount,
    IReadOnlyList<InstalledSoftwareIssue> SkippedItems,
    IReadOnlyDictionary<InstalledSoftwareSkipReason, int> SkippedCounts,
    int SkippedTotalCount,
    bool SkippedListTruncated)
{
    public int MissingInstallDateCount => Applications.Count(application => application.InstallDate is null);

    public int MissingEstimatedSizeCount => Applications.Count(application => application.EstimatedSizeBytes is null);
}
