using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Services;

/// <summary>
/// Explicit, read-only duplicate discovery. A fresh scoped scan supplies distinct
/// files; only files sharing a logical size are hashed with SHA-256, and files with
/// matching hashes are compared byte for byte before any group is reported.
/// Nothing is selected, marked as an original or deleted.
/// </summary>
public sealed class DuplicateDiscoveryService
{
    public const int MinimumMaxConcurrency = 2;
    public const int MaximumMaxConcurrency = 8;
    public const int DefaultMaxConcurrency = 4;
    public const int ContentBufferBytes = 64 * 1024;
    public const int MaximumStoredSkippedItems = 200;
    private const int ProgressIntervalMilliseconds = 150;

    private readonly IStorageFileSystem _fileSystem;
    private readonly StorageAnalysisService _analysisService;
    private readonly IStorageContentReader _contentReader;
    private readonly IFileHashProvider _hashProvider;
    private readonly IClock _clock;

    public DuplicateDiscoveryService(
        IStorageFileSystem fileSystem,
        StorageAnalysisService analysisService,
        IStorageContentReader contentReader,
        IFileHashProvider hashProvider,
        IClock clock)
    {
        _fileSystem = fileSystem;
        _analysisService = analysisService;
        _contentReader = contentReader;
        _hashProvider = hashProvider;
        _clock = clock;
    }

    public bool IsRunning => _analysisService.IsScanning;

    /// <exception cref="DuplicateDiscoveryInProgressException">Another scan or duplicate search is running.</exception>
    public async Task<DuplicateDiscoveryResult> DiscoverAsync(
        DuplicateDiscoveryRequest request,
        IProgress<DuplicateDiscoveryProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!_analysisService.TryReserveOperation())
        {
            throw new DuplicateDiscoveryInProgressException();
        }

        try
        {
            return await DiscoverCoreAsync(request, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _analysisService.ReleaseOperation();
        }
    }

    private async Task<DuplicateDiscoveryResult> DiscoverCoreAsync(
        DuplicateDiscoveryRequest request,
        IProgress<DuplicateDiscoveryProgress>? progress,
        CancellationToken cancellationToken)
    {
        var startedAt = _clock.UtcNow;
        var scan = await _analysisService
            .ScanReservedAsync(
                new StorageScanRequest(request.RootPath, request.Exclusions, request.MaxConcurrency),
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (scan.Outcome is StorageScanOutcome.Inaccessible or StorageScanOutcome.Cancelled)
        {
            var earlyOutcome = scan.Outcome == StorageScanOutcome.Inaccessible
                ? DuplicateDiscoveryOutcome.Inaccessible
                : DuplicateDiscoveryOutcome.Cancelled;
            return BuildEmptyResult(scan, earlyOutcome, startedAt, _clock.UtcNow);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return BuildEmptyResult(scan, DuplicateDiscoveryOutcome.Cancelled, startedAt, _clock.UtcNow);
        }

        var accumulator = new DuplicateAccumulator(progress, ProgressIntervalMilliseconds);
        var eligible = new List<ScannedFile>();
        var identities = new HashSet<FileIdentity>();
        var root = scan.RootPath;

        foreach (var rawFile in scan.Files)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (!WindowsPath.TryNormalizeLocalPath(rawFile.FullPath, out var normalized) ||
                WindowsPath.IsSamePath(normalized, root) ||
                !WindowsPath.IsUnderOrEqual(normalized, root))
            {
                accumulator.AddSkipped(rawFile.FullPath, StorageSkipReason.InvalidEntry);
                continue;
            }

            var name = WindowsPath.GetName(normalized);
            if (name.Length == 0)
            {
                accumulator.AddSkipped(normalized, StorageSkipReason.InvalidEntry);
                continue;
            }

            if (request.Exclusions.IsExcluded(normalized, name))
            {
                accumulator.AddSkipped(normalized, StorageSkipReason.Excluded);
                continue;
            }

            if (_fileSystem.IsProtectedLocation(normalized))
            {
                accumulator.AddSkipped(normalized, StorageSkipReason.ProtectedLocation);
                continue;
            }

            var file = rawFile with { FullPath = normalized, Name = name };
            if (file.Identity is null)
            {
                accumulator.AddSkipped(file.FullPath, StorageSkipReason.IdentityUnknown);
                continue;
            }

            if (!identities.Add(file.Identity.Value))
            {
                accumulator.AddSkipped(file.FullPath, StorageSkipReason.DuplicateIdentity);
                continue;
            }

            eligible.Add(file);
        }

        var candidates = eligible
            .GroupBy(file => file.LogicalBytes)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        accumulator.SetCandidateCount(candidates.Length);

        if (candidates.Length == 0 || cancellationToken.IsCancellationRequested)
        {
            accumulator.ReportProgress(force: true);
            var emptyOutcome = cancellationToken.IsCancellationRequested
                ? DuplicateDiscoveryOutcome.Cancelled
                : SkipAwareOutcome(scan, accumulator);
            return accumulator.BuildResult(scan, emptyOutcome, startedAt, _clock.UtcNow);
        }

        var maxConcurrency = Math.Clamp(
            request.MaxConcurrency,
            MinimumMaxConcurrency,
            MaximumMaxConcurrency);
        using var permits = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var hashed = new ConcurrentBag<HashedCandidate>();
        var cancelled = false;

        try
        {
            await Parallel.ForEachAsync(
                candidates,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = maxConcurrency,
                    CancellationToken = cancellationToken,
                },
                async (file, token) =>
                {
                    await permits.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        using var content = _contentReader.OpenContent(file, root, token);
                        var digest = await _hashProvider.ComputeHashAsync(content.Content, token).ConfigureAwait(false);
                        content.VerifyUnchanged();
                        token.ThrowIfCancellationRequested();
                        if (digest is null || digest.Length == 0)
                        {
                            throw new InvalidDataException("The hash provider returned no digest.");
                        }

                        hashed.Add(new HashedCandidate(file, Convert.ToHexString(digest)));
                        accumulator.RecordHashed(file.LogicalBytes);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        accumulator.AddSkipped(file.FullPath, MapSkipReason(ex));
                    }
                    finally
                    {
                        permits.Release();
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }

        if (!cancelled)
        {
            var buckets = hashed
                .GroupBy(candidate => new HashBucketKey(candidate.File.LogicalBytes, candidate.HashHex))
                .Where(group => group.Count() > 1)
                .Select(group => group
                    .Select(item => item.File)
                    .OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase)
                    .ToArray())
                .OrderBy(files => files[0].FullPath, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            try
            {
                await Parallel.ForEachAsync(
                    buckets,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = maxConcurrency,
                        CancellationToken = cancellationToken,
                    },
                    async (bucket, token) =>
                    {
                        var classes = await PartitionByContentAsync(bucket, root, permits, accumulator, token)
                            .ConfigureAwait(false);
                        if (classes.Count > 1)
                        {
                            accumulator.RecordCollisionBucket();
                        }

                        foreach (var group in classes)
                        {
                            if (group.Count < 2)
                            {
                                continue;
                            }

                            var status = group[0].LogicalBytes == 0
                                ? DuplicateComparisonStatus.ConfirmedEmpty
                                : DuplicateComparisonStatus.ConfirmedIdentical;
                            accumulator.AddGroup(new PendingGroup(
                                group[0].LogicalBytes,
                                status,
                                group.OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase).ToArray()));
                        }
                    }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }

        accumulator.ReportProgress(force: true);
        var outcome = cancelled
            ? DuplicateDiscoveryOutcome.Cancelled
            : SkipAwareOutcome(scan, accumulator);
        return accumulator.BuildResult(scan, outcome, startedAt, _clock.UtcNow);
    }

    private async Task<List<List<ScannedFile>>> PartitionByContentAsync(
        IReadOnlyList<ScannedFile> bucket,
        string root,
        SemaphoreSlim permits,
        DuplicateAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        var classes = new List<List<ScannedFile>>();
        foreach (var candidate in bucket)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidateFailed = false;
            var placed = false;
            var classIndex = 0;
            while (classIndex < classes.Count)
            {
                var representative = classes[classIndex][0];
                var comparison = await CompareAsync(candidate, representative, root, permits, cancellationToken)
                    .ConfigureAwait(false);
                if (comparison.Kind == ByteCompareKind.Failed)
                {
                    var failedFile = comparison.FailedFile!;
                    accumulator.AddSkipped(failedFile.FullPath, MapSkipReason(comparison.Error!));
                    if (ReferenceEquals(failedFile, candidate) ||
                        string.Equals(failedFile.FullPath, candidate.FullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        candidateFailed = true;
                        break;
                    }

                    classes[classIndex].RemoveAt(0);
                    if (classes[classIndex].Count == 0)
                    {
                        classes.RemoveAt(classIndex);
                    }

                    continue;
                }

                if (comparison.Kind == ByteCompareKind.Equal)
                {
                    classes[classIndex].Add(candidate);
                    placed = true;
                    break;
                }

                classIndex++;
            }

            if (!candidateFailed && !placed && !cancellationToken.IsCancellationRequested)
            {
                classes.Add([candidate]);
            }
        }

        return classes;
    }

    private async Task<ByteCompareResult> CompareAsync(
        ScannedFile first,
        ScannedFile second,
        string root,
        SemaphoreSlim permits,
        CancellationToken cancellationToken)
    {
        await permits.WaitAsync(cancellationToken).ConfigureAwait(false);
        IStorageContentStream? firstStream = null;
        IStorageContentStream? secondStream = null;
        byte[]? firstBuffer = null;
        byte[]? secondBuffer = null;
        try
        {
            try
            {
                firstStream = _contentReader.OpenContent(first, root, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return ByteCompareResult.Failed(first, ex);
            }

            try
            {
                secondStream = _contentReader.OpenContent(second, root, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return ByteCompareResult.Failed(second, ex);
            }

            firstBuffer = ArrayPool<byte>.Shared.Rent(ContentBufferBytes);
            secondBuffer = ArrayPool<byte>.Shared.Rent(ContentBufferBytes);
            var equal = true;
            while (true)
            {
                int firstRead;
                int secondRead;
                try
                {
                    firstRead = await BoundedContentReader
                        .ReadChunkAsync(firstStream.Content, firstBuffer, ContentBufferBytes, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return ByteCompareResult.Failed(first, ex);
                }

                try
                {
                    secondRead = await BoundedContentReader
                        .ReadChunkAsync(secondStream.Content, secondBuffer, ContentBufferBytes, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return ByteCompareResult.Failed(second, ex);
                }

                if (firstRead != secondRead)
                {
                    equal = false;
                    break;
                }

                if (firstRead == 0)
                {
                    break;
                }

                if (!firstBuffer.AsSpan(0, firstRead).SequenceEqual(secondBuffer.AsSpan(0, secondRead)))
                {
                    equal = false;
                    break;
                }
            }

            try
            {
                firstStream.VerifyUnchanged();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return ByteCompareResult.Failed(first, ex);
            }

            try
            {
                secondStream.VerifyUnchanged();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return ByteCompareResult.Failed(second, ex);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return equal ? ByteCompareResult.Equal() : ByteCompareResult.NotEqual();
        }
        finally
        {
            if (firstBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(firstBuffer);
            }

            if (secondBuffer is not null)
            {
                ArrayPool<byte>.Shared.Return(secondBuffer);
            }

            secondStream?.Dispose();
            firstStream?.Dispose();
            permits.Release();
        }
    }

    private static DuplicateDiscoveryOutcome SkipAwareOutcome(
        StorageScanResult scan,
        DuplicateAccumulator accumulator)
    {
        if (scan.Outcome == StorageScanOutcome.Inaccessible)
        {
            return DuplicateDiscoveryOutcome.Inaccessible;
        }

        if (scan.Outcome == StorageScanOutcome.Partial || accumulator.HasSkippedItems)
        {
            return DuplicateDiscoveryOutcome.Partial;
        }

        return DuplicateDiscoveryOutcome.Complete;
    }

    private static StorageSkipReason MapSkipReason(Exception exception) => exception switch
    {
        StorageFileContentRejectedException rejected => rejected.Reason,
        StorageFileChangedException => StorageSkipReason.ChangedDuringScan,
        FileNotFoundException or DirectoryNotFoundException => StorageSkipReason.Disappeared,
        UnauthorizedAccessException => StorageSkipReason.PermissionDenied,
        IOException => StorageSkipReason.FileAccessFailed,
        _ => StorageSkipReason.Unknown,
    };

    private static DuplicateDiscoveryResult BuildEmptyResult(
        StorageScanResult scan,
        DuplicateDiscoveryOutcome outcome,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt) =>
        new(
            scan.RootPath,
            outcome,
            startedAt,
            completedAt,
            scan,
            0,
            0,
            0,
            0,
            [],
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            scan.Outcome == StorageScanOutcome.Inaccessible
                ? scan.RejectionReason
                : FolderScopeRejectionReason.None);

    private readonly record struct HashBucketKey(long LogicalBytes, string HashHex);

    private sealed record HashedCandidate(ScannedFile File, string HashHex);

    private sealed record PendingGroup(
        long LogicalBytes,
        DuplicateComparisonStatus Status,
        IReadOnlyList<ScannedFile> Files);

    private enum ByteCompareKind
    {
        Equal,
        NotEqual,
        Failed,
    }

    private sealed record ByteCompareResult(
        ByteCompareKind Kind,
        ScannedFile? FailedFile,
        Exception? Error)
    {
        public static ByteCompareResult Equal() => new(ByteCompareKind.Equal, null, null);

        public static ByteCompareResult NotEqual() => new(ByteCompareKind.NotEqual, null, null);

        public static ByteCompareResult Failed(ScannedFile file, Exception error) =>
            new(ByteCompareKind.Failed, file, error);
    }

    private sealed class DuplicateAccumulator
    {
        private readonly object _gate = new();
        private readonly IProgress<DuplicateDiscoveryProgress>? _progress;
        private readonly int _progressIntervalMilliseconds;
        private readonly Stopwatch _progressWatch = Stopwatch.StartNew();
        private readonly List<PendingGroup> _groups = [];
        private readonly List<SkippedStorageItem> _skipped = [];
        private readonly HashSet<string> _skippedPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<StorageSkipReason, int> _skipCounts = [];
        private long _lastProgressMilliseconds;
        private int _candidateCount;
        private int _hashedCount;
        private long _hashedBytes;
        private int _hashCollisionBuckets;
        private int _skippedTotal;
        private bool _skippedTruncated;

        public DuplicateAccumulator(IProgress<DuplicateDiscoveryProgress>? progress, int progressIntervalMilliseconds)
        {
            _progress = progress;
            _progressIntervalMilliseconds = progressIntervalMilliseconds;
        }

        public bool HasSkippedItems
        {
            get
            {
                lock (_gate)
                {
                    return _skippedTotal > 0;
                }
            }
        }

        public void SetCandidateCount(int count)
        {
            lock (_gate)
            {
                _candidateCount = count;
            }
        }

        public void RecordHashed(long logicalBytes)
        {
            lock (_gate)
            {
                _hashedCount++;
                _hashedBytes += logicalBytes;
            }

            ReportProgress(force: false);
        }

        public void RecordCollisionBucket()
        {
            lock (_gate)
            {
                _hashCollisionBuckets++;
            }
        }

        public void AddGroup(PendingGroup group)
        {
            lock (_gate)
            {
                _groups.Add(group);
            }
        }

        public void AddSkipped(string fullPath, StorageSkipReason reason)
        {
            lock (_gate)
            {
                if (!_skippedPaths.Add(fullPath))
                {
                    return;
                }

                _skippedTotal++;
                _skipCounts[reason] = _skipCounts.GetValueOrDefault(reason) + 1;
                if (_skipped.Count < MaximumStoredSkippedItems)
                {
                    _skipped.Add(new SkippedStorageItem(fullPath, reason, IsDirectory: false));
                }
                else
                {
                    _skippedTruncated = true;
                }
            }
        }

        public void ReportProgress(bool force)
        {
            if (_progress is null)
            {
                return;
            }

            DuplicateDiscoveryProgress snapshot;
            lock (_gate)
            {
                var now = _progressWatch.ElapsedMilliseconds;
                if (!force && now - _lastProgressMilliseconds < _progressIntervalMilliseconds)
                {
                    return;
                }

                _lastProgressMilliseconds = now;
                snapshot = new DuplicateDiscoveryProgress(_candidateCount, _hashedCount, _hashedBytes);
            }

            _progress.Report(snapshot);
        }

        public DuplicateDiscoveryResult BuildResult(
            StorageScanResult scan,
            DuplicateDiscoveryOutcome outcome,
            DateTimeOffset startedAt,
            DateTimeOffset completedAt)
        {
            lock (_gate)
            {
                var groups = _groups
                    .OrderByDescending(group => group.LogicalBytes)
                    .ThenBy(group => group.Files[0].FullPath, StringComparer.OrdinalIgnoreCase)
                    .Select((group, index) => new DuplicateGroup(
                        index + 1,
                        group.LogicalBytes,
                        group.Status,
                        group.Files))
                    .ToArray();
                var confirmedFileCount = groups.Sum(group => group.Files.Count);
                var unmatched = Math.Max(0, _hashedCount - confirmedFileCount);
                var skipped = _skipped
                    .OrderBy(item => item.FullPath, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Reason)
                    .ToArray();
                return new DuplicateDiscoveryResult(
                    scan.RootPath,
                    outcome,
                    startedAt,
                    completedAt,
                    scan,
                    _candidateCount,
                    _hashedCount,
                    _hashCollisionBuckets,
                    unmatched,
                    groups,
                    skipped,
                    new Dictionary<StorageSkipReason, int>(_skipCounts),
                    _skippedTotal,
                    _skippedTruncated,
                    outcome == DuplicateDiscoveryOutcome.Inaccessible
                        ? scan.RejectionReason
                        : FolderScopeRejectionReason.None);
            }
        }
    }
}

/// <summary>
/// SHA-256 hashing with a single bounded buffer. Hashes are kept in memory only and
/// are never written to logs, activity history or saved reports.
/// </summary>
public sealed class Sha256FileHashProvider : IFileHashProvider
{
    public async ValueTask<byte[]> ComputeHashAsync(Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(DuplicateDiscoveryService.ContentBufferBytes);
        try
        {
            while (true)
            {
                var read = await content
                    .ReadAsync(buffer.AsMemory(0, DuplicateDiscoveryService.ContentBufferBytes), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                hasher.AppendData(buffer, 0, read);
            }

            return hasher.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
