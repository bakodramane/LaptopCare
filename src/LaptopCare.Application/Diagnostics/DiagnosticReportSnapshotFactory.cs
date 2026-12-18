using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Diagnostics;

/// <summary>
/// Maps existing result models to the path-free diagnostic report snapshot. This
/// does not collect new data; callers pass only results already held in memory.
/// </summary>
public static class DiagnosticReportSnapshotFactory
{
    public static DiagnosticReportDashboard CaptureDashboard(
        DashboardSnapshot? snapshot,
        bool scanWasCancelled)
    {
        if (scanWasCancelled)
        {
            return new DiagnosticReportDashboard(
                null,
                new DiagnosticReportDrives(DiagnosticReportDataState.Cancelled, 0, 0, null, null, null, null),
                new DiagnosticReportMemory(DiagnosticReportDataState.Cancelled, null, null, null, null));
        }

        if (snapshot is null)
        {
            return new DiagnosticReportDashboard(
                null,
                new DiagnosticReportDrives(DiagnosticReportDataState.NotCollected, 0, 0, null, null, null, null),
                new DiagnosticReportMemory(DiagnosticReportDataState.NotCollected, null, null, null, null));
        }

        var drives = CaptureDrives(snapshot);
        var memory = CaptureMemory(snapshot);
        return new DiagnosticReportDashboard(snapshot.RefreshedAtUtc, drives, memory);
    }

    public static DiagnosticReportScan? CaptureScan(StorageScanResult? result)
    {
        if (result is null)
        {
            return null;
        }

        return new DiagnosticReportScan(
            result.Outcome switch
            {
                StorageScanOutcome.Complete => DiagnosticReportDataState.Available,
                StorageScanOutcome.Partial => DiagnosticReportDataState.Partial,
                StorageScanOutcome.Cancelled => DiagnosticReportDataState.Cancelled,
                _ => DiagnosticReportDataState.Failed,
            },
            result.StartedAtUtc,
            result.CompletedAtUtc,
            result.Totals,
            new Dictionary<StorageSkipReason, int>(result.SkippedCounts),
            result.SkippedTotalCount,
            result.RejectionReason);
    }

    public static DiagnosticReportDuplicates? CaptureDuplicates(DuplicateDiscoveryResult? result)
    {
        if (result is null)
        {
            return null;
        }

        return new DiagnosticReportDuplicates(
            result.Outcome switch
            {
                DuplicateDiscoveryOutcome.Complete => DiagnosticReportDataState.Available,
                DuplicateDiscoveryOutcome.Partial => DiagnosticReportDataState.Partial,
                DuplicateDiscoveryOutcome.Cancelled => DiagnosticReportDataState.Cancelled,
                _ => DiagnosticReportDataState.Failed,
            },
            result.StartedAtUtc,
            result.CompletedAtUtc,
            result.Scan.Files.Count,
            result.SizeCandidateFileCount,
            result.HashedFileCount,
            result.ConfirmedGroupCount,
            result.ConfirmedFileCount,
            result.PotentialSharedLogicalBytes,
            result.UnmatchedCandidateFileCount,
            new Dictionary<StorageSkipReason, int>(result.SkippedCounts),
            result.SkippedTotalCount,
            result.RejectionReason);
    }

    public static DiagnosticReportSoftware? CaptureSoftware(
        InstalledSoftwareInventoryResult? result,
        ErrorCategory errorCategory,
        bool wasCancelled)
    {
        if (result is not null)
        {
            return new DiagnosticReportSoftware(
                result.Outcome switch
                {
                    InstalledSoftwareOutcome.Complete => DiagnosticReportDataState.Available,
                    InstalledSoftwareOutcome.Partial => DiagnosticReportDataState.Partial,
                    _ => DiagnosticReportDataState.Cancelled,
                },
                result.StartedAtUtc,
                result.CompletedAtUtc,
                result.Applications.Count,
                result.MissingInstallDateCount,
                result.MissingEstimatedSizeCount,
                result.DuplicateViewAliasCount,
                new Dictionary<InstalledSoftwareSkipReason, int>(result.SkippedCounts),
                result.SkippedTotalCount,
                null);
        }

        if (errorCategory != ErrorCategory.None)
        {
            return new DiagnosticReportSoftware(
                DiagnosticReportDataState.Failed,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                errorCategory);
        }

        if (wasCancelled)
        {
            return new DiagnosticReportSoftware(
                DiagnosticReportDataState.Cancelled,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null);
        }

        return null;
    }

    private static DiagnosticReportDrives CaptureDrives(DashboardSnapshot snapshot)
    {
        var error = snapshot.Drives.Error is { Category: not ErrorCategory.None } providerError
            ? providerError.Category
            : (ErrorCategory?)null;

        if (snapshot.Drives.State == ProviderState.Unavailable)
        {
            return new DiagnosticReportDrives(DiagnosticReportDataState.Unknown, 0, 0, null, null, null, error);
        }

        if (snapshot.Drives.State == ProviderState.Failed)
        {
            return new DiagnosticReportDrives(DiagnosticReportDataState.Failed, 0, 0, null, null, null, error);
        }

        if (snapshot.Drives.State == ProviderState.Cancelled)
        {
            return new DiagnosticReportDrives(DiagnosticReportDataState.Cancelled, 0, 0, null, null, null, error);
        }

        if (snapshot.Drives.Value is not { } drives)
        {
            return new DiagnosticReportDrives(DiagnosticReportDataState.Unknown, 0, 0, null, null, null, error);
        }

        var known = drives.Where(drive => drive.HasKnownCapacity).ToArray();
        var state = drives.Count == 0 || known.Length == 0
            ? DiagnosticReportDataState.Unknown
            : known.Length < drives.Count
                ? DiagnosticReportDataState.Partial
                : DiagnosticReportDataState.Available;
        if (known.Length == 0)
        {
            return new DiagnosticReportDrives(state, drives.Count, 0, null, null, null, error);
        }

        var total = known.Sum(drive => drive.TotalBytes!.Value);
        var free = known.Sum(drive => drive.FreeBytes!.Value);
        var used = known.Sum(drive => drive.UsedBytes!.Value);
        return new DiagnosticReportDrives(state, drives.Count, known.Length, total, free, used, error);
    }

    private static DiagnosticReportMemory CaptureMemory(DashboardSnapshot snapshot)
    {
        var error = snapshot.Memory.Error is { Category: not ErrorCategory.None } providerError
            ? providerError.Category
            : (ErrorCategory?)null;

        if (snapshot.Memory.State == ProviderState.Unavailable)
        {
            return new DiagnosticReportMemory(DiagnosticReportDataState.Unknown, null, null, null, error);
        }

        if (snapshot.Memory.State == ProviderState.Failed)
        {
            return new DiagnosticReportMemory(DiagnosticReportDataState.Failed, null, null, null, error);
        }

        if (snapshot.Memory.State == ProviderState.Cancelled)
        {
            return new DiagnosticReportMemory(DiagnosticReportDataState.Cancelled, null, null, null, error);
        }

        if (snapshot.Memory.Value is not { HasKnownMemory: true } memory)
        {
            return new DiagnosticReportMemory(DiagnosticReportDataState.Unknown, null, null, null, error);
        }

        return new DiagnosticReportMemory(
            DiagnosticReportDataState.Available,
            memory.TotalBytes,
            memory.AvailableBytes,
            memory.UsedBytes,
            error);
    }
}
