using System.Globalization;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Software;

namespace LaptopCare.Application.Services;

/// <summary>
/// Read-only installed-software inventory over supported registry sources. The
/// platform reader runs on a worker thread; overlapping requests are rejected and
/// cancellation returns an incomplete, distinct result. Access failures are
/// isolated and make the outcome Partial.
/// </summary>
public sealed class InstalledSoftwareService
{
    public const int MaximumStoredSkippedItems = 200;

    private static readonly HashSet<string> UpdateReleaseTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Update",
        "Hotfix",
        "Security Update",
    };

    private readonly IInstalledSoftwareReader _reader;
    private readonly IClock _clock;
    private int _loading;

    public InstalledSoftwareService(IInstalledSoftwareReader reader, IClock clock)
    {
        _reader = reader;
        _clock = clock;
    }

    public bool IsLoading => Volatile.Read(ref _loading) == 1;

    /// <exception cref="InstalledSoftwareInProgressException">Another inventory is running.</exception>
    public async Task<InstalledSoftwareInventoryResult> GetInventoryAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _loading, 1, 0) != 0)
        {
            throw new InstalledSoftwareInProgressException();
        }

        var startedAt = _clock.UtcNow;
        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return BuildEmptyResult(InstalledSoftwareOutcome.Cancelled, startedAt, _clock.UtcNow);
            }

            InstalledSoftwareReadResult read;
            try
            {
                read = await Task.Run(() => _reader.Read(cancellationToken), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return BuildEmptyResult(InstalledSoftwareOutcome.Cancelled, startedAt, _clock.UtcNow);
            }

            return BuildResult(read, startedAt, _clock.UtcNow, cancellationToken.IsCancellationRequested);
        }
        finally
        {
            Volatile.Write(ref _loading, 0);
        }
    }

    private static InstalledSoftwareInventoryResult BuildEmptyResult(
        InstalledSoftwareOutcome outcome,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt) =>
        new(
            outcome,
            startedAt,
            completedAt,
            [],
            0,
            [],
            new Dictionary<InstalledSoftwareSkipReason, int>(),
            0,
            false);

    private static InstalledSoftwareInventoryResult BuildResult(
        InstalledSoftwareReadResult read,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        bool cancelled)
    {
        var skipped = new List<InstalledSoftwareIssue>();
        var skipCounts = new Dictionary<InstalledSoftwareSkipReason, int>();
        var skippedTotal = 0;
        var skippedTruncated = false;

        void AddSkipped(InstalledSoftwareIssue issue)
        {
            skippedTotal++;
            skipCounts[issue.Reason] = skipCounts.GetValueOrDefault(issue.Reason) + 1;
            if (skipped.Count < MaximumStoredSkippedItems)
            {
                skipped.Add(issue);
            }
            else
            {
                skippedTruncated = true;
            }
        }

        foreach (var issue in read.Issues)
        {
            AddSkipped(issue);
        }

        // Deterministic source order for view-alias handling: 64-bit before 32-bit
        // within each scope, so the 64-bit view is kept for an identical alias.
        var orderedRecords = read.Records
            .OrderBy(record => record.Scope)
            .ThenBy(record => record.View)
            .ThenBy(record => record.KeyName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var acceptedRegistrations = new List<InstalledSoftwareRecord>();
        var applications = new List<InstalledApplication>();
        var duplicateViewAliases = 0;

        foreach (var record in orderedRecords)
        {
            if (cancelled)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(record.DisplayName))
            {
                AddSkipped(new InstalledSoftwareIssue(record.Scope, record.View, record.KeyName, InstalledSoftwareSkipReason.Unnamed));
                continue;
            }

            if (record.IsSystemComponent)
            {
                AddSkipped(new InstalledSoftwareIssue(record.Scope, record.View, record.KeyName, InstalledSoftwareSkipReason.SystemComponent));
                continue;
            }

            if (IsUpdateEntry(record))
            {
                AddSkipped(new InstalledSoftwareIssue(record.Scope, record.View, record.KeyName, InstalledSoftwareSkipReason.UpdateEntry));
                continue;
            }

            if (acceptedRegistrations.Any(existing => IsSameRegistration(existing, record)))
            {
                duplicateViewAliases++;
                continue;
            }

            acceptedRegistrations.Add(record);
            applications.Add(new InstalledApplication(
                record.DisplayName.Trim(),
                NormalizeOptional(record.DisplayVersion),
                NormalizeOptional(record.Publisher),
                ParseInstallDate(record.InstallDate),
                ConvertEstimatedSize(record.EstimatedSizeKb),
                record.Scope,
                record.View));
        }

        var sortedApplications = applications
            .OrderBy(application => application.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(application => application.Version, StringComparer.OrdinalIgnoreCase)
            .ThenBy(application => application.Publisher, StringComparer.OrdinalIgnoreCase)
            .ThenBy(application => application.Scope)
            .ThenBy(application => application.View)
            .ToArray();

        var hasReadFailures =
            skipCounts.GetValueOrDefault(InstalledSoftwareSkipReason.AccessDenied) > 0 ||
            skipCounts.GetValueOrDefault(InstalledSoftwareSkipReason.ReadFailed) > 0 ||
            skipCounts.GetValueOrDefault(InstalledSoftwareSkipReason.Unknown) > 0;

        var outcome = cancelled
            ? InstalledSoftwareOutcome.Cancelled
            : hasReadFailures
                ? InstalledSoftwareOutcome.Partial
                : InstalledSoftwareOutcome.Complete;

        return new InstalledSoftwareInventoryResult(
            outcome,
            startedAt,
            completedAt,
            sortedApplications,
            duplicateViewAliases,
            skipped.ToArray(),
            new Dictionary<InstalledSoftwareSkipReason, int>(skipCounts),
            skippedTotal,
            skippedTruncated);
    }

    private static bool IsUpdateEntry(InstalledSoftwareRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.ParentKeyName))
        {
            return true;
        }

        return record.ReleaseType is not null && UpdateReleaseTypes.Contains(record.ReleaseType.Trim());
    }

    /// <summary>
    /// The same registry key can be visible through both views (for example a
    /// shared current-user key). Only identical metadata for the same scope and key
    /// is merged; distinct entries, including per-user and per-machine copies, stay
    /// separate with their scope and view labels.
    /// </summary>
    private static bool IsSameRegistration(InstalledSoftwareRecord left, InstalledSoftwareRecord right) =>
        left.Scope == right.Scope &&
        string.Equals(left.KeyName, right.KeyName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.DisplayName?.Trim(), right.DisplayName?.Trim(), StringComparison.Ordinal) &&
        string.Equals(NormalizeOptional(left.DisplayVersion), NormalizeOptional(right.DisplayVersion), StringComparison.Ordinal) &&
        string.Equals(NormalizeOptional(left.Publisher), NormalizeOptional(right.Publisher), StringComparison.Ordinal) &&
        string.Equals(left.InstallDate?.Trim(), right.InstallDate?.Trim(), StringComparison.Ordinal) &&
        left.EstimatedSizeKb == right.EstimatedSizeKb &&
        left.IsSystemComponent == right.IsSystemComponent &&
        string.Equals(NormalizeOptional(left.ParentKeyName), NormalizeOptional(right.ParentKeyName), StringComparison.Ordinal) &&
        string.Equals(NormalizeOptional(left.ReleaseType), NormalizeOptional(right.ReleaseType), StringComparison.Ordinal);

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    private static DateOnly? ParseInstallDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateOnly.TryParseExact(
            value.Trim(),
            "yyyyMMdd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;
    }

    private static long? ConvertEstimatedSize(long? estimatedSizeKb)
    {
        if (estimatedSizeKb is not > 0)
        {
            return null;
        }

        if (estimatedSizeKb > long.MaxValue / 1024)
        {
            return null;
        }

        return estimatedSizeKb.Value * 1024;
    }
}
