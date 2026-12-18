using System.Globalization;
using System.Text;
using LaptopCare.Core.Localization;
using LaptopCare.Core.Measurements;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;

namespace LaptopCare.Core.Diagnostics;

/// <summary>
/// Pure, localised text formatting for one already-captured diagnostic snapshot.
/// It performs no file access, dialog interaction or data collection.
/// </summary>
public static class DiagnosticReportFormatter
{
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static string Format(DiagnosticReportSnapshot snapshot, StringsCatalog catalog)
    {
        var lines = new List<string>
        {
            catalog.Get("Report.Title"),
            "=" + new string('=', catalog.Get("Report.Title").Length - 1),
            catalog.Format("Report.GeneratedByFormat", "LaptopCare", snapshot.AppVersion),
            catalog.Format("Report.ReportTimeFormat", FormatTimestamp(snapshot.ReportTimeUtc)),
            catalog.Get("Report.Format"),
            catalog.Get("Report.Units"),
            string.Empty,
            catalog.Get("Report.AboutHeading"),
            catalog.Get("Report.AboutSnapshot"),
            catalog.Get("Report.AboutObservations"),
            catalog.Get("Report.AboutSizes"),
            catalog.Get("Report.AboutExclusions"),
            string.Empty,
        };

        AppendDashboard(lines, snapshot.Dashboard, catalog);
        lines.Add(string.Empty);
        AppendScan(lines, snapshot.Scan, catalog);
        lines.Add(string.Empty);
        AppendDuplicates(lines, snapshot.Duplicates, catalog);
        lines.Add(string.Empty);
        AppendSoftware(lines, snapshot.Software, catalog);
        lines.Add(string.Empty);
        AppendActivity(lines, snapshot.Activity, catalog);

        return string.Join('\n', lines) + "\n";
    }

    private static void AppendDashboard(
        List<string> lines,
        DiagnosticReportDashboard dashboard,
        StringsCatalog catalog)
    {
        lines.Add(catalog.Get("Report.Section.Dashboard"));
        if (dashboard.RefreshedAtUtc is { } refreshedAt)
        {
            lines.Add(catalog.Format("Report.Dashboard.LastRefreshed", FormatTimestamp(refreshedAt)));
        }

        lines.Add(catalog.Format("Report.Dashboard.Outcome", StateText(Combine(dashboard.Drives.State, dashboard.Memory.State), catalog)));
        lines.Add(catalog.Format("Report.Dashboard.Drives", StateText(dashboard.Drives.State, catalog)));
        AppendErrorCategory(lines, dashboard.Drives.ErrorCategory, catalog);
        if (dashboard.Drives.State is DiagnosticReportDataState.Available
            or DiagnosticReportDataState.Partial
            or DiagnosticReportDataState.Unknown)
        {
            lines.Add(catalog.Format("Report.Dashboard.DrivesMeasured", dashboard.Drives.DriveCount));
            lines.Add(catalog.Format("Report.Dashboard.DrivesKnown", dashboard.Drives.KnownCapacityDriveCount));
            lines.Add(catalog.Format("Report.Dashboard.TotalCapacity", FormatSize(dashboard.Drives.TotalBytes, catalog)));
            lines.Add(catalog.Format("Report.Dashboard.FreeSpace", FormatSize(dashboard.Drives.FreeBytes, catalog)));
            lines.Add(catalog.Format("Report.Dashboard.UsedSpace", FormatSize(dashboard.Drives.UsedBytes, catalog)));
        }

        lines.Add(catalog.Format("Report.Dashboard.Memory", StateText(dashboard.Memory.State, catalog)));
        AppendErrorCategory(lines, dashboard.Memory.ErrorCategory, catalog);
        if (dashboard.Memory.State is DiagnosticReportDataState.Available
            or DiagnosticReportDataState.Partial
            or DiagnosticReportDataState.Unknown)
        {
            lines.Add(catalog.Format("Report.Dashboard.MemoryTotal", FormatSize(dashboard.Memory.TotalBytes, catalog)));
            lines.Add(catalog.Format("Report.Dashboard.MemoryAvailable", FormatSize(dashboard.Memory.AvailableBytes, catalog)));
            lines.Add(catalog.Format("Report.Dashboard.MemoryUsed", FormatSize(dashboard.Memory.UsedBytes, catalog)));
        }
    }

    private static void AppendScan(
        List<string> lines,
        DiagnosticReportScan? scan,
        StringsCatalog catalog)
    {
        lines.Add(catalog.Get("Report.Section.Scan"));
        if (scan is null)
        {
            lines.Add(catalog.Format("Report.Scan.Result", StateText(DiagnosticReportDataState.NotCollected, catalog)));
            return;
        }

        lines.Add(catalog.Format("Report.Scan.Result", StateText(scan.State, catalog)));
        lines.Add(catalog.Format("Report.Started", FormatTimestamp(scan.StartedAtUtc)));
        lines.Add(catalog.Format("Report.Completed", FormatTimestamp(scan.CompletedAtUtc)));
        lines.Add(catalog.Format("Report.Scan.Files", scan.Totals.FileCount));
        lines.Add(catalog.Format("Report.Scan.Directories", scan.Totals.DirectoryCount));
        lines.Add(catalog.Format("Report.Scan.Logical", FormatSize(scan.Totals.LogicalBytes, catalog)));
        lines.Add(catalog.Format("Report.Scan.Allocated", FormatSize(scan.Totals.AllocatedBytes, catalog)));
        lines.Add(catalog.Format("Report.Scan.AllocatedUnknownFiles", scan.Totals.AllocatedUnknownFileCount));
        lines.Add(catalog.Format("Report.Scan.IdentityUnknownFiles", scan.Totals.IdentityUnknownFileCount));
        lines.Add(catalog.Format("Report.Scan.DeduplicatedFiles", scan.Totals.DeduplicatedFileCount));
        AppendSkippedCounts(lines, scan.SkippedTotalCount, scan.SkippedCounts, catalog);
        if (scan.RejectionReason != FolderScopeRejectionReason.None)
        {
            lines.Add(catalog.Format(
                "Report.RejectionCategory",
                catalog.FolderScopeRejectionText(scan.RejectionReason)));
        }
    }

    private static void AppendDuplicates(
        List<string> lines,
        DiagnosticReportDuplicates? duplicates,
        StringsCatalog catalog)
    {
        lines.Add(catalog.Get("Report.Section.Duplicates"));
        if (duplicates is null)
        {
            lines.Add(catalog.Format("Report.Duplicates.Result", StateText(DiagnosticReportDataState.NotCollected, catalog)));
            return;
        }

        lines.Add(catalog.Format("Report.Duplicates.Result", StateText(duplicates.State, catalog)));
        lines.Add(catalog.Format("Report.Started", FormatTimestamp(duplicates.StartedAtUtc)));
        lines.Add(catalog.Format("Report.Completed", FormatTimestamp(duplicates.CompletedAtUtc)));
        lines.Add(catalog.Format("Report.Duplicates.InputFiles", duplicates.InputFileCount));
        lines.Add(catalog.Format("Report.Duplicates.SizeCandidates", duplicates.SizeCandidateFileCount));
        lines.Add(catalog.Format("Report.Duplicates.Hashed", duplicates.HashedFileCount));
        lines.Add(catalog.Format("Report.Duplicates.Groups", duplicates.ConfirmedGroupCount));
        lines.Add(catalog.Format("Report.Duplicates.Files", duplicates.ConfirmedFileCount));
        lines.Add(catalog.Format(
            "Report.Duplicates.SharedLogical",
            FormatSize(duplicates.PotentialSharedLogicalBytes, catalog)));
        lines.Add(catalog.Format("Report.Duplicates.Unmatched", duplicates.UnmatchedCandidateFileCount));
        AppendSkippedCounts(lines, duplicates.SkippedTotalCount, duplicates.SkippedCounts, catalog);
        if (duplicates.RejectionReason != FolderScopeRejectionReason.None)
        {
            lines.Add(catalog.Format(
                "Report.RejectionCategory",
                catalog.FolderScopeRejectionText(duplicates.RejectionReason)));
        }
    }

    private static void AppendSoftware(
        List<string> lines,
        DiagnosticReportSoftware? software,
        StringsCatalog catalog)
    {
        lines.Add(catalog.Get("Report.Section.Software"));
        if (software is null)
        {
            lines.Add(catalog.Format("Report.Software.Result", StateText(DiagnosticReportDataState.NotCollected, catalog)));
            return;
        }

        lines.Add(catalog.Format("Report.Software.Result", StateText(software.State, catalog)));
        if (software.StartedAtUtc is { } startedAt)
        {
            lines.Add(catalog.Format("Report.Started", FormatTimestamp(startedAt)));
        }

        if (software.CompletedAtUtc is { } completedAt)
        {
            lines.Add(catalog.Format("Report.Completed", FormatTimestamp(completedAt)));
        }

        AppendErrorCategory(lines, software.ErrorCategory, catalog);
        if (software.ApplicationCount is { } applicationCount)
        {
            lines.Add(catalog.Format("Report.Software.Applications", applicationCount));
        }

        if (software.MissingInstallDateCount is { } missingDates)
        {
            lines.Add(catalog.Format("Report.Software.MissingDate", missingDates));
        }

        if (software.MissingEstimatedSizeCount is { } missingSizes)
        {
            lines.Add(catalog.Format("Report.Software.MissingSize", missingSizes));
        }

        if (software.DuplicateViewAliasCount is { } aliases)
        {
            lines.Add(catalog.Format("Report.Software.Aliases", aliases));
        }

        if (software.SkippedTotalCount is { } skippedTotal && software.SkippedCounts is { } skippedCounts)
        {
            AppendSkippedCounts(lines, skippedTotal, skippedCounts, catalog);
        }

        lines.Add(catalog.Get("Report.Software.Note"));
    }

    private static void AppendActivity(
        List<string> lines,
        DiagnosticReportActivity activity,
        StringsCatalog catalog)
    {
        lines.Add(catalog.Get("Report.Section.Activity"));
        lines.Add(catalog.Format("Report.Activity.State", StateText(activity.State, catalog)));
        if (activity.EntryCount is { } count)
        {
            lines.Add(catalog.Format("Report.Activity.Entries", count));
        }
    }

    private static void AppendSkippedCounts<TReason>(
        List<string> lines,
        int skippedTotal,
        IReadOnlyDictionary<TReason, int> skippedCounts,
        StringsCatalog catalog)
        where TReason : struct, Enum
    {
        lines.Add(catalog.Format("Report.Skipped", skippedTotal));
        foreach (var reason in Enum.GetValues<TReason>())
        {
            if (!skippedCounts.TryGetValue(reason, out var count) || count <= 0)
            {
                continue;
            }

            var label = reason switch
            {
                StorageSkipReason storageReason => catalog.FolderSkipReasonText(storageReason),
                InstalledSoftwareSkipReason softwareReason => catalog.InstalledSoftwareSkipReasonText(softwareReason),
                _ => reason.ToString(),
            };
            lines.Add("  " + catalog.Format("Report.SkippedLine", label, count));
        }
    }

    private static void AppendErrorCategory(
        List<string> lines,
        ErrorCategory? category,
        StringsCatalog catalog)
    {
        if (category is { } value && value != ErrorCategory.None)
        {
            lines.Add("  " + catalog.Format("Report.ErrorCategory", catalog.ErrorText(value)));
        }
    }

    private static DiagnosticReportDataState Combine(
        DiagnosticReportDataState drives,
        DiagnosticReportDataState memory)
    {
        var states = new[] { drives, memory };
        if (states.Contains(DiagnosticReportDataState.Failed))
        {
            return DiagnosticReportDataState.Failed;
        }

        if (states.Contains(DiagnosticReportDataState.Cancelled))
        {
            return DiagnosticReportDataState.Cancelled;
        }

        if (states.All(state => state == DiagnosticReportDataState.NotCollected))
        {
            return DiagnosticReportDataState.NotCollected;
        }

        if (states.Contains(DiagnosticReportDataState.Partial))
        {
            return DiagnosticReportDataState.Partial;
        }

        if (states.Contains(DiagnosticReportDataState.Unknown))
        {
            return DiagnosticReportDataState.Unknown;
        }

        return DiagnosticReportDataState.Available;
    }

    private static string StateText(DiagnosticReportDataState state, StringsCatalog catalog) =>
        catalog.Get($"Report.State.{state}");

    private static string FormatTimestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static string FormatSize(long? bytes, StringsCatalog catalog)
    {
        if (bytes is not { } value || value < 0)
        {
            return StateText(DiagnosticReportDataState.Unknown, catalog);
        }

        return catalog.Format(
            "Report.SizeFormat",
            ByteSizeFormatter.Format(value),
            value.ToString(CultureInfo.InvariantCulture));
    }
}
