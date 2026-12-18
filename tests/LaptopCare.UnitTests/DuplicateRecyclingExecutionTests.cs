using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DuplicateRecyclingExecutionTests
{
    private const string Root = "C:\\Scope";
    private static readonly DateTimeOffset Started = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Completed = new(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);
    private static readonly DateTimeOffset ConfirmedAt = new(2026, 1, 2, 3, 4, 7, TimeSpan.Zero);

    [Fact]
    public async Task Execute_RequiresExplicitConfirmation()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b])), (1, a));
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        Assert.Null(DuplicateRecyclingConfirmation.Create(plan, explicitlyConfirmed: false, ConfirmedAt));
        var result = await service.ExecuteAsync(plan, null, CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Refused, result.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.NotConfirmed, result.RefusalReason);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, candidate.State);
        Assert.Empty(boundary.Calls);
        Assert.Equal(0, fake.ContentOpenCount);
        Assert.Equal(1, plan.SelectedCount);
    }

    [Fact]
    public async Task Execute_RefusesBoundaryThatCannotGuaranteeIdentityBoundRecycling()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b])), (1, a));
        var boundary = new FakeRecyclingBoundary { GuaranteesIdentityBoundRecycling = false };
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Refused, result.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.ExecutionBoundaryNotSafe, result.RefusalReason);
        Assert.All(result.Candidates, item => Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, item.State));
        Assert.Empty(boundary.Calls);
        Assert.Equal(0, fake.ContentOpenCount);
    }

    [Fact]
    public async Task Execute_RecyclesValidatedCandidatesAgainstOneFixedComparisonCopyAndDisposesHandles()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b, c])), (1, a), (1, b));
        var version = plan.SelectionVersion;
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Completed, result.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.None, result.RefusalReason);
        Assert.Equal(version, result.SelectionVersion);
        Assert.Equal(2, result.Candidates.Count);
        Assert.All(result.Candidates, item => Assert.Equal(DuplicateRecyclingCandidateState.Recycled, item.State));
        Assert.Equal([a.FullPath, b.FullPath], boundary.Calls.Select(call => call.Candidate.FullPath));
        Assert.Equal([a.Identity, b.Identity], boundary.Calls.Select(call => call.Candidate.Identity));
        Assert.DoesNotContain(boundary.Calls, call => call.Candidate.FullPath == c.FullPath);
        Assert.True(fake.ContentOpenCount >= 4);
        Assert.InRange(fake.MaximumActiveContentStreams, 1, 2);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(2, plan.SelectedCount);
        Assert.False(plan.IsProposed(1, c));
    }

    [Fact]
    public async Task Execute_RefusesStaleSelectionConfirmationAndDifferentPlan()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b, c])), (1, a));
        var confirmation = Confirm(plan);
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, b, true));
        var stale = await service.ExecuteAsync(plan, confirmation, CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Refused, stale.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.RequestStale, stale.RefusalReason);
        Assert.All(stale.Candidates, item => Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, item.State));
        Assert.Empty(boundary.Calls);

        var replacement = CreateSelectedPlan(
            CreateResult((1, [a, b, c])),
            (1, a));
        var wrongPlan = await service.ExecuteAsync(replacement, confirmation, CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Refused, wrongPlan.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.RequestStale, wrongPlan.RefusalReason);
        Assert.Empty(boundary.Calls);
        Assert.Equal(0, fake.ContentOpenCount);
    }

    [Theory]
    [InlineData("changed", DuplicateRecyclingExecutionFailureReason.CandidateChangedOrReplaced)]
    [InlineData("missing", DuplicateRecyclingExecutionFailureReason.CandidateMissing)]
    [InlineData("unreadable", DuplicateRecyclingExecutionFailureReason.CandidateUnreadable)]
    [InlineData("unsafe", DuplicateRecyclingExecutionFailureReason.CandidateUnsafeOrScopeRejected)]
    public async Task Execute_RejectsReplacedOrMissingCandidate(
        string failure,
        DuplicateRecyclingExecutionFailureReason expected)
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        ApplyFileFailure(fake, candidate, failure);
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        var item = Assert.Single(result.Candidates);
        Assert.Equal(DuplicateRecyclingExecutionOutcome.CompletedWithFailures, result.Outcome);
        Assert.Equal(DuplicateRecyclingCandidateState.Failed, item.State);
        Assert.Equal(expected, item.FailureReason);
        Assert.Empty(boundary.Calls);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Theory]
    [InlineData("changed", DuplicateRecyclingExecutionFailureReason.ComparisonCopyChangedOrReplaced)]
    [InlineData("missing", DuplicateRecyclingExecutionFailureReason.ComparisonCopyMissing)]
    [InlineData("unreadable", DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnreadable)]
    [InlineData("unsafe", DuplicateRecyclingExecutionFailureReason.ComparisonCopyUnsafeOrScopeRejected)]
    [InlineData("mismatch", DuplicateRecyclingExecutionFailureReason.ContentMismatch)]
    public async Task Execute_RejectsReplacedMissingOrChangedComparisonCopy(
        string failure,
        DuplicateRecyclingExecutionFailureReason expected)
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        ApplyFileFailure(fake, copy, failure);
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        var item = Assert.Single(result.Candidates);
        Assert.Equal(DuplicateRecyclingExecutionOutcome.CompletedWithFailures, result.Outcome);
        Assert.Equal(DuplicateRecyclingCandidateState.Failed, item.State);
        Assert.Equal(expected, item.FailureReason);
        Assert.Empty(boundary.Calls);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Execute_NeverSubstitutesAnotherUnselectedCopyWhenCapturedCopyFails()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var capturedComparison = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var otherUnselected = AddFile(fake, "d.bin", [1, 2, 3, 4], 4);
        var plan = CreateSelectedPlan(
            CreateResult((1, [a, b, capturedComparison, otherUnselected])),
            (1, a),
            (1, b));
        fake.Contents.Remove(capturedComparison.FullPath);
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.CompletedWithFailures, result.Outcome);
        Assert.Equal(2, result.Candidates.Count);
        Assert.All(result.Candidates, item =>
        {
            Assert.Equal(DuplicateRecyclingCandidateState.Failed, item.State);
            Assert.Equal(DuplicateRecyclingExecutionFailureReason.ComparisonCopyMissing, item.FailureReason);
        });
        Assert.Empty(boundary.Calls);
        Assert.DoesNotContain(
            boundary.Calls,
            call => call.Candidate.FullPath == otherUnselected.FullPath);
        Assert.Equal(2, plan.SelectedCount);
        Assert.False(plan.IsProposed(1, otherUnselected));
        Assert.True(fake.Contents.ContainsKey(otherUnselected.FullPath));
    }

    [Fact]
    public async Task Execute_ProtectsLastCopyWhenComparisonCopyDisappearsBetweenCandidates()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 3);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b, copy])), (1, a), (1, b));
        var boundary = new FakeRecyclingBoundary
        {
            Handler = target =>
            {
                if (target.Candidate.FullPath == a.FullPath)
                {
                    // Simulate an external change after the first recycle but before
                    // the second candidate is validated.
                    fake.Contents.Remove(copy.FullPath);
                }

                return new DuplicateRecyclingBoundaryResult(DuplicateRecyclingBoundaryOutcome.Recycled);
            },
        };
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.CompletedWithFailures, result.Outcome);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Equal(DuplicateRecyclingCandidateState.Recycled, result.Candidates[0].State);
        Assert.Equal(DuplicateRecyclingCandidateState.Failed, result.Candidates[1].State);
        Assert.Equal(
            DuplicateRecyclingExecutionFailureReason.ComparisonCopyMissing,
            result.Candidates[1].FailureReason);
        Assert.Single(boundary.Calls);
        Assert.Equal(a.FullPath, boundary.Calls[0].Candidate.FullPath);
        Assert.True(fake.Contents.ContainsKey(b.FullPath));
    }

    [Fact]
    public async Task Execute_RecordsPartialFailureAndContinuesWithOtherCandidatesAndGroups()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var d = AddFile(fake, "d.bin", [5, 6, 7, 8], 4);
        var e = AddFile(fake, "e.bin", [5, 6, 7, 8], 5);
        var plan = CreateSelectedPlan(
            CreateResult((1, [a, b, c]), (2, [d, e])),
            (1, a),
            (1, b),
            (2, d));
        var boundary = new FakeRecyclingBoundary
        {
            Handler = target => new DuplicateRecyclingBoundaryResult(
                target.Candidate.FullPath == a.FullPath
                    ? DuplicateRecyclingBoundaryOutcome.Failed
                    : DuplicateRecyclingBoundaryOutcome.Recycled),
        };
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.CompletedWithFailures, result.Outcome);
        Assert.Equal(3, result.Candidates.Count);
        Assert.Equal(DuplicateRecyclingCandidateState.Failed, result.Candidates[0].State);
        Assert.Equal(
            DuplicateRecyclingExecutionFailureReason.BoundaryFailed,
            result.Candidates[0].FailureReason);
        Assert.Equal(DuplicateRecyclingCandidateState.Recycled, result.Candidates[1].State);
        Assert.Equal(DuplicateRecyclingCandidateState.Recycled, result.Candidates[2].State);
        Assert.Equal([a.FullPath, b.FullPath, d.FullPath], boundary.Calls.Select(call => call.Candidate.FullPath));
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Execute_CancellationBetweenOperationsStopsSchedulingButDoesNotCancelFinishedOperation()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var d = AddFile(fake, "d.bin", [5, 6, 7, 8], 4);
        var e = AddFile(fake, "e.bin", [5, 6, 7, 8], 5);
        var plan = CreateSelectedPlan(
            CreateResult((1, [a, b, c]), (2, [d, e])),
            (1, a),
            (1, b),
            (2, d));
        using var cts = new CancellationTokenSource();
        var boundary = new FakeRecyclingBoundary
        {
            Handler = _ =>
            {
                cts.Cancel();
                return new DuplicateRecyclingBoundaryResult(DuplicateRecyclingBoundaryOutcome.Recycled);
            },
        };
        var service = CreateService(fake, boundary);

        var result = await service.ExecuteAsync(plan, Confirm(plan), cts.Token);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Cancelled, result.Outcome);
        Assert.Equal(3, result.Candidates.Count);
        Assert.Equal(DuplicateRecyclingCandidateState.Recycled, result.Candidates[0].State);
        Assert.Equal(DuplicateRecyclingCandidateState.Cancelled, result.Candidates[1].State);
        Assert.Equal(DuplicateRecyclingCandidateState.Cancelled, result.Candidates[2].State);
        var call = Assert.Single(boundary.Calls);
        Assert.Equal(a.FullPath, call.Candidate.FullPath);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Execute_RepeatedAttemptWithSameConfirmationIsRefusedWithoutReplay()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [a, b])), (1, a));
        var confirmation = Confirm(plan);
        var boundary = new FakeRecyclingBoundary();
        var service = CreateService(fake, boundary);

        var first = await service.ExecuteAsync(plan, confirmation, CancellationToken.None);
        var second = await service.ExecuteAsync(plan, confirmation, CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Completed, first.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionOutcome.Refused, second.Outcome);
        Assert.Equal(DuplicateRecyclingExecutionFailureReason.AlreadyAttempted, second.RefusalReason);
        var item = Assert.Single(second.Candidates);
        Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, item.State);
        var call = Assert.Single(boundary.Calls);
        Assert.Equal(a.FullPath, call.Candidate.FullPath);
    }

    [Fact]
    public async Task Execute_SubmittedOrUnknownBoundaryOutcomeStopsSchedulingAndIsNotReportedAsRecycled()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var d = AddFile(fake, "d.bin", [5, 6, 7, 8], 4);
        var e = AddFile(fake, "e.bin", [5, 6, 7, 8], 5);
        var plan = CreateSelectedPlan(
            CreateResult((1, [a, b, c]), (2, [d, e])),
            (1, a),
            (1, b),
            (2, d));
        var submittedBoundary = new FakeRecyclingBoundary
        {
            Handler = _ => new DuplicateRecyclingBoundaryResult(DuplicateRecyclingBoundaryOutcome.Submitted),
        };
        var submitted = await CreateService(fake, submittedBoundary)
            .ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Stopped, submitted.Outcome);
        Assert.Equal(DuplicateRecyclingCandidateState.Submitted, submitted.Candidates[0].State);
        Assert.Equal(
            DuplicateRecyclingExecutionFailureReason.BoundaryOutcomeUnknown,
            submitted.Candidates[0].FailureReason);
        Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, submitted.Candidates[1].State);
        Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, submitted.Candidates[2].State);
        Assert.Single(submittedBoundary.Calls);

        var throwingBoundary = new FakeRecyclingBoundary
        {
            Handler = _ => throw new IOException("Boundary result unknown."),
        };
        var unknown = await CreateService(fake, throwingBoundary)
            .ExecuteAsync(plan, Confirm(plan), CancellationToken.None);

        Assert.Equal(DuplicateRecyclingExecutionOutcome.Stopped, unknown.Outcome);
        Assert.Equal(DuplicateRecyclingCandidateState.Submitted, unknown.Candidates[0].State);
        Assert.Equal(
            DuplicateRecyclingExecutionFailureReason.BoundaryOutcomeUnknown,
            unknown.Candidates[0].FailureReason);
        Assert.All(
            unknown.Candidates.Skip(1),
            item => Assert.Equal(DuplicateRecyclingCandidateState.NotAttempted, item.State));
        Assert.Single(throwingBoundary.Calls);
    }

    private static FakeStorageFileSystem CreateFake()
    {
        var fake = new FakeStorageFileSystem
        {
            RootProbe = new StorageRootProbe(true, true, StorageLocationKind.FixedDrive, false, false, false),
        };
        fake.AddFolder(Root);
        return fake;
    }

    private static DuplicateRecyclingExecutionService CreateService(
        FakeStorageFileSystem fake,
        FakeRecyclingBoundary boundary) =>
        new(fake, fake, boundary, new FakeClock());

    private static DuplicateRecyclingConfirmation Confirm(DuplicateRecyclingPlan plan) =>
        DuplicateRecyclingConfirmation.Create(plan, explicitlyConfirmed: true, ConfirmedAt)!;

    private static ScannedFile AddFile(FakeStorageFileSystem fake, string name, byte[] content, ulong id)
    {
        var path = WindowsPath.Combine(Root, name);
        fake.AddFile(path, content.Length, content.Length, identity: new FileIdentity(1, 0, id));
        fake.SetContent(path, content);
        return new ScannedFile(
            path,
            name,
            name,
            ".bin",
            content.Length,
            content.Length,
            Started,
            new FileIdentity(1, 0, id));
    }

    private static void ApplyFileFailure(FakeStorageFileSystem fake, ScannedFile file, string failure)
    {
        switch (failure)
        {
            case "missing":
                fake.Contents.Remove(file.FullPath);
                break;
            case "changed":
                fake.ContentOpenErrors[file.FullPath] = new StorageFileChangedException();
                break;
            case "unreadable":
                fake.ContentOpenErrors[file.FullPath] = new UnauthorizedAccessException();
                break;
            case "unsafe":
                fake.ContentOpenErrors[file.FullPath] = new StorageFileContentRejectedException(
                    StorageSkipReason.ReparsePoint,
                    "Unsafe test file.");
                break;
            case "mismatch":
                var existing = fake.Contents[file.FullPath];
                fake.SetContent(file.FullPath, existing.Select(value => (byte)(value + 1)).ToArray());
                break;
        }
    }

    private static DuplicateRecyclingPlan CreateSelectedPlan(
        DuplicateDiscoveryResult result,
        params (int GroupIndex, ScannedFile File)[] selected)
    {
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(result);
        var plan = session.Current!;
        foreach (var item in selected)
        {
            Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(item.GroupIndex, item.File, true));
        }

        return plan;
    }

    private static DuplicateDiscoveryResult CreateResult(
        params (int Index, ScannedFile[] Files)[] groups)
    {
        var duplicateGroups = groups
            .Select(group => new DuplicateGroup(
                group.Index,
                group.Files[0].LogicalBytes,
                group.Files[0].LogicalBytes == 0
                    ? DuplicateComparisonStatus.ConfirmedEmpty
                    : DuplicateComparisonStatus.ConfirmedIdentical,
                group.Files))
            .ToArray();
        var files = duplicateGroups.SelectMany(group => group.Files).ToArray();
        var scan = new StorageScanResult(
            Root,
            StorageScanOutcome.Complete,
            Started,
            Completed,
            files,
            new FolderTotals(
                files.Length,
                1,
                files.Sum(file => file.LogicalBytes),
                files.Sum(file => file.AllocatedBytes ?? 0),
                0,
                0,
                0),
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            FolderScopeRejectionReason.None);
        return new DuplicateDiscoveryResult(
            Root,
            DuplicateDiscoveryOutcome.Complete,
            Started,
            Completed,
            scan,
            files.Length,
            files.Length,
            0,
            0,
            duplicateGroups,
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            FolderScopeRejectionReason.None);
    }

    private sealed class FakeRecyclingBoundary : IDuplicateRecyclingExecutionBoundary
    {
        public bool GuaranteesIdentityBoundRecycling { get; set; } = true;

        public List<DuplicateRecyclingBoundaryTarget> Calls { get; } = [];

        public Func<DuplicateRecyclingBoundaryTarget, DuplicateRecyclingBoundaryResult>? Handler { get; set; }

        public ValueTask<DuplicateRecyclingBoundaryResult> RecycleAsync(DuplicateRecyclingBoundaryTarget target)
        {
            Calls.Add(target);
            var result = Handler is null
                ? new DuplicateRecyclingBoundaryResult(DuplicateRecyclingBoundaryOutcome.Recycled)
                : Handler(target);
            return ValueTask.FromResult(result);
        }
    }
}
