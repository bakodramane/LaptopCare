using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Services;

/// <summary>
/// Streams a read-only folder analysis with bounded concurrency. Directory workers
/// enumerate without following reparse points; file workers read metadata and
/// identify hard-link duplicates by volume and file ID.
/// </summary>
public sealed class StorageAnalysisService
{
    public const int DefaultMaxConcurrency = 4;
    public const int MinimumMaxConcurrency = 2;
    public const int MaximumMaxConcurrency = 8;
    public const int MaximumStoredSkippedItems = 200;
    private const int ProgressIntervalMilliseconds = 150;

    private readonly IStorageFileSystem _fileSystem;
    private readonly IClock _clock;
    private int _scanning;

    public StorageAnalysisService(IStorageFileSystem fileSystem, IClock clock)
    {
        _fileSystem = fileSystem;
        _clock = clock;
    }

    public bool IsScanning => Volatile.Read(ref _scanning) == 1;

    /// <exception cref="StorageScanInProgressException">Another scan is running.</exception>
    public async Task<StorageScanResult> ScanAsync(
        StorageScanRequest request,
        IProgress<StorageScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!TryReserveOperation())
        {
            throw new StorageScanInProgressException();
        }

        try
        {
            return await ScanReservedAsync(request, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseOperation();
        }
    }

    internal bool TryReserveOperation() => Interlocked.CompareExchange(ref _scanning, 1, 0) == 0;

    internal void ReleaseOperation() => Volatile.Write(ref _scanning, 0);

    internal async Task<StorageScanResult> ScanReservedAsync(
        StorageScanRequest request,
        IProgress<StorageScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var startedAt = _clock.UtcNow;
        return await ScanCoreAsync(request, progress, startedAt, cancellationToken).ConfigureAwait(false);
    }

    private async Task<StorageScanResult> ScanCoreAsync(
        StorageScanRequest request,
        IProgress<StorageScanProgress>? progress,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return BuildEmptyResult(
                string.Empty,
                StorageScanOutcome.Cancelled,
                startedAt,
                _clock.UtcNow,
                FolderScopeRejectionReason.None);
        }

        if (!WindowsPath.TryNormalizeLocalPath(request.RootPath, out var root, out var pathReason))
        {
            return BuildEmptyResult(
                string.Empty,
                StorageScanOutcome.Inaccessible,
                startedAt,
                _clock.UtcNow,
                pathReason);
        }

        StorageRootProbe probe;
        try
        {
            probe = _fileSystem.InspectRoot(root, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return BuildEmptyResult(root, StorageScanOutcome.Cancelled, startedAt, _clock.UtcNow, FolderScopeRejectionReason.None);
        }
        catch (UnauthorizedAccessException)
        {
            return BuildEmptyResult(root, StorageScanOutcome.Inaccessible, startedAt, _clock.UtcNow, FolderScopeRejectionReason.Inaccessible);
        }
        catch (IOException)
        {
            return BuildEmptyResult(root, StorageScanOutcome.Inaccessible, startedAt, _clock.UtcNow, FolderScopeRejectionReason.Inaccessible);
        }

        var validation = FolderScopePolicy.Validate(root, probe);
        if (!validation.IsValid)
        {
            return BuildEmptyResult(
                root,
                StorageScanOutcome.Inaccessible,
                startedAt,
                _clock.UtcNow,
                validation.Reason);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return BuildEmptyResult(root, StorageScanOutcome.Cancelled, startedAt, _clock.UtcNow, FolderScopeRejectionReason.None);
        }

        var maxConcurrency = Math.Clamp(
            request.MaxConcurrency,
            MinimumMaxConcurrency,
            MaximumMaxConcurrency);
        var directoryWorkerCount = Math.Max(1, maxConcurrency / 2);
        var fileWorkerCount = Math.Max(1, maxConcurrency - directoryWorkerCount);
        var fileChannelCapacity = Math.Max(32, fileWorkerCount * 32);

        var accumulator = new ScanAccumulator(progress, ProgressIntervalMilliseconds);
        var directoryQueue = new ConcurrentQueue<string>();
        using var directorySignal = new SemaphoreSlim(0);
        using var workerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fileChannel = Channel.CreateBounded<StorageEntry>(
            new BoundedChannelOptions(fileChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false,
            });

        var pendingDirectories = 1;
        var stopDirectoryWorkers = 0;
        var directoriesCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        directoryQueue.Enqueue(root);
        directorySignal.Release();

        void EnqueueDirectory(string directory)
        {
            Interlocked.Increment(ref pendingDirectories);
            directoryQueue.Enqueue(directory);
            directorySignal.Release();
        }

        Task DirectoryWorkerAsync()
        {
            return Task.Factory.StartNew(async () =>
            {
                while (true)
                {
                    try
                    {
                        await directorySignal.WaitAsync(workerCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (Volatile.Read(ref stopDirectoryWorkers) == 1)
                    {
                        break;
                    }

                    if (!directoryQueue.TryDequeue(out var directory))
                    {
                        continue;
                    }

                    var isRoot = WindowsPath.IsSamePath(directory, root);
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        foreach (var rawEntry in _fileSystem.Enumerate(directory, cancellationToken))
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            if (!WindowsPath.TryNormalizeLocalPath(rawEntry.FullPath, out var normalizedEntryPath) ||
                                WindowsPath.IsSamePath(normalizedEntryPath, root) ||
                                !WindowsPath.IsUnderOrEqual(normalizedEntryPath, root))
                            {
                                accumulator.AddSkipped(rawEntry.FullPath, StorageSkipReason.InvalidEntry, rawEntry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            var name = WindowsPath.GetName(normalizedEntryPath);
                            if (name.Length == 0)
                            {
                                accumulator.AddSkipped(normalizedEntryPath, StorageSkipReason.InvalidEntry, rawEntry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            var entry = rawEntry with { FullPath = normalizedEntryPath, Name = name };
                            if (request.Exclusions.IsExcluded(entry.FullPath, entry.Name))
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.Excluded, entry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            if (_fileSystem.IsProtectedLocation(entry.FullPath))
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.ProtectedLocation, entry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            if (entry.IsOfflinePlaceholder)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.OfflinePlaceholder, entry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            if (entry.IsReparsePoint)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.ReparsePoint, entry.Kind == StorageEntryKind.Directory);
                                continue;
                            }

                            if (entry.Kind == StorageEntryKind.Directory)
                            {
                                EnqueueDirectory(entry.FullPath);
                            }
                            else
                            {
                                await fileChannel.Writer.WriteAsync(entry, workerCts.Token).ConfigureAwait(false);
                            }
                        }

                        accumulator.DirectoryScanned();
                        accumulator.ReportProgress(force: false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (StorageDirectoryRejectedException ex)
                    {
                        if (isRoot)
                        {
                            accumulator.MarkRootInaccessible(ex.RootReason);
                        }

                        accumulator.AddSkipped(directory, ex.SkipReason, isDirectory: true);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        if (isRoot)
                        {
                            accumulator.MarkRootInaccessible(FolderScopeRejectionReason.Inaccessible);
                        }

                        accumulator.AddSkipped(directory, StorageSkipReason.PermissionDenied, isDirectory: true);
                    }
                    catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
                    {
                        if (isRoot)
                        {
                            accumulator.MarkRootInaccessible(FolderScopeRejectionReason.NotFound);
                        }

                        accumulator.AddSkipped(directory, StorageSkipReason.Disappeared, isDirectory: true);
                    }
                    catch (IOException)
                    {
                        if (isRoot)
                        {
                            accumulator.MarkRootInaccessible(FolderScopeRejectionReason.Inaccessible);
                        }

                        accumulator.AddSkipped(directory, StorageSkipReason.FileAccessFailed, isDirectory: true);
                    }
                    catch (Exception)
                    {
                        if (isRoot)
                        {
                            accumulator.MarkRootInaccessible(FolderScopeRejectionReason.Inaccessible);
                        }

                        accumulator.AddSkipped(directory, StorageSkipReason.Unknown, isDirectory: true);
                    }
                    finally
                    {
                        if (Interlocked.Decrement(ref pendingDirectories) == 0)
                        {
                            directoriesCompleted.TrySetResult();
                        }
                    }
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        }

        Task FileWorkerAsync()
        {
            return Task.Factory.StartNew(async () =>
            {
                try
                {
                    while (await fileChannel.Reader.WaitToReadAsync(workerCts.Token).ConfigureAwait(false))
                    {
                        while (fileChannel.Reader.TryRead(out var entry))
                        {
                            if (cancellationToken.IsCancellationRequested)
                            {
                                return;
                            }

                            try
                            {
                                var metadata = _fileSystem.ReadFileMetadata(entry, cancellationToken);
                                if (metadata.LogicalBytes < 0 || metadata.AllocatedBytes is < 0)
                                {
                                    accumulator.AddSkipped(entry.FullPath, StorageSkipReason.InvalidEntry, isDirectory: false);
                                }
                                else
                                {
                                    accumulator.AddFile(root, entry, metadata);
                                }
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                return;
                            }
                            catch (StorageFileChangedException)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.ChangedDuringScan, isDirectory: false);
                            }
                            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.Disappeared, isDirectory: false);
                            }
                            catch (UnauthorizedAccessException)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.PermissionDenied, isDirectory: false);
                            }
                            catch (IOException)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.FileAccessFailed, isDirectory: false);
                            }
                            catch (Exception)
                            {
                                accumulator.AddSkipped(entry.FullPath, StorageSkipReason.Unknown, isDirectory: false);
                            }

                            accumulator.ReportProgress(force: false);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        }

        var directoryWorkers = new List<Task>(directoryWorkerCount);
        for (var index = 0; index < directoryWorkerCount; index++)
        {
            directoryWorkers.Add(DirectoryWorkerAsync());
        }

        var fileWorkers = new List<Task>(fileWorkerCount);
        for (var index = 0; index < fileWorkerCount; index++)
        {
            fileWorkers.Add(FileWorkerAsync());
        }

        try
        {
            try
            {
                await directoriesCompleted.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Workers observe the same cancellation token and stop.
            }

            Volatile.Write(ref stopDirectoryWorkers, 1);
            for (var index = 0; index < directoryWorkerCount; index++)
            {
                directorySignal.Release();
            }

            await Task.WhenAll(directoryWorkers).ConfigureAwait(false);
            fileChannel.Writer.TryComplete();
            await Task.WhenAll(fileWorkers).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref stopDirectoryWorkers, 1);
            fileChannel.Writer.TryComplete();
            workerCts.Cancel();
            for (var index = 0; index < directoryWorkerCount; index++)
            {
                directorySignal.Release();
            }

            try
            {
                await Task.WhenAll(directoryWorkers).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            try
            {
                await Task.WhenAll(fileWorkers).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        accumulator.ReportProgress(force: true);
        var completedAt = _clock.UtcNow;
        return accumulator.BuildResult(root, cancellationToken.IsCancellationRequested, startedAt, completedAt);
    }

    private static StorageScanResult BuildEmptyResult(
        string rootPath,
        StorageScanOutcome outcome,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        FolderScopeRejectionReason rejectionReason)
    {
        return new StorageScanResult(
            rootPath,
            outcome,
            startedAt,
            completedAt,
            [],
            new FolderTotals(0, 0, 0, 0, 0, 0, 0),
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            rejectionReason);
    }

    private sealed class ScanAccumulator
    {
        private readonly object _gate = new();
        private readonly IProgress<StorageScanProgress>? _progress;
        private readonly int _progressIntervalMilliseconds;
        private readonly Stopwatch _progressWatch = Stopwatch.StartNew();
        private readonly List<ScannedFile> _files = [];
        private readonly HashSet<FileIdentity> _identities = [];
        private readonly List<SkippedStorageItem> _skipped = [];
        private readonly Dictionary<StorageSkipReason, int> _skipCounts = [];
        private long _lastProgressMilliseconds;
        private long _logicalBytes;
        private int _directoriesScanned;
        private int _skippedTotal;
        private bool _skippedTruncated;
        private bool _hasScanErrors;
        private bool _rootInaccessible;
        private FolderScopeRejectionReason _rootRejectionReason;

        public ScanAccumulator(IProgress<StorageScanProgress>? progress, int progressIntervalMilliseconds)
        {
            _progress = progress;
            _progressIntervalMilliseconds = progressIntervalMilliseconds;
        }

        public void DirectoryScanned()
        {
            lock (_gate)
            {
                _directoriesScanned++;
            }
        }

        public void MarkRootInaccessible(FolderScopeRejectionReason reason)
        {
            lock (_gate)
            {
                _rootInaccessible = true;
                _rootRejectionReason = reason;
            }
        }

        public void AddFile(string root, StorageEntry entry, StorageFileMetadata metadata)
        {
            lock (_gate)
            {
                if (metadata.Identity is { } identity && !_identities.Add(identity))
                {
                    AddSkippedLocked(entry.FullPath, StorageSkipReason.DuplicateIdentity, isDirectory: false);
                    return;
                }

                var relativePath = WindowsPath.GetRelativePath(root, entry.FullPath);
                var folder = WindowsPath.GetParent(relativePath);
                _files.Add(new ScannedFile(
                    entry.FullPath,
                    folder ?? string.Empty,
                    entry.Name,
                    WindowsPath.GetExtension(entry.Name),
                    metadata.LogicalBytes,
                    metadata.AllocatedBytes,
                    metadata.LastModifiedUtc,
                    metadata.Identity));
                _logicalBytes += metadata.LogicalBytes;
            }
        }

        public void AddSkipped(string fullPath, StorageSkipReason reason, bool isDirectory)
        {
            lock (_gate)
            {
                AddSkippedLocked(fullPath, reason, isDirectory);
            }
        }

        public void ReportProgress(bool force)
        {
            if (_progress is null)
            {
                return;
            }

            StorageScanProgress snapshot;
            lock (_gate)
            {
                var now = _progressWatch.ElapsedMilliseconds;
                if (!force && now - _lastProgressMilliseconds < _progressIntervalMilliseconds)
                {
                    return;
                }

                _lastProgressMilliseconds = now;
                snapshot = new StorageScanProgress(_files.Count, _directoriesScanned, _logicalBytes);
            }

            _progress.Report(snapshot);
        }

        public StorageScanResult BuildResult(
            string root,
            bool cancelled,
            DateTimeOffset startedAt,
            DateTimeOffset completedAt)
        {
            lock (_gate)
            {
                var files = _files
                    .OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var allocatedUnknown = files.Count(file => file.AllocatedBytes is null);
                var identityUnknown = files.Count(file => file.Identity is null);
                long? allocatedTotal = allocatedUnknown == 0
                    ? files.Sum(file => file.AllocatedBytes ?? 0)
                    : null;
                var skippedCounts = new Dictionary<StorageSkipReason, int>(_skipCounts);
                var deduplicated = skippedCounts.GetValueOrDefault(StorageSkipReason.DuplicateIdentity);
                var totals = new FolderTotals(
                    files.Length,
                    _directoriesScanned,
                    files.Sum(file => file.LogicalBytes),
                    allocatedTotal,
                    allocatedUnknown,
                    identityUnknown,
                    deduplicated);

                var outcome = cancelled
                    ? StorageScanOutcome.Cancelled
                    : _rootInaccessible
                        ? StorageScanOutcome.Inaccessible
                        : _hasScanErrors
                            ? StorageScanOutcome.Partial
                            : StorageScanOutcome.Complete;

                return new StorageScanResult(
                    root,
                    outcome,
                    startedAt,
                    completedAt,
                    files,
                    totals,
                    _skipped.ToArray(),
                    skippedCounts,
                    _skippedTotal,
                    _skippedTruncated,
                    _rootInaccessible ? _rootRejectionReason : FolderScopeRejectionReason.None);
            }
        }

        private void AddSkippedLocked(string fullPath, StorageSkipReason reason, bool isDirectory)
        {
            _skippedTotal++;
            _skipCounts[reason] = _skipCounts.GetValueOrDefault(reason) + 1;
            if (_skipped.Count < MaximumStoredSkippedItems)
            {
                _skipped.Add(new SkippedStorageItem(fullPath, reason, isDirectory));
            }
            else
            {
                _skippedTruncated = true;
            }

            if (reason is StorageSkipReason.PermissionDenied
                or StorageSkipReason.FileAccessFailed
                or StorageSkipReason.Disappeared
                or StorageSkipReason.ChangedDuringScan
                or StorageSkipReason.InvalidEntry
                or StorageSkipReason.Unknown)
            {
                _hasScanErrors = true;
            }
        }
    }
}
