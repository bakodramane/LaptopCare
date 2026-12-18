using System.Buffers;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Services;

/// <summary>
/// Explicit, read-only revalidation of a proposed duplicate recycling plan. Every
/// proposed candidate and one unselected comparison copy per affected group are
/// reopened through the existing safe content reader and compared byte for byte
/// with fresh content. Nothing is recycled, deleted, written, selected or changed.
/// </summary>
public sealed class DuplicateProposalRevalidationService
{
    public const int ContentBufferBytes = 64 * 1024;

    private readonly IStorageFileSystem _fileSystem;
    private readonly StorageAnalysisService _analysisService;
    private readonly IStorageContentReader _contentReader;
    private readonly IClock _clock;

    public DuplicateProposalRevalidationService(
        IStorageFileSystem fileSystem,
        StorageAnalysisService analysisService,
        IStorageContentReader contentReader,
        IClock clock)
    {
        _fileSystem = fileSystem;
        _analysisService = analysisService;
        _contentReader = contentReader;
        _clock = clock;
    }

    /// <exception cref="InvalidOperationException">The plan has no proposed candidates or is unavailable.</exception>
    /// <exception cref="DuplicateProposalRevalidationInProgressException">Another scan, duplicate search or check is running.</exception>
    public async Task<DuplicateRevalidationResult> RevalidateAsync(
        DuplicateRecyclingPlan plan,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.CanPropose)
        {
            throw new InvalidOperationException("Revalidation is available only for a complete duplicate result.");
        }

        if (plan.SelectedCount == 0)
        {
            throw new InvalidOperationException("The plan has no proposed candidates to revalidate.");
        }

        if (!_analysisService.TryReserveOperation())
        {
            throw new DuplicateProposalRevalidationInProgressException();
        }

        try
        {
            // Capture on the calling thread so the worker never enumerates mutable
            // plan selections or reads a changing selection version.
            var request = CaptureRequest(plan);
            return await Task.Run(
                    () => RevalidateCoreAsync(request, cancellationToken),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        finally
        {
            _analysisService.ReleaseOperation();
        }
    }

    private async Task<DuplicateRevalidationResult> RevalidateCoreAsync(
        DuplicateRevalidationRequest request,
        CancellationToken cancellationToken)
    {
        var startedAt = _clock.UtcNow;
        var affectedGroups = request.Groups;

        if (cancellationToken.IsCancellationRequested)
        {
            var cancelledGroups = affectedGroups
                .Select(group => new DuplicateRevalidationGroupResult(
                    group.GroupIndex,
                    DuplicateRevalidationGroupOutcome.Skipped,
                    group.ProposedCandidates.Count))
                .ToArray();
            return BuildResult(
                request,
                DuplicateRevalidationOutcome.Cancelled,
                startedAt,
                cancelledGroups);
        }

        var results = new List<DuplicateRevalidationGroupResult>(affectedGroups.Count);
        var cancelled = false;
        foreach (var affected in affectedGroups)
        {
            if (cancelled || cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                results.Add(new DuplicateRevalidationGroupResult(
                    affected.GroupIndex,
                    DuplicateRevalidationGroupOutcome.Skipped,
                    affected.ProposedCandidates.Count));
                continue;
            }

            var groupResult = await RevalidateGroupAsync(affected, request.RootPath, cancellationToken)
                .ConfigureAwait(false);
            results.Add(groupResult);
            if (groupResult.Outcome == DuplicateRevalidationGroupOutcome.Cancelled)
            {
                cancelled = true;
            }
        }

        var outcome = cancelled
            ? DuplicateRevalidationOutcome.Cancelled
            : results.Any(group => group.Outcome == DuplicateRevalidationGroupOutcome.Failed)
                ? DuplicateRevalidationOutcome.Failed
                : DuplicateRevalidationOutcome.Passed;

        return BuildResult(
            request,
            outcome,
            startedAt,
            results.ToArray());
    }

    private static DuplicateRevalidationRequest CaptureRequest(DuplicateRecyclingPlan plan)
    {
        var discoveryResult = plan.Result;
        var selectionVersion = plan.SelectionVersion;
        var selectedByGroup = plan.SelectedCandidates
            .GroupBy(candidate => candidate.GroupIndex)
            .OrderBy(group => group.Key)
            .ToArray();
        var affected = new DuplicateRevalidationGroupRequest[selectedByGroup.Length];
        for (var index = 0; index < selectedByGroup.Length; index++)
        {
            var selected = selectedByGroup[index];
            var candidates = selected.Select(item => item.File).ToArray();
            var group = discoveryResult.Groups.FirstOrDefault(candidate => candidate.Index == selected.Key);
            ScannedFile? comparisonCopy = null;
            if (group is not null)
            {
                var candidateIdentities = candidates
                    .Where(file => file.Identity is not null)
                    .Select(file => file.Identity!.Value)
                    .ToHashSet();
                comparisonCopy = group.Files.FirstOrDefault(file =>
                    file.Identity is { } identity &&
                    !candidateIdentities.Contains(identity));
            }

            affected[index] = new DuplicateRevalidationGroupRequest(
                selected.Key,
                Array.AsReadOnly(candidates),
                comparisonCopy);
        }

        return new DuplicateRevalidationRequest(
            plan,
            discoveryResult,
            selectionVersion,
            discoveryResult.RootPath,
            Array.AsReadOnly(affected));
    }

    private async Task<DuplicateRevalidationGroupResult> RevalidateGroupAsync(
        DuplicateRevalidationGroupRequest affected,
        string root,
        CancellationToken cancellationToken)
    {
        if (affected.ComparisonCopy is null)
        {
            return new DuplicateRevalidationGroupResult(
                affected.GroupIndex,
                DuplicateRevalidationGroupOutcome.Failed,
                affected.ProposedCandidates.Count,
                DuplicateRevalidationFailureReason.NoComparisonCopy);
        }

        foreach (var candidate in affected.ProposedCandidates)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new DuplicateRevalidationGroupResult(
                    affected.GroupIndex,
                    DuplicateRevalidationGroupOutcome.Cancelled,
                    affected.ProposedCandidates.Count);
            }

            var precheck = ValidateExpectedFile(candidate, root);
            if (precheck is not null)
            {
                return Failed(
                    affected,
                    DuplicateRevalidationFailureReason.UnsafeOrScopeRejected,
                    DuplicateRevalidationRole.ProposedCandidate,
                    candidate.FullPath);
            }

            precheck = ValidateExpectedFile(affected.ComparisonCopy, root);
            if (precheck is not null)
            {
                return Failed(
                    affected,
                    DuplicateRevalidationFailureReason.UnsafeOrScopeRejected,
                    DuplicateRevalidationRole.UnselectedComparisonCopy,
                    affected.ComparisonCopy.FullPath);
            }

            ByteCompareOutcome comparison;
            try
            {
                comparison = await CompareFreshContentAsync(
                        candidate,
                        affected.ComparisonCopy,
                        root,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new DuplicateRevalidationGroupResult(
                    affected.GroupIndex,
                    DuplicateRevalidationGroupOutcome.Cancelled,
                    affected.ProposedCandidates.Count);
            }

            if (comparison.FailureReason != DuplicateRevalidationFailureReason.None)
            {
                var path = comparison.FailedRole switch
                {
                    DuplicateRevalidationRole.ProposedCandidate => candidate.FullPath,
                    DuplicateRevalidationRole.UnselectedComparisonCopy => affected.ComparisonCopy.FullPath,
                    _ => null,
                };
                return Failed(affected, comparison.FailureReason, comparison.FailedRole, path);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new DuplicateRevalidationGroupResult(
                    affected.GroupIndex,
                    DuplicateRevalidationGroupOutcome.Cancelled,
                    affected.ProposedCandidates.Count);
            }
        }

        return new DuplicateRevalidationGroupResult(
            affected.GroupIndex,
            DuplicateRevalidationGroupOutcome.Passed,
            affected.ProposedCandidates.Count);
    }

    private static DuplicateRevalidationGroupResult Failed(
        DuplicateRevalidationGroupRequest affected,
        DuplicateRevalidationFailureReason reason,
        DuplicateRevalidationRole? role,
        string? path) =>
        new(
            affected.GroupIndex,
            DuplicateRevalidationGroupOutcome.Failed,
            affected.ProposedCandidates.Count,
            reason,
            role,
            path);

    /// <summary>
    /// Pre-checks the portable scope and protected-location rules. The content
    /// reader independently revalidates the handle, attributes, identity, size,
    /// last-write time and resolved path on both ends of the comparison.
    /// </summary>
    private DuplicateRevalidationFailureReason? ValidateExpectedFile(ScannedFile file, string root)
    {
        if (file.Identity is null)
        {
            return DuplicateRevalidationFailureReason.UnsafeOrScopeRejected;
        }

        if (!WindowsPath.TryNormalizeLocalPath(file.FullPath, out var normalized) ||
            !WindowsPath.TryNormalizeLocalPath(root, out var normalizedRoot) ||
            WindowsPath.IsSamePath(normalized, normalizedRoot) ||
            !WindowsPath.IsUnderOrEqual(normalized, normalizedRoot))
        {
            return DuplicateRevalidationFailureReason.UnsafeOrScopeRejected;
        }

        if (_fileSystem.IsProtectedLocation(normalized))
        {
            return DuplicateRevalidationFailureReason.UnsafeOrScopeRejected;
        }

        return null;
    }

    private async Task<ByteCompareOutcome> CompareFreshContentAsync(
        ScannedFile candidate,
        ScannedFile comparison,
        string root,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
                throw;
            }
            catch (Exception ex)
            {
                return FailureFor(ex, DuplicateRevalidationRole.ProposedCandidate);
            }

            try
            {
                comparisonStream = _contentReader.OpenContent(comparison, root, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return FailureFor(ex, DuplicateRevalidationRole.UnselectedComparisonCopy);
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
                    candidateRead = await ReadChunkAsync(
                            candidateStream.Content,
                            candidateBuffer,
                            ContentBufferBytes,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return FailureFor(ex, DuplicateRevalidationRole.ProposedCandidate);
                }

                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    comparisonRead = await ReadChunkAsync(
                            comparisonStream.Content,
                            comparisonBuffer,
                            ContentBufferBytes,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return FailureFor(ex, DuplicateRevalidationRole.UnselectedComparisonCopy);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (candidateRead != comparisonRead ||
                    !candidateBuffer.AsSpan(0, candidateRead).SequenceEqual(comparisonBuffer.AsSpan(0, comparisonRead)))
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
                // A mismatch does not show which side changed, so no role is blamed.
                return new ByteCompareOutcome(
                    DuplicateRevalidationFailureReason.ContentMismatch,
                    null);
            }

            try
            {
                candidateStream.VerifyUnchanged();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return FailureFor(ex, DuplicateRevalidationRole.ProposedCandidate);
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                comparisonStream.VerifyUnchanged();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return FailureFor(ex, DuplicateRevalidationRole.UnselectedComparisonCopy);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return default;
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

    /// <summary>
    /// Fills one bounded comparison buffer before returning, so equal content is
    /// compared in the same chunks even when a stream returns partial reads.
    /// </summary>
    private static async Task<int> ReadChunkAsync(
        Stream stream,
        byte[] buffer,
        int count,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await stream
                .ReadAsync(buffer.AsMemory(total, count - total), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static ByteCompareOutcome FailureFor(
        Exception exception,
        DuplicateRevalidationRole role) =>
        new(exception switch
        {
            StorageFileChangedException => DuplicateRevalidationFailureReason.ChangedOrReplaced,
            FileNotFoundException or DirectoryNotFoundException => DuplicateRevalidationFailureReason.Missing,
            StorageFileContentRejectedException => DuplicateRevalidationFailureReason.UnsafeOrScopeRejected,
            UnauthorizedAccessException => DuplicateRevalidationFailureReason.Unreadable,
            IOException => DuplicateRevalidationFailureReason.Unreadable,
            _ => DuplicateRevalidationFailureReason.Unreadable,
        }, role);

    private DuplicateRevalidationResult BuildResult(
        DuplicateRevalidationRequest request,
        DuplicateRevalidationOutcome outcome,
        DateTimeOffset startedAt,
        IReadOnlyList<DuplicateRevalidationGroupResult> groups) =>
        new(
            request.Plan,
            request.DiscoveryResult,
            request.SelectionVersion,
            outcome,
            startedAt,
            _clock.UtcNow,
            groups);

    private readonly record struct ByteCompareOutcome(
        DuplicateRevalidationFailureReason FailureReason,
        DuplicateRevalidationRole? FailedRole);
}
