namespace LaptopCare.Core.Storage;

/// <summary>
/// Overall result of an explicit read-only check of a proposed recycling plan.
/// A passed check is a point-in-time observation, not permission to recycle.
/// </summary>
public enum DuplicateRevalidationOutcome
{
    Passed,
    Failed,
    Cancelled,
}

public enum DuplicateRevalidationGroupOutcome
{
    Passed,
    Failed,
    Cancelled,
    Skipped,
}

public enum DuplicateRevalidationRole
{
    ProposedCandidate,
    UnselectedComparisonCopy,
}

public enum DuplicateRevalidationFailureReason
{
    None,
    ChangedOrReplaced,
    Missing,
    Unreadable,
    UnsafeOrScopeRejected,
    ContentMismatch,
    NoComparisonCopy,
}

/// <summary>
/// Read-only check result for one affected duplicate group. No original, keeper or
/// replacement comparison copy is chosen and no selection is changed.
/// </summary>
public sealed record DuplicateRevalidationGroupResult(
    int GroupIndex,
    DuplicateRevalidationGroupOutcome Outcome,
    int ProposedCandidateCount,
    DuplicateRevalidationFailureReason FailureReason = DuplicateRevalidationFailureReason.None,
    DuplicateRevalidationRole? FailedRole = null,
    string? FailedPath = null);

/// <summary>
/// In-memory result of checking one exact plan selection. The result is bound to the
/// exact plan and discovery result instances and to the plan selection version; any
/// selection, plan or result change invalidates it.
/// </summary>
public sealed record DuplicateRevalidationResult(
    DuplicateRecyclingPlan Plan,
    DuplicateDiscoveryResult DiscoveryResult,
    long SelectionVersion,
    DuplicateRevalidationOutcome Outcome,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<DuplicateRevalidationGroupResult> Groups);

/// <summary>
/// Immutable snapshot of the work for one explicit revalidation request. It is
/// captured on the calling thread before worker execution and contains exact plan
/// and result identities, the selection version and one comparison copy per group.
/// </summary>
public sealed record DuplicateRevalidationGroupRequest(
    int GroupIndex,
    IReadOnlyList<ScannedFile> ProposedCandidates,
    ScannedFile? ComparisonCopy);

public sealed record DuplicateRevalidationRequest(
    DuplicateRecyclingPlan Plan,
    DuplicateDiscoveryResult DiscoveryResult,
    long SelectionVersion,
    string RootPath,
    IReadOnlyList<DuplicateRevalidationGroupRequest> Groups);

/// <summary>
/// Holds the current revalidation check result in memory and rejects it when the
/// plan, discovery result or selection version no longer matches.
/// </summary>
public sealed class DuplicateRevalidationSession
{
    public DuplicateRevalidationResult? Current { get; private set; }

    public void Set(DuplicateRevalidationResult? result) => Current = result;

    public void Clear() => Current = null;

    public bool IsCurrent(DuplicateRecyclingPlan? plan, DuplicateDiscoveryResult? discoveryResult) =>
        Current is { } check &&
        plan is not null &&
        discoveryResult is not null &&
        ReferenceEquals(check.Plan, plan) &&
        ReferenceEquals(check.DiscoveryResult, discoveryResult) &&
        ReferenceEquals(plan.Result, discoveryResult) &&
        check.SelectionVersion == plan.SelectionVersion;
}
