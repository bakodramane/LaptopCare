namespace LaptopCare.Core.Storage;

/// <summary>
/// Overall result of one supervised recycling execution attempt. Refused means
/// nothing was submitted. Stopped means at least one operation was submitted but
/// its final effect is not established. No result is written to disk.
/// </summary>
public enum DuplicateRecyclingExecutionOutcome
{
    Completed,
    CompletedWithFailures,
    Cancelled,
    Stopped,
    Refused,
}

/// <summary>
/// Per-candidate state. Submitted is deliberately distinct from Recycled: it
/// means the operation was handed to the boundary, but no positive evidence
/// established that the validated file identity reached the Recycle Bin.
/// </summary>
public enum DuplicateRecyclingCandidateState
{
    NotAttempted,
    Cancelled,
    Submitted,
    Recycled,
    Failed,
}

public enum DuplicateRecyclingExecutionFailureReason
{
    None,
    NotConfirmed,
    InvalidOrUnavailablePlan,
    RequestStale,
    AlreadyAttempted,
    ExecutionInProgress,
    ExecutionBoundaryNotSafe,
    NoComparisonCopy,
    CandidateChangedOrReplaced,
    CandidateMissing,
    CandidateUnreadable,
    CandidateUnsafeOrScopeRejected,
    ComparisonCopyChangedOrReplaced,
    ComparisonCopyMissing,
    ComparisonCopyUnreadable,
    ComparisonCopyUnsafeOrScopeRejected,
    ContentMismatch,
    BoundaryFailed,
    BoundaryOutcomeUnknown,
}

/// <summary>
/// What the execution boundary can establish for one submitted operation.
/// Recycled requires positive evidence that the exact validated identity was
/// recycled. Failed means it was established that it was not recycled. Submitted
/// means the request was accepted but the final effect is not established.
/// </summary>
public enum DuplicateRecyclingBoundaryOutcome
{
    Recycled,
    Failed,
    Submitted,
}

public sealed record DuplicateRecyclingBoundaryResult(
    DuplicateRecyclingBoundaryOutcome Outcome);

/// <summary>
/// The exact validated target passed to the execution boundary. The boundary
/// contract requires an operation that acts only on this volume, file ID, size,
/// last-write time and content state without following a replaced path. No real
/// Windows implementation of this contract is provided.
/// </summary>
public sealed record DuplicateRecyclingBoundaryTarget(
    string RootPath,
    ScannedFile Candidate);

/// <summary>
/// Explicit, in-memory confirmation tied to one exact plan, discovery result and
/// selection version. It is never persisted and cannot be created without an
/// explicit confirmation decision.
/// </summary>
public sealed record DuplicateRecyclingConfirmation(
    DuplicateRecyclingPlan Plan,
    DuplicateDiscoveryResult DiscoveryResult,
    long SelectionVersion,
    DateTimeOffset ConfirmedAtUtc)
{
    public static DuplicateRecyclingConfirmation? Create(
        DuplicateRecyclingPlan plan,
        bool explicitlyConfirmed,
        DateTimeOffset confirmedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!explicitlyConfirmed || !plan.CanPropose || plan.SelectedCount == 0)
        {
            return null;
        }

        return new DuplicateRecyclingConfirmation(
            plan,
            plan.Result,
            plan.SelectionVersion,
            confirmedAtUtc);
    }
}

public sealed record DuplicateRecyclingGroupExecutionRequest(
    int GroupIndex,
    IReadOnlyList<ScannedFile> ProposedCandidates,
    ScannedFile? ComparisonCopy);

/// <summary>
/// Immutable execution snapshot captured before worker execution. It contains the
/// exact confirmation, root, selected candidates and one unselected comparison
/// copy per affected group. Execution never enumerates the mutable plan or picks a
/// replacement comparison copy.
/// </summary>
public sealed record DuplicateRecyclingExecutionRequest(
    DuplicateRecyclingConfirmation Confirmation,
    string RootPath,
    IReadOnlyList<DuplicateRecyclingGroupExecutionRequest> Groups)
{
    public static DuplicateRecyclingExecutionRequest Capture(
        DuplicateRecyclingPlan plan,
        DuplicateRecyclingConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(confirmation);

        var selectedByGroup = plan.SelectedCandidates
            .GroupBy(candidate => candidate.GroupIndex)
            .OrderBy(group => group.Key)
            .ToArray();
        var groups = new DuplicateRecyclingGroupExecutionRequest[selectedByGroup.Length];
        for (var index = 0; index < selectedByGroup.Length; index++)
        {
            var selected = selectedByGroup[index];
            var candidates = selected.Select(item => item.File).ToArray();
            var candidateIdentities = candidates
                .Where(file => file.Identity is not null)
                .Select(file => file.Identity!.Value)
                .ToHashSet();
            var group = plan.Result.Groups.FirstOrDefault(candidate => candidate.Index == selected.Key);
            var comparisonCopy = group?.Files.FirstOrDefault(file =>
                file.Identity is { } identity && !candidateIdentities.Contains(identity));
            groups[index] = new DuplicateRecyclingGroupExecutionRequest(
                selected.Key,
                Array.AsReadOnly(candidates),
                comparisonCopy);
        }

        return new DuplicateRecyclingExecutionRequest(
            confirmation,
            plan.Result.RootPath,
            Array.AsReadOnly(groups));
    }
}

public sealed record DuplicateRecyclingCandidateResult(
    int GroupIndex,
    ScannedFile Candidate,
    DuplicateRecyclingCandidateState State,
    DuplicateRecyclingExecutionFailureReason FailureReason = DuplicateRecyclingExecutionFailureReason.None);

/// <summary>
/// In-memory outcome of one execution attempt. Paths and identities stay in memory
/// only and are never written to activity history, logs or saved files.
/// </summary>
public sealed record DuplicateRecyclingExecutionResult(
    DuplicateRecyclingPlan Plan,
    DuplicateDiscoveryResult DiscoveryResult,
    long SelectionVersion,
    DuplicateRecyclingExecutionOutcome Outcome,
    DuplicateRecyclingExecutionFailureReason RefusalReason,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<DuplicateRecyclingCandidateResult> Candidates);
