using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DuplicateRevalidationTests
{
    private const string Root = "C:\\Scope";
    private static readonly DateTimeOffset Started = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Completed = new(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);

    [Fact]
    public async Task Revalidate_PassesValidPlanWithFreshByteComparisonAndDisposesStreams()
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3, 4], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var c = AddFile(fake, "c.bin", [1, 2, 3, 4], 3);
        var d = AddFile(fake, "d.bin", [9, 8, 7], 4);
        var e = AddFile(fake, "e.bin", [9, 8, 7], 5);
        var plan = CreateSelectedPlan(
            CreateResult((1, [a, b, c]), (2, [d, e])),
            (1, a),
            (1, b),
            (2, d));
        var versionBefore = plan.SelectionVersion;
        var service = CreateService(fake);

        var check = await service.RevalidateAsync(plan, CancellationToken.None);

        Assert.Equal(DuplicateRevalidationOutcome.Passed, check.Outcome);
        Assert.Same(plan, check.Plan);
        Assert.Same(plan.Result, check.DiscoveryResult);
        Assert.Equal(versionBefore, check.SelectionVersion);
        Assert.Equal(2, check.Groups.Count);
        Assert.All(check.Groups, group => Assert.Equal(DuplicateRevalidationGroupOutcome.Passed, group.Outcome));
        Assert.Equal(2, check.Groups[0].ProposedCandidateCount);
        Assert.Equal(1, check.Groups[1].ProposedCandidateCount);
        Assert.Equal(3, plan.SelectedCount);
        Assert.Equal(2, plan.SelectedGroupCount);
        Assert.Equal(versionBefore, plan.SelectionVersion);
        Assert.True(fake.ContentOpenCount >= 6);
        Assert.InRange(fake.MaximumActiveContentStreams, 1, 2);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, fake.ActiveOperations);
    }

    [Fact]
    public async Task Revalidate_DetectsChangedCandidateAndChangedComparisonCopy()
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        var service = CreateService(fake);

        fake.ContentOpenErrors[candidate.FullPath] = new StorageFileChangedException();
        var candidateCheck = await service.RevalidateAsync(plan, CancellationToken.None);
        var candidateGroup = Assert.Single(candidateCheck.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, candidateCheck.Outcome);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Failed, candidateGroup.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.ChangedOrReplaced, candidateGroup.FailureReason);
        Assert.Equal(DuplicateRevalidationRole.ProposedCandidate, candidateGroup.FailedRole);
        Assert.Equal(candidate.FullPath, candidateGroup.FailedPath);
        Assert.Equal(0, fake.ActiveContentStreams);

        fake.ContentOpenErrors.Clear();
        fake.ContentOpenErrors[copy.FullPath] = new StorageFileChangedException();
        var copyCheck = await service.RevalidateAsync(plan, CancellationToken.None);
        var copyGroup = Assert.Single(copyCheck.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, copyCheck.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.ChangedOrReplaced, copyGroup.FailureReason);
        Assert.Equal(DuplicateRevalidationRole.UnselectedComparisonCopy, copyGroup.FailedRole);
        Assert.Equal(copy.FullPath, copyGroup.FailedPath);
        Assert.Equal(1, plan.SelectedCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Revalidate_DetectsFreshContentMismatchWithEqualRecordedSize()
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [4, 3, 2, 1], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        var service = CreateService(fake);

        var check = await service.RevalidateAsync(plan, CancellationToken.None);

        var group = Assert.Single(check.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, check.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.ContentMismatch, group.FailureReason);
        Assert.Null(group.FailedRole);
        Assert.Null(group.FailedPath);
        Assert.Equal(1, plan.SelectedCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Revalidate_HandlesPartialStreamReadsWithoutFalseContentMismatch()
    {
        var fake = CreateFake();
        var content = Enumerable.Range(0, 10).Select(index => (byte)index).ToArray();
        var candidate = AddFile(fake, "candidate.bin", content, 1);
        var copy = AddFile(fake, "copy.bin", content, 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        fake.ContentOpenHandler = (file, _, _) => new PartialReadContentStream(
            content,
            file.FullPath == candidate.FullPath ? 2 : 3);
        var service = CreateService(fake);

        var check = await service.RevalidateAsync(plan, CancellationToken.None);

        var group = Assert.Single(check.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Passed, check.Outcome);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Passed, group.Outcome);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, fake.ActiveOperations);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("access")]
    [InlineData("unsafe")]
    public async Task Revalidate_RejectsMissingUnreadableAndUnsafeFilesConservatively(string failure)
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        Exception error = failure switch
        {
            "missing" => new FileNotFoundException(),
            "access" => new UnauthorizedAccessException(),
            _ => new StorageFileContentRejectedException(StorageSkipReason.ReparsePoint, "unsafe"),
        };
        fake.ContentOpenErrors[candidate.FullPath] = error;
        var service = CreateService(fake);

        var check = await service.RevalidateAsync(plan, CancellationToken.None);

        var group = Assert.Single(check.Groups);
        var expected = failure switch
        {
            "missing" => DuplicateRevalidationFailureReason.Missing,
            "access" => DuplicateRevalidationFailureReason.Unreadable,
            _ => DuplicateRevalidationFailureReason.UnsafeOrScopeRejected,
        };
        Assert.Equal(DuplicateRevalidationOutcome.Failed, check.Outcome);
        Assert.Equal(expected, group.FailureReason);
        Assert.Equal(1, plan.SelectedCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Revalidate_RejectsProtectedScopeAndMissingComparisonCopy()
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        fake.ProtectedRoots.Add(WindowsPath.Combine(Root, "candidate.bin"));
        var service = CreateService(fake);

        var protectedCheck = await service.RevalidateAsync(plan, CancellationToken.None);
        var protectedGroup = Assert.Single(protectedCheck.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, protectedCheck.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.UnsafeOrScopeRejected, protectedGroup.FailureReason);
        Assert.Equal(0, fake.ContentOpenCount);

        var nullIdentity = copy with { Identity = null };
        var missingComparisonPlan = CreateSelectedPlan(
            CreateResult((1, [candidate, nullIdentity])),
            (1, candidate));
        fake.ProtectedRoots.Clear();
        var missingComparison = await service.RevalidateAsync(missingComparisonPlan, CancellationToken.None);
        var missingGroup = Assert.Single(missingComparison.Groups);
        Assert.Equal(DuplicateRevalidationOutcome.Failed, missingComparison.Outcome);
        Assert.Equal(DuplicateRevalidationFailureReason.NoComparisonCopy, missingGroup.FailureReason);
    }

    [Fact]
    public async Task Revalidate_RejectsUnavailableAndEmptyPlans()
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var service = CreateService(fake);

        var emptyPlan = CreatePlan(CreateResult((1, [candidate, copy])));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RevalidateAsync(emptyPlan, CancellationToken.None));

        var partialPlan = CreatePlan(CreateResult((1, [candidate, copy]), outcome: DuplicateDiscoveryOutcome.Partial));
        Assert.Equal(DuplicatePlanChangeOutcome.Unavailable, partialPlan.SetProposed(1, candidate, true));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RevalidateAsync(partialPlan, CancellationToken.None));
        Assert.Equal(0, fake.ContentOpenCount);
    }

    [Fact]
    public async Task Revalidate_CancellationStopsAndReportsCancelledAndSkippedGroups()
    {
        var fake = CreateFake();
        var firstA = AddFile(fake, "first-a.bin", [1, 2, 3, 4], 1);
        var firstB = AddFile(fake, "first-b.bin", [1, 2, 3, 4], 2);
        var secondA = AddFile(fake, "second-a.bin", [5, 6, 7], 3);
        var secondB = AddFile(fake, "second-b.bin", [5, 6, 7], 4);
        var plan = CreateSelectedPlan(
            CreateResult((1, [firstA, firstB]), (2, [secondA, secondB])),
            (1, firstA),
            (2, secondA));
        using var cts = new CancellationTokenSource();
        fake.BeforeContentVerify = file =>
        {
            if (file.FullPath == firstA.FullPath)
            {
                cts.Cancel();
            }
        };
        var service = CreateService(fake);

        var check = await service.RevalidateAsync(plan, cts.Token);

        Assert.Equal(DuplicateRevalidationOutcome.Cancelled, check.Outcome);
        Assert.Equal(2, check.Groups.Count);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Cancelled, check.Groups[0].Outcome);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Skipped, check.Groups[1].Outcome);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, fake.ActiveOperations);
    }

    [Fact]
    public async Task Revalidate_RejectsOverlappingCheckAndReleasesGate()
    {
        var fake = CreateFake();
        var candidate = AddFile(fake, "candidate.bin", [1, 2, 3, 4], 1);
        var copy = AddFile(fake, "copy.bin", [1, 2, 3, 4], 2);
        var plan = CreateSelectedPlan(CreateResult((1, [candidate, copy])), (1, candidate));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.ContentOpenHandler = (_, _, _) =>
        {
            entered.TrySetResult();
            return new GatedContentStream(gate.Task);
        };
        var clock = new FakeClock();
        var analysis = new StorageAnalysisService(fake, clock);
        var service = new DuplicateProposalRevalidationService(fake, analysis, fake, clock);

        var first = service.RevalidateAsync(plan, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<DuplicateProposalRevalidationInProgressException>(
            () => service.RevalidateAsync(plan, CancellationToken.None));

        gate.SetResult();
        var check = await first;
        Assert.Equal(DuplicateRevalidationOutcome.Passed, check.Outcome);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, fake.ActiveOperations);

        var after = new DuplicateProposalRevalidationService(fake, analysis, fake, clock);
        var rerun = await after.RevalidateAsync(plan, CancellationToken.None);
        Assert.Equal(DuplicateRevalidationOutcome.Passed, rerun.Outcome);
    }

    [Fact]
    public async Task Revalidate_CapturesSnapshotBeforeWorkerAndStaleResultIsRejected()
    {
        var fake = CreateFake();
        var first = AddFile(fake, "first.bin", [1, 2, 3, 4], 1);
        var second = AddFile(fake, "second.bin", [1, 2, 3, 4], 2);
        var replacement = AddFile(fake, "replacement.bin", [9, 9, 9, 9], 3);
        var plan = CreateSelectedPlan(
            CreateResult((1, [first, second, replacement])),
            (1, first));
        var snapshotVersion = plan.SelectionVersion;
        var workerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWorker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new GatedClock(workerStarted, releaseWorker.Task);
        var service = new DuplicateProposalRevalidationService(
            fake,
            new StorageAnalysisService(fake, clock),
            fake,
            clock);

        // Capture happens on the calling thread before Task.Run; the worker blocks on
        // its first clock read, before any content is opened.
        var task = service.RevalidateAsync(plan, CancellationToken.None);
        await workerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Mutate the plan after capture. The worker must keep the captured snapshot.
        Assert.Equal(DuplicatePlanChangeOutcome.Deselected, plan.SetProposed(1, first, false));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, replacement, true));
        Assert.NotEqual(snapshotVersion, plan.SelectionVersion);

        releaseWorker.SetResult();
        var check = await task;

        Assert.Equal(DuplicateRevalidationOutcome.Passed, check.Outcome);
        Assert.Same(plan, check.Plan);
        Assert.Same(plan.Result, check.DiscoveryResult);
        Assert.Equal(snapshotVersion, check.SelectionVersion);
        var group = Assert.Single(check.Groups);
        Assert.Equal(DuplicateRevalidationGroupOutcome.Passed, group.Outcome);
        Assert.Equal(1, group.ProposedCandidateCount);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, fake.ActiveOperations);

        var session = new DuplicateRevalidationSession();
        session.Set(check);
        Assert.False(session.IsCurrent(plan, plan.Result));
    }

    [Fact]
    public void RevalidationSession_InvalidatesOnSelectionPlanAndResultChanges()
    {
        var a = CreateFile("a.bin", 4, 1);
        var b = CreateFile("b.bin", 4, 2);
        var result = CreateResult((1, [a, b]));
        var plan = CreatePlan(result);
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, a, true));
        var session = new DuplicateRevalidationSession();
        var check = new DuplicateRevalidationResult(
            plan,
            result,
            plan.SelectionVersion,
            DuplicateRevalidationOutcome.Passed,
            Started,
            Completed,
            [new DuplicateRevalidationGroupResult(1, DuplicateRevalidationGroupOutcome.Passed, 1)]);
        session.Set(check);
        Assert.True(session.IsCurrent(plan, result));

        Assert.Equal(DuplicatePlanChangeOutcome.Deselected, plan.SetProposed(1, a, false));
        Assert.False(session.IsCurrent(plan, result));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, a, true));
        Assert.False(session.IsCurrent(plan, result));

        session.Set(check with { SelectionVersion = plan.SelectionVersion });
        Assert.True(session.IsCurrent(plan, result));
        plan.Clear();
        Assert.False(session.IsCurrent(plan, result));

        session.Set(check with { SelectionVersion = plan.SelectionVersion });
        var newResult = CreateResult((1, [a with { }, b with { }]));
        var newPlan = CreatePlan(newResult);
        Assert.False(session.IsCurrent(newPlan, newResult));
        Assert.False(session.IsCurrent(plan, newResult));
        session.Clear();
        Assert.Null(session.Current);
    }

    [Theory]
    [InlineData(DuplicateDiscoveryOutcome.Complete)]
    [InlineData(DuplicateDiscoveryOutcome.Partial)]
    [InlineData(DuplicateDiscoveryOutcome.Cancelled)]
    public async Task Proposals_AreNeverPreselected_AndAPassedCheckChangesNothing(DuplicateDiscoveryOutcome outcome)
    {
        var fake = CreateFake();
        var a = AddFile(fake, "a.bin", [1, 2, 3], 1);
        var b = AddFile(fake, "b.bin", [1, 2, 3], 2);
        var plan = CreatePlan(CreateResult((1, [a, b]), outcome));

        Assert.Equal(0, plan.SelectedCount);
        Assert.False(plan.IsProposed(1, a));
        Assert.False(plan.IsProposed(1, b));
        if (outcome != DuplicateDiscoveryOutcome.Complete)
        {
            Assert.Equal(DuplicatePlanChangeOutcome.Unavailable, plan.SetProposed(1, a, true));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => CreateService(fake).RevalidateAsync(plan, CancellationToken.None));
            Assert.Equal(0, plan.SelectedCount);
            Assert.Equal(0, fake.ContentOpenCount);
            return;
        }

        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, a, true));
        var version = plan.SelectionVersion;
        var metadata = fake.Metadata.ToArray();
        var contents = fake.Contents.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());

        var check = await CreateService(fake).RevalidateAsync(plan, CancellationToken.None);

        // The file system contracts are read-only; the files and the proposal stay as they were.
        Assert.Equal(DuplicateRevalidationOutcome.Passed, check.Outcome);
        Assert.Equal(version, plan.SelectionVersion);
        Assert.Equal(1, plan.SelectedCount);
        Assert.True(plan.IsProposed(1, a));
        Assert.False(plan.IsProposed(1, b));
        Assert.Equal(metadata, fake.Metadata.ToArray());
        Assert.Equal(contents, fake.Contents);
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

    private static DuplicateProposalRevalidationService CreateService(FakeStorageFileSystem fake)
    {
        var clock = new FakeClock();
        var analysis = new StorageAnalysisService(fake, clock);
        return new DuplicateProposalRevalidationService(fake, analysis, fake, clock);
    }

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

    private static ScannedFile CreateFile(string name, long logicalBytes, ulong id) =>
        new(
            WindowsPath.Combine(Root, name),
            name,
            name,
            ".bin",
            logicalBytes,
            logicalBytes,
            Started,
            new FileIdentity(1, 0, id));

    private static DuplicateRecyclingPlan CreatePlan(DuplicateDiscoveryResult result)
    {
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(result);
        return session.Current!;
    }

    private static DuplicateRecyclingPlan CreateSelectedPlan(
        DuplicateDiscoveryResult result,
        params (int GroupIndex, ScannedFile File)[] selected)
    {
        var plan = CreatePlan(result);
        foreach (var item in selected)
        {
            Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(item.GroupIndex, item.File, true));
        }

        return plan;
    }

    private static DuplicateDiscoveryResult CreateResult(
        params (int Index, ScannedFile[] Files)[] groups) =>
        CreateResult(groups, DuplicateDiscoveryOutcome.Complete);

    private static DuplicateDiscoveryResult CreateResult(
        (int Index, ScannedFile[] Files) group,
        DuplicateDiscoveryOutcome outcome) =>
        CreateResult([group], outcome);

    private static DuplicateDiscoveryResult CreateResult(
        (int Index, ScannedFile[] Files)[] groups,
        DuplicateDiscoveryOutcome outcome)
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
        var scanOutcome = outcome switch
        {
            DuplicateDiscoveryOutcome.Partial => StorageScanOutcome.Partial,
            DuplicateDiscoveryOutcome.Cancelled => StorageScanOutcome.Cancelled,
            DuplicateDiscoveryOutcome.Inaccessible => StorageScanOutcome.Inaccessible,
            _ => StorageScanOutcome.Complete,
        };
        var rejection = outcome == DuplicateDiscoveryOutcome.Inaccessible
            ? FolderScopeRejectionReason.ReparsePoint
            : FolderScopeRejectionReason.None;
        var scan = new StorageScanResult(
            Root,
            scanOutcome,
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
            rejection);
        return new DuplicateDiscoveryResult(
            Root,
            outcome,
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
            rejection);
    }

    private sealed class GatedClock : IClock
    {
        private readonly TaskCompletionSource _started;
        private readonly Task _release;
        private int _calls;

        public GatedClock(TaskCompletionSource started, Task release)
        {
            _started = started;
            _release = release;
        }

        public DateTimeOffset UtcNow
        {
            get
            {
                if (Interlocked.Increment(ref _calls) == 1)
                {
                    _started.TrySetResult();
                    _release.GetAwaiter().GetResult();
                }

                return Started;
            }
        }
    }

    private sealed class PartialReadContentStream : IStorageContentStream
    {
        private readonly MemoryStream _inner;
        private readonly PartialReadStream _stream;

        public PartialReadContentStream(byte[] content, int maxBytesPerRead)
        {
            _inner = new MemoryStream(content, writable: false);
            _stream = new PartialReadStream(_inner, maxBytesPerRead);
        }

        public Stream Content => _stream;

        public void VerifyUnchanged()
        {
        }

        public void Dispose() => _inner.Dispose();
    }

    private sealed class PartialReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _maxBytesPerRead;

        public PartialReadStream(Stream inner, int maxBytesPerRead)
        {
            _inner = inner;
            _maxBytesPerRead = maxBytesPerRead;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer[..Math.Min(buffer.Length, _maxBytesPerRead)], cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            _inner.Read(buffer, offset, Math.Min(count, _maxBytesPerRead));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class GatedContentStream : IStorageContentStream
    {
        private readonly Task _gate;
        private readonly MemoryStream _inner = new([1, 2, 3, 4], writable: false);
        private readonly GatedStream _stream;

        public GatedContentStream(Task gate)
        {
            _gate = gate;
            _stream = new GatedStream(_inner, gate);
        }

        public Stream Content => _stream;

        public void VerifyUnchanged()
        {
        }

        public void Dispose()
        {
            _inner.Dispose();
        }
    }

    private sealed class GatedStream : Stream
    {
        private readonly Stream _inner;
        private readonly Task _gate;

        public GatedStream(Stream inner, Task gate)
        {
            _inner = inner;
            _gate = gate;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_gate.IsCompleted)
            {
                return _inner.ReadAsync(buffer, cancellationToken);
            }

            return WaitAndReadAsync(buffer, cancellationToken);
        }

        private async ValueTask<int> WaitAndReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _gate.GetAwaiter().GetResult();
            return _inner.Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
