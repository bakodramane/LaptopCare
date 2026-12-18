using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;

namespace LaptopCare.Core.Diagnostics;

/// <summary>
/// State of one data section in a diagnostic summary. Missing and incomplete data
/// stay distinct so a report never turns them into zero or a successful result.
/// </summary>
public enum DiagnosticReportDataState
{
    NotCollected,
    Available,
    Unknown,
    Partial,
    Cancelled,
    Failed,
}

/// <summary>
/// Immutable, path-free snapshot used to format one local diagnostic summary.
/// No raw file, registry, process, browser or exception data is carried here.
/// </summary>
public sealed record DiagnosticReportSnapshot(
    string AppVersion,
    DateTimeOffset ReportTimeUtc,
    DiagnosticReportDashboard Dashboard,
    DiagnosticReportScan? Scan,
    DiagnosticReportDuplicates? Duplicates,
    DiagnosticReportSoftware? Software,
    DiagnosticReportActivity Activity);

public sealed record DiagnosticReportDashboard(
    DateTimeOffset? RefreshedAtUtc,
    DiagnosticReportDrives Drives,
    DiagnosticReportMemory Memory);

public sealed record DiagnosticReportDrives(
    DiagnosticReportDataState State,
    int DriveCount,
    int KnownCapacityDriveCount,
    long? TotalBytes,
    long? FreeBytes,
    long? UsedBytes,
    ErrorCategory? ErrorCategory);

public sealed record DiagnosticReportMemory(
    DiagnosticReportDataState State,
    long? TotalBytes,
    long? AvailableBytes,
    long? UsedBytes,
    ErrorCategory? ErrorCategory);

public sealed record DiagnosticReportScan(
    DiagnosticReportDataState State,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    FolderTotals Totals,
    IReadOnlyDictionary<StorageSkipReason, int> SkippedCounts,
    int SkippedTotalCount,
    FolderScopeRejectionReason RejectionReason);

public sealed record DiagnosticReportDuplicates(
    DiagnosticReportDataState State,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    int InputFileCount,
    int SizeCandidateFileCount,
    int HashedFileCount,
    int ConfirmedGroupCount,
    int ConfirmedFileCount,
    long PotentialSharedLogicalBytes,
    int UnmatchedCandidateFileCount,
    IReadOnlyDictionary<StorageSkipReason, int> SkippedCounts,
    int SkippedTotalCount,
    FolderScopeRejectionReason RejectionReason);

public sealed record DiagnosticReportSoftware(
    DiagnosticReportDataState State,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    int? ApplicationCount,
    int? MissingInstallDateCount,
    int? MissingEstimatedSizeCount,
    int? DuplicateViewAliasCount,
    IReadOnlyDictionary<InstalledSoftwareSkipReason, int>? SkippedCounts,
    int? SkippedTotalCount,
    ErrorCategory? ErrorCategory);

public sealed record DiagnosticReportActivity(
    DiagnosticReportDataState State,
    int? EntryCount);
