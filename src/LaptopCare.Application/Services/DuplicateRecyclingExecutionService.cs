using System.Buffers;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Services;

/// <summary>
/// Portable state model for supervised duplicate recycling. It performs fresh
/// validation through the safe content reader, enforces one fixed unselected
/// comparison copy per group, calls an injected execution boundary one candidate at
/// a time, and records honest per-candidate outcomes. There is no production
/// boundary and no filesystem write, deletion, persistence or UI wiring here.
/// </summary>
public sealed class DuplicateRecyclingExecutionService
{
    public const int ContentBufferBytes = 64 * 1024;

    private readonly IStorageFileSystem _fileSystem;
    private readonly IStorageContentReader _contentReader;
    private readonly IDuplicateRecyclingExecutionBoundary _boundary;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private readonly HashSet<DuplicateRecyclingConfirmation> _attempted =
        new(ReferenceEqualityComparer.Instance);
    private bool _running;

    public DuplicateRecyclingExecutionService(
        IStorageFileSystem fileSystem,
        IStorageContentReader contentReader,
        IDuplicateRecyclingExecutionBoundary boundary,
        IClock clock)
    {
        _fileSystem = fileSystem;
        _contentReader = contentReader;
        _boundary = boundary;
        _clock = clock;
    }

    public async Task<DuplicateRecyclingExecutionResult> ExecuteAsync(
        DuplicateRecyclingPlan plan,
        DuplicateRecyclingConfirmation? confirmation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var startedAt = _clock.UtcNow;

        if (confirmation is null)
        {
            return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.NotConfirmed);
        }

        if (!ReferenceEquals(confirmation.Plan, plan) ||
            !ReferenceEquals(confirmation.DiscoveryResult, plan.Result) ||
            confirmation.SelectionVersion != plan.SelectionVersion)
        {
            return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.RequestStale);
        }

        if (!plan.CanPropose || plan.SelectedCount == 0)
        {
            return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.InvalidOrUnavailablePlan);
        }

        if (!_boundary.GuaranteesIdentityBoundRecycling)
        {
            return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.ExecutionBoundaryNotSafe);
        }

        // Capture on the calling thread before worker execution. The snapshot
        // fixes the exact proposed candidates and one unselected comparison copy
        // per group; execution never enumerates the mutable plan again.
        var request = DuplicateRecyclingExecutionRequest.Capture(plan, confirmation);
        lock (_gate)
        {
            if (_running)
            {
                return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.ExecutionInProgress);
            }

            if (_attempted.Contains(confirmation))
            {
                return Refuse(plan, startedAt, DuplicateRecyclingExecutionFailureReason.AlreadyAttempted);
            }

            _attempted.Add(confirmation);
            _running = true;
        }

        try
        {
            return await Task.Run(
                    () => ExecuteCoreAsync(request, startedAt, cancellationToken),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
            }
        }
    }

    private async Task<DuplicateRecyclingExecutionResult> ExecuteCoreAsync(
        DuplicateRecyclingExecutionRequest request,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        var results = new List<DuplicateRecyclingCandidateResult>();
        var stopForCancellation = false;
        var stopForUnknown = false;

        foreach (var group in request.Groups)
        {
            if (stopForUnknown)
            {
                AddRemaining(results, group, DuplicateRecyclingCandidateState.NotAttempted, 0, null);
                continue;
            }

            if (stopForCancellation)
            {
                AddRemaining(results, group, DuplicateRecyclingCandidateState.Cancelled, 0, null);
                continue;
            }

            if (group.ComparisonCopy is null)
            {
                AddRemaining(
                    results,
                    group,
                    DuplicateRecyclingCandidateState.Failed,
                    0,
                    DuplicateRecyclingExecutionFailureReason.NoComparisonCopy);
                continue;
            }

            for (var index = 0; index < group.ProposedCandidates.Count; index++)
            {
                var candidate = group.ProposedCandidates[index];
                if (stopForUnknown)
                {
                    results.Add(Result(group, candidate, DuplicateRecyclingCandidateState.NotAttempted));
                    continue;
                }

                if (stopForCancellation || cancellationToken.IsCancellationRequested)
                {
                    stopForCancellation = true;
                    results.Add(Result(group, candidate, DuplicateRecyclingCandidateState.Cancelled));
                    continue;
                }

                var validation = await ValidatePairAsync(
                        candidate,
                        group.ComparisonCopy,
                        request.RootPath,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (validation.Cancelled)
                {
                    stopForCancellation = true;
                    results.Add(Result(group, candidate, DuplicateRecyclingCandidateState.Cancelled));
                    continue;
                }

                if (validation.Reason != DuplicateRecyclingExecutionFailureReason.None)
                {
                    results.Add(Result(
                        group,
                        candidate,
                        DuplicateRecyclingCandidateState.Failed,
                        validation.Reason));
                    if (validation.BlocksGroup)
                    {
                        AddRemaining(
                            results,
                            group,
                            DuplicateRecyclingCandidateState.Failed,
                            index + 1,
                            validation.Reason);
                        break;
                    }

                    continue;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    stopForCancellation = true;
                    results.Add(Result(group, candidate, DuplicateRecyclingCandidateState.Cancelled));
                    continue;
                }

                DuplicateRecyclingBoundaryOutcome boundaryOutcome;
                try
                {
                    // Cancellation is intentionally not passed into the boundary.
                    // Once a candidate is submitted, the operation's actual result
                    // is recorded; cancellation stops only later candidates.
                    var boundaryResult = await _boundary
                        .RecycleAsync(new DuplicateRecyclingBoundaryTarget(request.RootPath, candidate))
                        .ConfigureAwait(false);
                    boundaryOutcome = boundaryResult.Outcome;
                }
                catch (Exception)
                {
                    // An exception does not prove that nothing happened. Treat it
                    // as submitted with an unknown effect and stop scheduling.
                    results.Add(Result(
                        group,
                        candidate,
                        DuplicateRecyclingCandidateState.Submitted,
                        DuplicateRecyclingExecutionFailureReason.BoundaryOutcomeUnknown));
                    stopForUnknown = true;
                    continue;
                }

                switch (boundaryOutcome)
                {
                    case DuplicateRecyclingBoundaryOutcome.Recycled:
                        results.Add(Result(group, candidate, DuplicateRecyclingCandidateState.Recycled));
                        break;
                    case DuplicateRecyclingBoundaryOutcome.Failed:
                        results.Add(Result(
                            group,
                            candidate,
                            DuplicateRecyclingCandidateState.Failed,
                            DuplicateRecyclingExecutionFailureReason.BoundaryFailed));
                        break;
                    case DuplicateRecyclingBoundaryOutcome.Submitted:
                        results.Add(Result(
                            group,
                            candidate,
                            DuplicateRecyclingCandidateState.Submitted,
                            DuplicateRecyclingExecutionFailureReason.BoundaryOutcomeUnknown));
                        stopForUnknown = true;
                        break;
                    default:
                        results.Add(Result(
                            group,
                            candidate,
                            DuplicateRecyclingCandidateState.Submitted,
                            DuplicateRecyclingExecutionFailureReason.BoundaryOutcomeUnknown));
                        stopForUnknown = true;
                        break;
                }
            }
        }

        var outcome = results.Any(result => result.State == DuplicateRecyclingCandidateState.Submitted)
            ? DuplicateRecyclingExecutionOutcome.Stopped
            : results.Any(result => result.State == DuplicateRecyclingCandidateState.Cancelled)
                ? DuplicateRecyclingExecutionOutcome.Cancelled
                : results.Any(result => result.State == DuplicateRecyclingCandidateState.Failed)
                    ? DuplicateRecyclingExecutionOutcome.CompletedWithFailures
                    : DuplicateRecyclingExecutionOutcome.Completed;

        return new DuplicateRecyclingExecutionResult(
            request.Confirmation.Plan,
            request.Confirmation.DiscoveryResult,
            request.Confirmation.SelectionVersion,
            outcome,
            DuplicateRecyclingExecutionFailureReason.None,
            startedAt,
            _clock.UtcNow,
            results.ToArray());
    }

    private DuplicateRecyclingExecutionResult Refuse(
        DuplicateRecyclingPlan plan,
        DateTimeOffset startedAt,
        DuplicateRecyclingExecutionFailureReason reason)
    {
        var candidates = plan.SelectedCandidates
            .Select(candidate => new DuplicateRecyclingCandidateResult(
                candidate.GroupIndex,
                candidate.File,
                DuplicateRecyclingCandidateState.NotAttempted))
            .ToArray();
        return new DuplicateRecyclingExecutionResult(
            plan,
            plan.Result,
            plan.SelectionVersion,
            DuplicateRecyclingExecutionOutcome.Refused,
            reason,
            startedAt,
            _clock.UtcNow,
            candidates);
    }

    private static void AddRemaining(
        List<DuplicateRecyclingCandidateResult> results,
        DuplicateRecyclingGroupExecutionRequest group,
        DuplicateRecyclingCandidateState state,
        int startIndex,
        DuplicateRecyclingExecutionFailureReason? reason)
    {
        for (var index = startIndex; index < group.ProposedCandidates.Count; index++)
        {
            results.Add(Result(group, group.ProposedCandidates[index], state, reason));
        }
    }

    private static DuplicateRecyclingCandidateResult Result(
        DuplicateRecyclingGroupExecutionRequest group,
        ScannedFile candidate,
        DuplicateRecyclingCandidateState state,
        DuplicateRecyclingExecutionFailureReason? reason = null) =>
        new(
            group.GroupIndex,
            candidate,
            state,
            reason ?? DuplicateRecyclingExecutionFailureReason.None);

    private async Task<PairValidation> ValidatePairAsync(
        ScannedFile candidate,
        ScannedFile comparisonCopy,
        string root,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return PairValidation.CancelledResult;
        }

        if (!IsExpectedFileSafe(candidate, root))
        {
            return new PairValidation(
                DuplicateRecyclingExecutionFailureReason.CandidateUnsafeOrScopeRejected,
                BlocksGroup: false,
                Cancelled: false);
        }

        if (!IsExpectedFileSafe(comparisonCopy, root))
        {
            return new PairValidation(
                DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnsafeOrScopeRejected,
                BlocksGroup: true,
                Cancelled: false);
        }

        IStorageContentStream? candidateStream = null;
        IStorageContentStream? comparisonStream = null;
        byte[]? candidateBuffer = null;
        byte[]? comparisonBuffer = null;
        try
        {
            try
            {
                candidateStream = _contentReader.OpenContent(candidate, root, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return PairValidation.CancelledResult;
            }
            catch (Exception ex)
            {
                return new PairValidation(
                    FailureFor(ex, isComparisonCopy: false),
                    BlocksGroup: false,
                    Cancelled: false);
            }

            try
            {
                comparisonStream = _contentReader.OpenContent(comparisonCopy, root, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return PairValidation.CancelledResult;
            }
            catch (Exception ex)
            {
                return new PairValidation(
                    FailureFor(ex, isComparisonCopy: true),
                    BlocksGroup: true,
                    Cancelled: false);
            }

            candidateBuffer = ArrayPool<byte>.Shared.Rent(ContentBufferBytes);
            comparisonBuffer = ArrayPool<byte>.Shared.Rent(ContentBufferBytes);
            var equal = true;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int candidateRead;
                int comparisonRead;
                try
                {
                    candidateRead = await BoundedContentReader.ReadChunkAsync(
                            candidateStream.Content,
                            candidateBuffer,
                            ContentBufferBytes,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return PairValidation.CancelledResult;
                }
                catch (Exception ex)
                {
                    return new PairValidation(
                        FailureFor(ex, isComparisonCopy: false),
                        BlocksGroup: false,
                        Cancelled: false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    comparisonRead = await BoundedContentReader.ReadChunkAsync(
                            comparisonStream.Content,
                            comparisonBuffer,
                            ContentBufferBytes,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return PairValidation.CancelledResult;
                }
                catch (Exception ex)
                {
                    return new PairValidation(
                        FailureFor(ex, isComparisonCopy: true),
                        BlocksGroup: true,
                        Cancelled: false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (candidateRead != comparisonRead ||
                    !candidateBuffer.AsSpan(0, candidateRead)
                        .SequenceEqual(comparisonBuffer.AsSpan(0, comparisonRead)))
                {
                    equal = false;
                    break;
                }

                if (candidateRead == 0)
                {
                    break;
                }
            }

            if (!equal)
            {
                return new PairValidation(
                    DuplicateRecyclingExecutionFailureReason.ContentMismatch,
                    BlocksGroup: false,
                    Cancelled: false);
            }

            try
            {
                candidateStream.VerifyUnchanged();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return PairValidation.CancelledResult;
            }
            catch (Exception ex)
            {
                return new PairValidation(
                    FailureFor(ex, isComparisonCopy: false),
                    BlocksGroup: false,
                    Cancelled: false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                comparisonStream.VerifyUnchanged();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return PairValidation.CancelledResult;
            }
            catch (Exception ex)
            {
                return new PairValidation(
                    FailureFor(ex, isComparisonCopy: true),
                    BlocksGroup: true,
                    Cancelled: false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return default;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return PairValidation.CancelledResult;
        }
        finally
        {
            if (candidateBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(candidateBuffer);
            }

            if (comparisonBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(comparisonBuffer);
            }

            comparisonStream?.Dispose();
            candidateStream?.Dispose();
        }
    }

    private bool IsExpectedFileSafe(ScannedFile file, string root)
    {
        if (file.Identity is null)
        {
            return false;
        }

        if (!WindowsPath.TryNormalizeLocalPath(file.FullPath, out var normalized) ||
            !WindowsPath.TryNormalizeLocalPath(root, out var normalizedRoot) ||
            WindowsPath.IsSamePath(normalized, normalizedRoot) ||
            !WindowsPath.IsUnderOrEqual(normalized, normalizedRoot))
        {
            return false;
        }

        return !_fileSystem.IsProtectedLocation(normalized);
    }

    private static DuplicateRecyclingExecutionFailureReason FailureFor(
        Exception exception,
        bool isComparisonCopy) =>
        exception switch
        {
            StorageFileChangedException => isComparisonCopy
                ? DuplicateRecyclingExecutionFailureReason.ComparisonCopyChangedOrReplaced
                : DuplicateRecyclingExecutionFailureReason.CandidateChangedOrReplaced,
            FileNotFoundException or DirectoryNotFoundException => isComparisonCopy
                ? DuplicateRecyclingExecutionFailureReason.ComparisonCopyMissing
                : DuplicateRecyclingExecutionFailureReason.CandidateMissing,
            StorageFileContentRejectedException => isComparisonCopy
                ? DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnsafeOrScopeRejected
                : DuplicateRecyclingExecutionFailureReason.CandidateUnsafeOrScopeRejected,
            UnauthorizedAccessException or IOException => isComparisonCopy
                ? DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnreadable
                : DuplicateRecyclingExecutionFailureReason.CandidateUnreadable,
            _ => isComparisonCopy
                ? DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnreadable
                : DuplicateRecyclingExecutionFailureReason.CandidateUnreadable,
        };

    private readonly record struct PairValidation(
        DuplicateRecyclingExecutionFailureReason Reason,
        bool BlocksGroup,
        bool Cancelled)
    {
        public static PairValidation CancelledResult =>
            new(DuplicateRecyclingExecutionFailureReason.None, BlocksGroup: false, Cancelled: true);
    }
}
