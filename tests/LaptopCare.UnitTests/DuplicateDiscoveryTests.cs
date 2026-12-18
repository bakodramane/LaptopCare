using System.IO;
using System.Security.Cryptography;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DuplicateDiscoveryTests
{
    private const string Root = "C:\\Scope";
    private static readonly byte[] ConstantDigest = Enumerable.Repeat((byte)0x5A, 32).ToArray();

    [Fact]
    public async Task Discover_GroupsBySizeHashesOnlyCandidatesAndConfirmsByteComparison()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", [1, 2, 3], 1);
        AddContentFile(fake, "b.bin", [1, 2, 3], 2);
        AddContentFile(fake, "different.bin", [9, 9, 9], 3);
        AddContentFile(fake, "unique.bin", [1, 2, 3, 4, 5], 4);
        AddContentFile(fake, "other-unique.bin", [7, 7, 7, 7, 7, 7], 5);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(3, result.SizeCandidateFileCount);
        Assert.Equal(3, result.HashedFileCount);
        Assert.Equal(3, hasher.CallCount);
        Assert.Equal(5, fake.ContentOpenCount);
        Assert.Equal(1, result.UnmatchedCandidateFileCount);
        Assert.Equal(0, result.HashCollisionBucketCount);
        Assert.Equal(1, result.ConfirmedGroupCount);
        Assert.Equal(2, result.ConfirmedFileCount);
        var group = Assert.Single(result.Groups);
        Assert.Equal(DuplicateComparisonStatus.ConfirmedIdentical, group.ComparisonStatus);
        Assert.Equal(3, group.LogicalBytes);
        Assert.Equal(["a.bin", "b.bin"], group.Files.Select(file => file.Name));
        Assert.DoesNotContain(result.Groups.SelectMany(item => item.Files), file => file.Name is "unique.bin" or "other-unique.bin");
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_CollisionGroupKeepsEqualSubgroupsAndSeparatesUnequalContent()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a1.bin", [1, 1, 1, 1], 1);
        AddContentFile(fake, "a2.bin", [1, 1, 1, 1], 2);
        AddContentFile(fake, "b1.bin", [2, 2, 2, 2], 3);
        AddContentFile(fake, "b2.bin", [2, 2, 2, 2], 4);
        AddContentFile(fake, "c.bin", [3, 3, 3, 3], 5);
        var hasher = new FakeFileHashProvider { Handler = CollideAsync };
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(5, hasher.CallCount);
        Assert.Equal(1, result.HashCollisionBucketCount);
        Assert.Equal(2, result.ConfirmedGroupCount);
        Assert.Equal(4, result.ConfirmedFileCount);
        Assert.Equal(1, result.UnmatchedCandidateFileCount);
        var groups = result.Groups.OrderBy(group => group.Index).ToArray();
        Assert.Equal(["a1.bin", "a2.bin"], groups[0].Files.Select(file => file.Name));
        Assert.Equal(["b1.bin", "b2.bin"], groups[1].Files.Select(file => file.Name));
        Assert.DoesNotContain(result.Groups.SelectMany(group => group.Files), file => file.Name == "c.bin");
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_EmptyFilesSharingSizeAreConfirmedWithoutDataComparison()
    {
        var fake = CreateFake();
        AddContentFile(fake, "empty1.bin", [], 1);
        AddContentFile(fake, "empty2.bin", [], 2);
        AddContentFile(fake, "nonempty.bin", [5], 3);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(2, result.HashedFileCount);
        Assert.Equal(2, hasher.CallCount);
        var group = Assert.Single(result.Groups);
        Assert.Equal(DuplicateComparisonStatus.ConfirmedEmpty, group.ComparisonStatus);
        Assert.Equal(0, group.LogicalBytes);
        Assert.Equal(["empty1.bin", "empty2.bin"], group.Files.Select(file => file.Name));
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_UnavailableIdentityIsSkippedAndReportedAsPartial()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", [1, 2, 3], 1);
        AddContentFile(fake, "b.bin", [1, 2, 3], 2);
        AddContentEntryOnly(fake, "no-identity.bin", [1, 2, 3], identity: null);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Partial, result.Outcome);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.IdentityUnknown]);
        Assert.Contains(result.SkippedItems, item => item.FullPath == WindowsPath.Combine(Root, "no-identity.bin") && item.Reason == StorageSkipReason.IdentityUnknown);
        Assert.Equal(2, Assert.Single(result.Groups).Files.Count);
        Assert.Equal(2, hasher.CallCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_HardLinkAliasIsNotReportedAsSeparateDuplicateCopy()
    {
        var fake = CreateFake();
        AddContentFile(fake, "original.bin", [4, 4, 4, 4], 7);
        AddContentFile(fake, "hardlink.bin", [4, 4, 4, 4], 7);
        AddContentFile(fake, "copy.bin", [4, 4, 4, 4], 8);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(1, result.Scan.SkippedCounts[StorageSkipReason.DuplicateIdentity]);
        var group = Assert.Single(result.Groups);
        Assert.Equal(["copy.bin", "original.bin"], group.Files.Select(file => file.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(group.Files, file => file.Name == "hardlink.bin");
        Assert.Equal(2, result.ConfirmedFileCount);
    }

    [Fact]
    public async Task Discover_OnlyHardLinksDoesNotCreateDuplicateGroup()
    {
        var fake = CreateFake();
        AddContentFile(fake, "original.bin", [4, 4, 4, 4], 7);
        AddContentFile(fake, "hardlink.bin", [4, 4, 4, 4], 7);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(0, result.SizeCandidateFileCount);
        Assert.Equal(0, hasher.CallCount);
        Assert.Equal(0, fake.ContentOpenCount);
    }

    [Fact]
    public async Task Discover_IsolatesReadFailuresAndChangedFilesAsPartial()
    {
        var fake = CreateFake();
        AddContentFile(fake, "good1.bin", [1, 2, 3, 4], 1);
        AddContentFile(fake, "good2.bin", [1, 2, 3, 4], 2);
        AddContentEntryOnly(fake, "denied.bin", [1, 2, 3, 4], new FileIdentity(1, 0, 3));
        AddContentEntryOnly(fake, "missing.bin", [1, 2, 3, 4], new FileIdentity(1, 0, 4));
        AddContentEntryOnly(fake, "changed-open.bin", [1, 2, 3, 4], new FileIdentity(1, 0, 5));
        AddContentEntryOnly(fake, "changed-verify.bin", [1, 2, 3, 4], new FileIdentity(1, 0, 6));
        var deniedPath = WindowsPath.Combine(Root, "denied.bin");
        var missingPath = WindowsPath.Combine(Root, "missing.bin");
        var changedOpenPath = WindowsPath.Combine(Root, "changed-open.bin");
        var changedVerifyPath = WindowsPath.Combine(Root, "changed-verify.bin");
        fake.ContentOpenErrors[deniedPath] = new UnauthorizedAccessException();
        fake.ContentOpenErrors[missingPath] = new FileNotFoundException();
        fake.ContentOpenErrors[changedOpenPath] = new StorageFileChangedException();
        fake.ContentVerifyErrors[changedVerifyPath] = new StorageFileChangedException();
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Partial, result.Outcome);
        var group = Assert.Single(result.Groups);
        Assert.Equal(["good1.bin", "good2.bin"], group.Files.Select(file => file.Name));
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.PermissionDenied]);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.Disappeared]);
        Assert.Equal(2, result.SkippedCounts[StorageSkipReason.ChangedDuringScan]);
        Assert.Equal(4, result.SkippedTotalCount);
        Assert.Contains(result.SkippedItems, item => item.FullPath == deniedPath && item.Reason == StorageSkipReason.PermissionDenied);
        Assert.Contains(result.SkippedItems, item => item.FullPath == missingPath && item.Reason == StorageSkipReason.Disappeared);
        Assert.Contains(result.SkippedItems, item => item.FullPath == changedVerifyPath && item.Reason == StorageSkipReason.ChangedDuringScan);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_DetectsChangeDuringByteComparisonAndExcludesUnstableFile()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", [5, 5, 5, 5], 1);
        AddContentFile(fake, "b.bin", [5, 5, 5, 5], 2);
        var verifiesForB = 0;
        fake.BeforeContentVerify = file =>
        {
            if (file.Name == "b.bin" && Interlocked.Increment(ref verifiesForB) == 2)
            {
                fake.ContentVerifyErrors[file.FullPath] = new StorageFileChangedException();
            }
        };
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Partial, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.ChangedDuringScan]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == WindowsPath.Combine(Root, "b.bin") && item.Reason == StorageSkipReason.ChangedDuringScan);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_CancellationDuringHashingReturnsCancelledAndDisposesStreams()
    {
        var fake = CreateFake();
        for (var index = 0; index < 6; index++)
        {
            AddContentFile(fake, $"file{index}.bin", [1, 2, 3, (byte)index], (ulong)index + 1);
        }

        using var cts = new CancellationTokenSource();
        var hangFirst = 1;
        var hasher = new FakeFileHashProvider
        {
            Handler = async (stream, token) =>
            {
                if (Interlocked.Exchange(ref hangFirst, 0) == 1)
                {
                    cts.Cancel();
                    await Task.Delay(Timeout.Infinite, token);
                }

                return await SHA256.HashDataAsync(stream, token);
            },
        };
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            cts.Token);

        Assert.Equal(DuplicateDiscoveryOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, hasher.ActiveCalls);
        Assert.False(service.IsRunning);

        var later = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);
        Assert.Equal(DuplicateDiscoveryOutcome.Complete, later.Outcome);
    }

    [Fact]
    public async Task Discover_CancellationDuringByteComparisonReturnsCancelledAndDisposesStreams()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", [8, 8, 8, 8], 1);
        AddContentFile(fake, "b.bin", [8, 8, 8, 8], 2);
        using var cts = new CancellationTokenSource();
        var verifies = 0;
        fake.BeforeContentVerify = _ =>
        {
            if (Interlocked.Increment(ref verifies) == 3)
            {
                cts.Cancel();
            }
        };
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            cts.Token);

        Assert.Equal(DuplicateDiscoveryOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.False(service.IsRunning);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(DuplicateDiscoveryService.ContentBufferBytes)]
    [InlineData(DuplicateDiscoveryService.ContentBufferBytes + 1)]
    [InlineData(DuplicateDiscoveryService.ContentBufferBytes * 2 + 13)]
    public async Task Discover_ConfirmsIdenticalContentWithUnevenPartialReads(int length)
    {
        var fake = CreateFake();
        var content = CreatePattern(length);
        AddContentFile(fake, "a.bin", content, 1);
        AddContentFile(fake, "b.bin", content, 2);
        fake.ContentOpenHandler = (file, _, _) =>
            new PartialReadContentStream(content, file.Name == "a.bin" ? 7 : 11);
        var service = CreateService(fake, new FakeFileHashProvider());

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        var group = Assert.Single(result.Groups);
        Assert.Equal(
            length == 0 ? DuplicateComparisonStatus.ConfirmedEmpty : DuplicateComparisonStatus.ConfirmedIdentical,
            group.ComparisonStatus);
        Assert.Equal(length, group.LogicalBytes);
        Assert.Equal(["a.bin", "b.bin"], group.Files.Select(file => file.Name));
        Assert.Equal(0, result.SkippedTotalCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Discover_DetectsContentMismatchNearBufferBoundaryWithUnevenPartialReads(int offset)
    {
        var declaredLength = DuplicateDiscoveryService.ContentBufferBytes * 2 + 5;
        var firstContent = CreatePattern(declaredLength);
        var secondContent = firstContent.ToArray();
        secondContent[DuplicateDiscoveryService.ContentBufferBytes + offset] ^= 0xFF;
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", firstContent, 1);
        AddContentFile(fake, "b.bin", secondContent, 2);
        fake.ContentOpenHandler = (file, _, _) =>
            new PartialReadContentStream(
                file.Name == "a.bin" ? firstContent : secondContent,
                file.Name == "a.bin" ? 7 : 11);
        var hasher = new FakeFileHashProvider { Handler = CollideAsync };
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(1, result.HashCollisionBucketCount);
        Assert.Equal(0, result.ConfirmedFileCount);
        Assert.Equal(0, result.SkippedTotalCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_DetectsUnequalActualLengthsWithUnevenPartialReads()
    {
        var declaredLength = DuplicateDiscoveryService.ContentBufferBytes * 2 + 5;
        var firstContent = CreatePattern(declaredLength);
        var secondContent = firstContent[..(declaredLength - 1)];
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", firstContent, 1);
        AddContentFile(fake, "b.bin", firstContent, 2);
        fake.ContentOpenHandler = (file, _, _) =>
            new PartialReadContentStream(
                file.Name == "a.bin" ? firstContent : secondContent,
                file.Name == "a.bin" ? 7 : 11);
        var hasher = new FakeFileHashProvider { Handler = CollideAsync };
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(1, result.HashCollisionBucketCount);
        Assert.Equal(0, result.SkippedTotalCount);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_ReadFailureDuringByteComparisonSkipsFailedFileAndDisposesStreams()
    {
        var fake = CreateFake();
        byte[] content = [1, 2, 3, 4];
        AddContentFile(fake, "a.bin", content, 1);
        AddContentFile(fake, "b.bin", content, 2);
        var opensForB = 0;
        fake.ContentOpenHandler = (file, _, _) =>
        {
            if (file.Name == "b.bin" && Interlocked.Increment(ref opensForB) == 2)
            {
                return new PartialReadContentStream(content, maxBytesPerRead: 2, failAtRead: 0);
            }

            return new PartialReadContentStream(content, maxBytesPerRead: 2);
        };
        var service = CreateService(fake, new FakeFileHashProvider());

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Partial, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(1, result.SkippedCounts[StorageSkipReason.FileAccessFailed]);
        Assert.Contains(
            result.SkippedItems,
            item => item.FullPath == WindowsPath.Combine(Root, "b.bin") && item.Reason == StorageSkipReason.FileAccessFailed);
        Assert.Equal(0, fake.ActiveContentStreams);
    }

    [Fact]
    public async Task Discover_CancellationDuringPartialReadByteComparisonReturnsCancelledAndDisposesStreams()
    {
        var fake = CreateFake();
        var content = CreatePattern(1024);
        AddContentFile(fake, "a.bin", content, 1);
        AddContentFile(fake, "b.bin", content, 2);
        using var cts = new CancellationTokenSource();
        fake.ContentOpenHandler = (_, _, _) =>
            new PartialReadContentStream(content, maxBytesPerRead: 5, cts, cancelAfterBytes: 127);
        var hasher = new FakeFileHashProvider
        {
            Handler = (_, _) => Task.FromResult(ConstantDigest),
        };
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2),
            null,
            cts.Token);

        Assert.Equal(DuplicateDiscoveryOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Groups);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.False(service.IsRunning);
    }

    [Fact]
    public async Task Discover_BoundsConcurrentContentReadsAndBuffers()
    {
        var fake = CreateFake();
        for (var index = 0; index < 6; index++)
        {
            AddContentFile(fake, $"file{index}.bin", [9, 9, 9, (byte)index], (ulong)index + 1);
        }

        var hasher = new FakeFileHashProvider
        {
            Handler = async (stream, token) =>
            {
                await Task.Delay(30, token);
                return await SHA256.HashDataAsync(stream, token);
            },
        };
        var progress = new CollectingProgress<DuplicateDiscoveryProgress>();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 3),
            progress,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        Assert.Equal(6, result.HashedFileCount);
        Assert.InRange(fake.MaximumActiveContentStreams, 1, 3);
        Assert.InRange(hasher.MaximumConcurrentCalls, 1, 3);
        Assert.Equal(0, fake.ActiveContentStreams);
        Assert.Equal(0, hasher.ActiveCalls);
        Assert.NotEmpty(progress.Values);
        Assert.Equal(6, progress.Values[^1].FilesHashed);
        Assert.Equal(6, progress.Values[^1].CandidateFileCount);
    }

    [Fact]
    public async Task Discover_PreventsOverlappingJobsAndAllowsLaterRun()
    {
        var fake = CreateFake();
        AddContentFile(fake, "a.bin", [1, 2, 3, 4], 1);
        AddContentFile(fake, "b.bin", [1, 2, 3, 4], 2);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hasher = new FakeFileHashProvider
        {
            Handler = async (stream, token) =>
            {
                entered.TrySetResult();
                await gate.Task.WaitAsync(token);
                return await SHA256.HashDataAsync(stream, token);
            },
        };
        var clock = new FakeClock();
        var analysis = new StorageAnalysisService(fake, clock);
        var service = new DuplicateDiscoveryService(fake, analysis, fake, hasher, clock);
        var request = new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty, MaxConcurrency: 2);

        var first = service.DiscoverAsync(request, null, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(service.IsRunning);
        await Assert.ThrowsAsync<DuplicateDiscoveryInProgressException>(
            () => service.DiscoverAsync(request, null, CancellationToken.None));
        await Assert.ThrowsAsync<StorageScanInProgressException>(
            () => analysis.ScanAsync(new StorageScanRequest(Root, StorageExclusionSet.Empty), null, CancellationToken.None));

        gate.SetResult();
        var firstResult = await first;
        Assert.Equal(DuplicateDiscoveryOutcome.Complete, firstResult.Outcome);
        Assert.Single(firstResult.Groups);
        Assert.False(service.IsRunning);

        var secondResult = await service.DiscoverAsync(request, null, CancellationToken.None);
        Assert.Equal(DuplicateDiscoveryOutcome.Complete, secondResult.Outcome);
        Assert.Single(secondResult.Groups);
    }

    [Fact]
    public async Task Discover_PreservesExclusionsAndProtectedLocations()
    {
        var fake = CreateFake();
        AddContentFile(fake, "keep1.bin", [3, 3, 3, 3], 1);
        AddContentFile(fake, "keep2.bin", [3, 3, 3, 3], 2);
        AddContentFile(fake, "skip.bin", [3, 3, 3, 3], 3);
        fake.AddFolder(WindowsPath.Combine(Root, "Protected"));
        AddContentFile(fake, "Protected\\system.bin", [3, 3, 3, 3], 4);
        fake.ProtectedRoots.Add(WindowsPath.Combine(Root, "Protected"));
        Assert.True(StorageExclusionSet.TryCreate(Root, ["skip.bin"], out var exclusions, out _));
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var result = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, exclusions, MaxConcurrency: 2),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Complete, result.Outcome);
        var group = Assert.Single(result.Groups);
        Assert.Equal(["keep1.bin", "keep2.bin"], group.Files.Select(file => file.Name));
        Assert.Equal(1, result.Scan.SkippedCounts[StorageSkipReason.Excluded]);
        Assert.Equal(1, result.Scan.SkippedCounts[StorageSkipReason.ProtectedLocation]);
        Assert.Equal(0, result.SkippedTotalCount);
        Assert.Equal(2, hasher.CallCount);
    }

    [Fact]
    public async Task Discover_RejectedOrCancelledScanReturnsMatchingOutcomeWithoutReadingContent()
    {
        var fake = CreateFake();
        fake.RootProbe = new StorageRootProbe(
            Exists: true,
            IsDirectory: true,
            LocationKind: StorageLocationKind.FixedDrive,
            IsReparsePoint: true,
            IsOfflinePlaceholder: false,
            IsProtectedLocation: false);
        var hasher = new FakeFileHashProvider();
        var service = CreateService(fake, hasher);

        var inaccessible = await service.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty),
            null,
            CancellationToken.None);

        Assert.Equal(DuplicateDiscoveryOutcome.Inaccessible, inaccessible.Outcome);
        Assert.Equal(FolderScopeRejectionReason.ReparsePoint, inaccessible.RejectionReason);
        Assert.Empty(inaccessible.Groups);
        Assert.Equal(0, fake.ContentOpenCount);
        Assert.Equal(0, hasher.CallCount);

        using var cts = new CancellationTokenSource();
        var service2 = CreateService(CreateFake(), new FakeFileHashProvider());
        cts.Cancel();
        var cancelled = await service2.DiscoverAsync(
            new DuplicateDiscoveryRequest(Root, StorageExclusionSet.Empty),
            null,
            cts.Token);
        Assert.Equal(DuplicateDiscoveryOutcome.Cancelled, cancelled.Outcome);
        Assert.Empty(cancelled.Groups);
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

    private static DuplicateDiscoveryService CreateService(FakeStorageFileSystem fake, FakeFileHashProvider hasher)
    {
        var clock = new FakeClock();
        var analysis = new StorageAnalysisService(fake, clock);
        return new DuplicateDiscoveryService(fake, analysis, fake, hasher, clock);
    }

    private static void AddContentFile(
        FakeStorageFileSystem fake,
        string relativePath,
        byte[] content,
        ulong identity)
    {
        var path = WindowsPath.Combine(Root, relativePath);
        fake.AddFile(path, content.Length, content.Length, identity: new FileIdentity(1, 0, identity));
        fake.SetContent(path, content);
    }

    private static void AddContentEntryOnly(
        FakeStorageFileSystem fake,
        string relativePath,
        byte[] content,
        FileIdentity? identity)
    {
        var path = WindowsPath.Combine(Root, relativePath);
        fake.AddFile(path, content.Length, content.Length, identity: identity);
        fake.SetContent(path, content);
    }

    private static byte[] CreatePattern(int length)
    {
        var content = new byte[length];
        for (var index = 0; index < content.Length; index++)
        {
            content[index] = (byte)((index * 31 + 7) & 0xFF);
        }

        return content;
    }

    private sealed class PartialReadContentStream : IStorageContentStream
    {
        private readonly MemoryStream _inner;
        private readonly PartialReadStream _stream;

        public PartialReadContentStream(
            byte[] content,
            int maxBytesPerRead,
            CancellationTokenSource? cancelAfter = null,
            long cancelAfterBytes = long.MaxValue,
            int failAtRead = -1)
        {
            _inner = new MemoryStream(content, writable: false);
            _stream = new PartialReadStream(_inner, maxBytesPerRead, cancelAfter, cancelAfterBytes, failAtRead);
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
        private readonly CancellationTokenSource? _cancelAfter;
        private readonly long _cancelAfterBytes;
        private readonly int _failAtRead;
        private int _readCount;
        private long _bytesRead;

        public PartialReadStream(
            Stream inner,
            int maxBytesPerRead,
            CancellationTokenSource? cancelAfter,
            long cancelAfterBytes,
            int failAtRead)
        {
            _inner = inner;
            _maxBytesPerRead = maxBytesPerRead;
            _cancelAfter = cancelAfter;
            _cancelAfterBytes = cancelAfterBytes;
            _failAtRead = failAtRead;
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

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_failAtRead >= 0 && _readCount >= _failAtRead)
            {
                throw new IOException("Synthetic read failure.");
            }

            var read = await _inner
                .ReadAsync(buffer[..Math.Min(buffer.Length, _maxBytesPerRead)], cancellationToken)
                .ConfigureAwait(false);
            RecordRead(read);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_failAtRead >= 0 && _readCount >= _failAtRead)
            {
                throw new IOException("Synthetic read failure.");
            }

            var read = _inner.Read(buffer, offset, Math.Min(count, _maxBytesPerRead));
            RecordRead(read);
            return read;
        }

        private void RecordRead(int read)
        {
            if (read <= 0)
            {
                return;
            }

            _readCount++;
            _bytesRead += read;
            if (_cancelAfter is not null && _bytesRead >= _cancelAfterBytes)
            {
                _cancelAfter.Cancel();
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task<byte[]> CollideAsync(Stream stream, CancellationToken cancellationToken)
    {
        await stream.CopyToAsync(Stream.Null, cancellationToken);
        return ConstantDigest;
    }
}
