using System.Globalization;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Diagnostics;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Localization;
using LaptopCare.Core.Measurements;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DiagnosticReportTests
{
    private static readonly DateTimeOffset ReportTime =
        new(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));

    private static readonly StringsCatalog English = new(CultureInfo.GetCultureInfo("en-GB"));
    private static readonly StringsCatalog French = new(CultureInfo.GetCultureInfo("fr"));

    [Fact]
    public void Formatter_IncludesCollectedObservationsAndExcludesSensitiveSyntheticData()
    {
        const string secretUser = "alice.secret";
        const string secretMachine = "DESKTOP-ALICE-SECRET";
        const string secretLabel = "SECRET-VOLUME-LABEL";
        const string secretRoot = @"C:\Users\alice.secret\Documents\SecretProject-hash-deadbeef";
        const string secretFileName = "top-secret-salary.xlsx";
        const string secretRegistryKey = "SecretRegistryKey-AliceCorp";
        const string secretAppName = "SecretAppName AliceCorp";
        const string secretPublisher = "Secret Publisher AliceCorp";
        const string secretExceptionText = @"C:\Users\alice.secret\private-exception.txt";

        var drive = new DriveMeasurement(@"C:\", secretLabel, "NTFS", 2048, 512);
        var dashboardSnapshot = new DashboardSnapshot(
            new DateTimeOffset(2026, 1, 2, 2, 0, 0, TimeSpan.Zero),
            ProviderResult<IReadOnlyList<DriveMeasurement>>.Available([drive]),
            ProviderResult<MemoryMeasurement>.Available(new MemoryMeasurement(4096, 1024)),
            TimeSpan.FromSeconds(1));
        var scannedFile = new ScannedFile(
            Path.Combine(secretRoot, secretFileName),
            secretFileName,
            secretFileName,
            ".xlsx",
            123,
            128,
            new DateTimeOffset(2026, 1, 2, 1, 59, 0, TimeSpan.Zero),
            new FileIdentity(1, 2, 3));
        var skipCounts = new Dictionary<StorageSkipReason, int>
        {
            [StorageSkipReason.PermissionDenied] = 2,
            [StorageSkipReason.Excluded] = 1,
        };
        var scan = new StorageScanResult(
            secretRoot,
            StorageScanOutcome.Partial,
            new DateTimeOffset(2026, 1, 2, 2, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 2, 2, 2, 0, TimeSpan.Zero),
            [scannedFile],
            new FolderTotals(1, 2, 123, 128, 0, 0, 0),
            [new SkippedStorageItem(Path.Combine(secretRoot, "private-skip.txt"), StorageSkipReason.PermissionDenied, false)],
            skipCounts,
            3,
            false,
            FolderScopeRejectionReason.None);
        var duplicate = new DuplicateDiscoveryResult(
            secretRoot,
            DuplicateDiscoveryOutcome.Complete,
            new DateTimeOffset(2026, 1, 2, 2, 3, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 2, 2, 4, 0, TimeSpan.Zero),
            scan,
            2,
            2,
            0,
            0,
            [new DuplicateGroup(1, 123, DuplicateComparisonStatus.ConfirmedIdentical, [scannedFile, scannedFile])],
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            FolderScopeRejectionReason.None);
        var software = new InstalledSoftwareInventoryResult(
            InstalledSoftwareOutcome.Partial,
            new DateTimeOffset(2026, 1, 2, 2, 5, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 2, 2, 6, 0, TimeSpan.Zero),
            [
                new InstalledApplication(
                    secretAppName,
                    "9.9",
                    secretPublisher,
                    new DateOnly(2025, 12, 1),
                    4096,
                    InstalledSoftwareScope.AllUsers,
                    InstalledSoftwareRegistryView.Registry64),
            ],
            1,
            [new InstalledSoftwareIssue(InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry32, secretRegistryKey, InstalledSoftwareSkipReason.AccessDenied)],
            new Dictionary<InstalledSoftwareSkipReason, int> { [InstalledSoftwareSkipReason.AccessDenied] = 1 },
            1,
            false);

        var snapshot = new DiagnosticReportSnapshot(
            "0.1.0",
            ReportTime,
            DiagnosticReportSnapshotFactory.CaptureDashboard(dashboardSnapshot, false),
            DiagnosticReportSnapshotFactory.CaptureScan(scan),
            DiagnosticReportSnapshotFactory.CaptureDuplicates(duplicate),
            DiagnosticReportSnapshotFactory.CaptureSoftware(software, ErrorCategory.None, false),
            new DiagnosticReportActivity(DiagnosticReportDataState.Available, 3));
        var report = DiagnosticReportFormatter.Format(snapshot, English);

        Assert.Contains("LaptopCare diagnostic summary", report);
        Assert.Contains("Generated by: LaptopCare 0.1.0", report);
        Assert.Contains("Report generated (UTC): 2026-01-02T01:04:05Z", report);
        Assert.Contains("Last refreshed (UTC): 2026-01-02T02:00:00Z", report);
        Assert.Contains("Total capacity: 2 KiB (2048 bytes)", report);
        Assert.Contains("Free space: 512 B (512 bytes)", report);
        Assert.Contains("Used space: 1.5 KiB (1536 bytes)", report);
        Assert.Contains("Total memory: 4 KiB (4096 bytes)", report);
        Assert.Contains("Available memory: 1 KiB (1024 bytes)", report);
        Assert.Contains("Used memory: 3 KiB (3072 bytes)", report);
        Assert.Contains("Scan result: Partial", report);
        Assert.Contains("Started (UTC): 2026-01-02T02:01:00Z", report);
        Assert.Contains("Completed (UTC): 2026-01-02T02:02:00Z", report);
        Assert.Contains("Logical size: 123 B (123 bytes)", report);
        Assert.Contains("Access denied: 2", report);
        Assert.Contains("Duplicate result: Available", report);
        Assert.Contains("Potential shared logical size (not guaranteed recoverable): 123 B (123 bytes)", report);
        Assert.Contains("Inventory result: Partial", report);
        Assert.Contains("Applications counted: 1", report);
        Assert.Contains("Access denied by Windows: 1", report);
        Assert.Contains("Stored activity entries: 3", report);
        Assert.Contains("Logical sizes are not guaranteed recoverable space", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not establish that cleanup was completed or verified", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("This report excludes usernames", report, StringComparison.OrdinalIgnoreCase);

        foreach (var sensitive in new[]
        {
            secretUser,
            secretMachine,
            secretLabel,
            secretRoot,
            secretFileName,
            "private-skip.txt",
            secretRegistryKey,
            secretAppName,
            secretPublisher,
            secretExceptionText,
            @"C:\Users",
        })
        {
            Assert.DoesNotContain(sensitive, report, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Formatter_ShowsNotCollectedForMissingSections()
    {
        var snapshot = new DiagnosticReportSnapshot(
            "0.1.0",
            ReportTime,
            DiagnosticReportSnapshotFactory.CaptureDashboard(null, false),
            null,
            null,
            null,
            new DiagnosticReportActivity(DiagnosticReportDataState.NotCollected, null));
        var report = DiagnosticReportFormatter.Format(snapshot, English);

        Assert.Contains("Quick Scan result: Not collected", report);
        Assert.Contains("Drives: Not collected", report);
        Assert.Contains("Memory: Not collected", report);
        Assert.Contains("Scan result: Not collected", report);
        Assert.Contains("Duplicate result: Not collected", report);
        Assert.Contains("Inventory result: Not collected", report);
        Assert.Contains("Activity history state: Not collected", report);
        Assert.DoesNotContain("0 B", report);
        Assert.DoesNotContain("Stored activity entries", report);
    }

    [Fact]
    public void Formatter_DistinguishesUnknownPartialCancelledAndFailedStates()
    {
        var unavailableDashboard = new DashboardSnapshot(
            new DateTimeOffset(2026, 1, 2, 2, 0, 0, TimeSpan.Zero),
            ProviderResult<IReadOnlyList<DriveMeasurement>>.Unavailable(ProviderError.Unavailable()),
            ProviderResult<MemoryMeasurement>.Failed(ProviderError.Failed()),
            TimeSpan.FromSeconds(1));
        var cancelledDashboard = DiagnosticReportSnapshotFactory.CaptureDashboard(unavailableDashboard, true);
        var partialDashboard = new DashboardSnapshot(
            new DateTimeOffset(2026, 1, 2, 2, 0, 0, TimeSpan.Zero),
            ProviderResult<IReadOnlyList<DriveMeasurement>>.Available(
            [
                new DriveMeasurement(@"C:\", "System", "NTFS", 2048, 512),
                new DriveMeasurement(@"D:\", "UnknownDrive", "NTFS"),
            ]),
            ProviderResult<MemoryMeasurement>.Available(new MemoryMeasurement(null, null)),
            TimeSpan.FromSeconds(1));
        var failedScan = new StorageScanResult(
            @"C:\SecretRoot",
            StorageScanOutcome.Inaccessible,
            new DateTimeOffset(2026, 1, 2, 2, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 2, 2, 1, 1, TimeSpan.Zero),
            [],
            new FolderTotals(0, 0, 0, null, 0, 0, 0),
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            FolderScopeRejectionReason.Inaccessible);
        var cancelledScan = failedScan with { Outcome = StorageScanOutcome.Cancelled, RejectionReason = FolderScopeRejectionReason.None };

        var unavailableReport = DiagnosticReportFormatter.Format(
            new DiagnosticReportSnapshot(
                "0.1.0",
                ReportTime,
                DiagnosticReportSnapshotFactory.CaptureDashboard(unavailableDashboard, false),
                DiagnosticReportSnapshotFactory.CaptureScan(failedScan),
                null,
                DiagnosticReportSnapshotFactory.CaptureSoftware(null, ErrorCategory.ProviderFailed, false),
                new DiagnosticReportActivity(DiagnosticReportDataState.Failed, null)),
            English);
        Assert.Contains("Quick Scan result: Failed", unavailableReport);
        Assert.Contains("Drives: Unknown", unavailableReport);
        Assert.Contains("Memory: Failed", unavailableReport);
        Assert.Contains("Error category: The measurement failed.", unavailableReport);
        Assert.Contains("Scan result: Failed", unavailableReport);
        Assert.Contains($"Rejection category: {English.FolderScopeRejectionText(FolderScopeRejectionReason.Inaccessible)}", unavailableReport);
        Assert.Contains("Inventory result: Failed", unavailableReport);
        Assert.Contains("Activity history state: Failed", unavailableReport);

        var cancelledReport = DiagnosticReportFormatter.Format(
            new DiagnosticReportSnapshot(
                "0.1.0",
                ReportTime,
                cancelledDashboard,
                DiagnosticReportSnapshotFactory.CaptureScan(cancelledScan),
                null,
                DiagnosticReportSnapshotFactory.CaptureSoftware(null, ErrorCategory.None, true),
                new DiagnosticReportActivity(DiagnosticReportDataState.Available, 0)),
            English);
        Assert.Contains("Quick Scan result: Cancelled", cancelledReport);
        Assert.Contains("Drives: Cancelled", cancelledReport);
        Assert.Contains("Memory: Cancelled", cancelledReport);
        Assert.Contains("Scan result: Cancelled", cancelledReport);
        Assert.Contains("Inventory result: Cancelled", cancelledReport);

        var partialReport = DiagnosticReportFormatter.Format(
            new DiagnosticReportSnapshot(
                "0.1.0",
                ReportTime,
                DiagnosticReportSnapshotFactory.CaptureDashboard(partialDashboard, false),
                null,
                null,
                null,
                new DiagnosticReportActivity(DiagnosticReportDataState.NotCollected, null)),
            English);
        Assert.Contains("Quick Scan result: Partial", partialReport);
        Assert.Contains("Drives: Partial", partialReport);
        Assert.Contains("Drives measured: 2", partialReport);
        Assert.Contains("Drives with known capacity: 1", partialReport);
        Assert.Contains("Total capacity: 2 KiB (2048 bytes)", partialReport);
        Assert.Contains("Memory: Unknown", partialReport);
        Assert.Contains("Total memory: Unknown", partialReport);
    }

    [Fact]
    public void Formatter_UsesFrenchWhenCurrentLanguageIsFrench()
    {
        var snapshot = new DiagnosticReportSnapshot(
            "0.1.0",
            ReportTime,
            new DiagnosticReportDashboard(
                new DateTimeOffset(2026, 1, 2, 2, 0, 0, TimeSpan.Zero),
                new DiagnosticReportDrives(DiagnosticReportDataState.Available, 1, 1, 2048, 1024, 1024, null),
                new DiagnosticReportMemory(DiagnosticReportDataState.Available, 4096, 2048, 2048, null)),
            null,
            null,
            new DiagnosticReportSoftware(DiagnosticReportDataState.Partial, null, null, 2, 1, 1, 0, null, 1, null),
            new DiagnosticReportActivity(DiagnosticReportDataState.Available, 2));
        var english = DiagnosticReportFormatter.Format(snapshot, English);
        var french = DiagnosticReportFormatter.Format(snapshot, French);

        Assert.Contains("LaptopCare diagnostic summary", english);
        Assert.Contains("Résumé de diagnostic LaptopCare", french);
        Assert.Contains("Rapport généré (UTC) : 2026-01-02T01:04:05Z", french);
        Assert.Contains("Quick Scan result: Available", english);
        Assert.Contains("Résultat de l’analyse rapide : Disponible", french);
        Assert.Contains("Total capacity: 2 KiB (2048 bytes)", english);
        Assert.Contains("Capacité totale : 2 KiB (2048 octets)", french);
        Assert.Contains("Inventory result: Partial", english);
        Assert.Contains("Résultat de l’inventaire : Partiel", french);
        Assert.Contains("not guaranteed recoverable", english, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pas un espace garanti récupérable", french, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LaptopCare diagnostic summary", french);
        Assert.DoesNotContain("Quick Scan result", french);
    }

    [Fact]
    public void SnapshotFactory_CopiesAggregatesAndCountsForConsistentLaterFormatting()
    {
        var skippedCounts = new Dictionary<StorageSkipReason, int>
        {
            [StorageSkipReason.PermissionDenied] = 1,
        };
        var scan = new StorageScanResult(
            @"C:\Sensitive\Root",
            StorageScanOutcome.Complete,
            new DateTimeOffset(2026, 1, 2, 2, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 1, 2, 2, 2, 0, TimeSpan.Zero),
            [],
            new FolderTotals(4, 2, 1024, 2048, 0, 0, 0),
            [],
            skippedCounts,
            1,
            false,
            FolderScopeRejectionReason.None);
        var captured = DiagnosticReportSnapshotFactory.CaptureScan(scan);

        skippedCounts[StorageSkipReason.PermissionDenied] = 99;
        skippedCounts[StorageSkipReason.Excluded] = 5;
        scan = scan with { Totals = scan.Totals with { FileCount = 999 } };

        Assert.NotNull(captured);
        Assert.Equal(1, captured!.SkippedCounts[StorageSkipReason.PermissionDenied]);
        Assert.False(captured.SkippedCounts.ContainsKey(StorageSkipReason.Excluded));
        Assert.Equal(4, captured.Totals.FileCount);
    }

    [Fact]
    public void FileWriter_WritesUtf8WithoutBomAndRequiresConfirmedOverwrite()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LaptopCareReportTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var writer = new DiagnosticReportFileWriter();
            var newPath = Path.Combine(directory, "summary.txt");
            var selection = new DiagnosticReportSaveSelection(newPath, false);

            Assert.Equal(DiagnosticReportSaveStatus.Saved, writer.Write(selection, "LaptopCare résumé\n"));
            var bytes = File.ReadAllBytes(newPath);
            Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
            Assert.Equal("LaptopCare résumé\n", File.ReadAllText(newPath));

            var original = File.ReadAllText(newPath);
            Assert.Equal(
                DiagnosticReportSaveStatus.OverwriteRequired,
                writer.Write(new DiagnosticReportSaveSelection(newPath, false), "replacement"));
            Assert.Equal(original, File.ReadAllText(newPath));

            Assert.Equal(
                DiagnosticReportSaveStatus.Saved,
                writer.Write(new DiagnosticReportSaveSelection(newPath, true), "confirmed replacement"));
            Assert.Equal("confirmed replacement", File.ReadAllText(newPath));

            var missingDirectoryPath = Path.Combine(directory, "missing", "report.txt");
            Assert.Equal(
                DiagnosticReportSaveStatus.WriteFailed,
                writer.Write(new DiagnosticReportSaveSelection(missingDirectoryPath, false), "content"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
