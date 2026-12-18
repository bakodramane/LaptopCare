using System.IO;
using System.Security.Cryptography;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.UnitTests.Fakes;

/// <summary>
/// In-memory file system for portable scanner tests. Paths are Windows paths.
/// </summary>
public sealed class FakeStorageFileSystem : IStorageFileSystem, IStorageContentReader
{
    private int _activeOperations;
    private int _maximumConcurrentOperations;
    private int _enumerateCallCount;
    private int _metadataReadCount;
    private int _inspectRootCallCount;
    private int _contentOpenCount;
    private int _activeContentStreams;
    private int _maximumActiveContentStreams;

    public StorageRootProbe RootProbe { get; set; } =
        new(true, true, StorageLocationKind.FixedDrive, false, false, false);

    public Func<string, CancellationToken, StorageRootProbe>? InspectRootHandler { get; set; }

    public Func<string, CancellationToken, IEnumerable<StorageEntry>>? EnumerateHandler { get; set; }

    public Func<StorageEntry, CancellationToken, StorageFileMetadata>? MetadataHandler { get; set; }

    public Dictionary<string, List<StorageEntry>> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, StorageFileMetadata> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> DirectoryErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> FileErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, byte[]> Contents { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> ContentOpenErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> ContentVerifyErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Func<ScannedFile, string, CancellationToken, IStorageContentStream>? ContentOpenHandler { get; set; }

    public Action<ScannedFile>? BeforeContentVerify { get; set; }

    public List<string> ProtectedRoots { get; } = [];

    public int EnumerateCallCount => Volatile.Read(ref _enumerateCallCount);

    public int MetadataReadCount => Volatile.Read(ref _metadataReadCount);

    public int InspectRootCallCount => Volatile.Read(ref _inspectRootCallCount);

    public int ContentOpenCount => Volatile.Read(ref _contentOpenCount);

    public int ActiveContentStreams => Volatile.Read(ref _activeContentStreams);

    public int MaximumActiveContentStreams => Volatile.Read(ref _maximumActiveContentStreams);

    public int ActiveOperations => Volatile.Read(ref _activeOperations);

    public int MaximumConcurrentOperations => Volatile.Read(ref _maximumConcurrentOperations);

    public StorageEntry AddFolder(string path, bool reparse = false, bool offline = false)
    {
        var entry = new StorageEntry(
            path,
            WindowsPath.GetName(path),
            StorageEntryKind.Directory,
            reparse,
            offline,
            null,
            null);
        AttachToParent(entry);
        if (!Directories.ContainsKey(path))
        {
            Directories[path] = [];
        }

        return entry;
    }

    public StorageEntry AddFile(
        string path,
        long logicalBytes,
        long? allocatedBytes = null,
        DateTimeOffset? modified = null,
        FileIdentity? identity = null,
        bool reparse = false,
        bool offline = false)
    {
        var lastModified = modified ?? new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var entry = new StorageEntry(
            path,
            WindowsPath.GetName(path),
            StorageEntryKind.File,
            reparse,
            offline,
            logicalBytes,
            lastModified);
        AttachToParent(entry);
        Metadata[path] = new StorageFileMetadata(
            logicalBytes,
            allocatedBytes ?? logicalBytes,
            lastModified,
            identity);
        return entry;
    }

    public StorageEntry AddEntryOnly(
        string path,
        StorageEntryKind kind,
        bool reparse = false,
        bool offline = false,
        long? sizeHint = null,
        DateTimeOffset? modified = null)
    {
        var entry = new StorageEntry(
            path,
            WindowsPath.GetName(path),
            kind,
            reparse,
            offline,
            sizeHint,
            modified ?? new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        AttachToParent(entry);
        return entry;
    }

    public void AttachEntry(string directory, StorageEntry entry)
    {
        if (!Directories.ContainsKey(directory))
        {
            Directories[directory] = [];
        }

        Directories[directory].Add(entry);
    }

    public StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _inspectRootCallCount);
        cancellationToken.ThrowIfCancellationRequested();
        return InspectRootHandler is not null
            ? InspectRootHandler(normalizedPath, cancellationToken)
            : RootProbe;
    }

    public IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken) =>
        EnumerateCore(normalizedDirectory, cancellationToken);

    public StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _metadataReadCount);
        EnterOperation();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MetadataHandler is not null)
            {
                return MetadataHandler(entry, cancellationToken);
            }

            if (FileErrors.TryGetValue(entry.FullPath, out var error))
            {
                throw error;
            }

            if (Metadata.TryGetValue(entry.FullPath, out var metadata))
            {
                return metadata;
            }

            throw new FileNotFoundException("The fake file does not exist.", entry.FullPath);
        }
        finally
        {
            ExitOperation();
        }
    }

    public void SetContent(string path, byte[] content)
    {
        Contents[path] = content;
    }

    public IStorageContentStream OpenContent(
        ScannedFile expectedFile,
        string rootPath,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _contentOpenCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedFile.Identity is null)
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.IdentityUnknown,
                "The fake file has no identity.");
        }

        if (!WindowsPath.TryNormalizeLocalPath(expectedFile.FullPath, out var normalized) ||
            !WindowsPath.TryNormalizeLocalPath(rootPath, out var normalizedRoot) ||
            !WindowsPath.IsUnderOrEqual(normalized, normalizedRoot) ||
            WindowsPath.IsSamePath(normalized, normalizedRoot))
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.InvalidEntry,
                "The fake file is outside the scope.");
        }

        if (ProtectedRoots.Any(root => WindowsPath.IsUnderOrEqual(normalized, root)))
        {
            throw new StorageFileContentRejectedException(
                StorageSkipReason.ProtectedLocation,
                "The fake file is protected.");
        }

        if (ContentOpenErrors.TryGetValue(normalized, out var openError))
        {
            throw openError;
        }

        IStorageContentStream inner;
        if (ContentOpenHandler is not null)
        {
            inner = ContentOpenHandler(expectedFile, normalizedRoot, cancellationToken);
        }
        else
        {
            if (!Contents.TryGetValue(normalized, out var content))
            {
                throw new FileNotFoundException("The fake content does not exist.", normalized);
            }

            if (content.Length != expectedFile.LogicalBytes)
            {
                throw new StorageFileChangedException();
            }

            inner = new FakeContentStream(
                normalized,
                content,
                this,
                ContentVerifyErrors,
                BeforeContentVerify,
                expectedFile);
        }

        EnterContentStream();
        return new TrackedContentStream(inner, this);
    }

    public bool IsProtectedLocation(string normalizedPath) =>
        ProtectedRoots.Any(root => WindowsPath.IsUnderOrEqual(normalizedPath, root));

    private IEnumerable<StorageEntry> EnumerateCore(string normalizedDirectory, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _enumerateCallCount);
        cancellationToken.ThrowIfCancellationRequested();
        EnterOperation();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<StorageEntry> entries;
            if (EnumerateHandler is not null)
            {
                entries = EnumerateHandler(normalizedDirectory, cancellationToken).ToArray();
            }
            else if (DirectoryErrors.TryGetValue(normalizedDirectory, out var error))
            {
                throw error;
            }
            else if (Directories.TryGetValue(normalizedDirectory, out var directoryEntries))
            {
                entries = directoryEntries.ToArray();
            }
            else
            {
                throw new DirectoryNotFoundException($"The fake directory '{normalizedDirectory}' does not exist.");
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return entry;
            }
        }
        finally
        {
            ExitOperation();
        }
    }

    private void AttachToParent(StorageEntry entry)
    {
        var parent = WindowsPath.GetParent(entry.FullPath);
        if (parent is null || WindowsPath.IsDriveRoot(parent))
        {
            return;
        }

        AttachEntry(parent, entry);
    }

    private void EnterOperation()
    {
        var active = Interlocked.Increment(ref _activeOperations);
        var currentMax = Volatile.Read(ref _maximumConcurrentOperations);
        while (active > currentMax)
        {
            var observed = Interlocked.CompareExchange(
                ref _maximumConcurrentOperations,
                active,
                currentMax);
            if (observed == currentMax)
            {
                break;
            }

            currentMax = observed;
        }
    }

    private void ExitOperation()
    {
        Interlocked.Decrement(ref _activeOperations);
    }

    private void EnterContentStream()
    {
        var active = Interlocked.Increment(ref _activeContentStreams);
        var currentMax = Volatile.Read(ref _maximumActiveContentStreams);
        while (active > currentMax)
        {
            var observed = Interlocked.CompareExchange(
                ref _maximumActiveContentStreams,
                active,
                currentMax);
            if (observed == currentMax)
            {
                break;
            }

            currentMax = observed;
        }
    }

    private void ExitContentStream()
    {
        Interlocked.Decrement(ref _activeContentStreams);
    }

    private sealed class FakeContentStream : IStorageContentStream
    {
        private readonly string _path;
        private readonly MemoryStream _stream;
        private readonly IReadOnlyDictionary<string, Exception> _verifyErrors;
        private readonly Action<ScannedFile>? _beforeVerify;
        private readonly ScannedFile _expected;

        public FakeContentStream(
            string path,
            byte[] content,
            FakeStorageFileSystem owner,
            IReadOnlyDictionary<string, Exception> verifyErrors,
            Action<ScannedFile>? beforeVerify,
            ScannedFile expected)
        {
            _path = path;
            _stream = new MemoryStream(content, writable: false);
            _verifyErrors = verifyErrors;
            _beforeVerify = beforeVerify;
            _expected = expected;
        }

        public Stream Content => _stream;

        public void VerifyUnchanged()
        {
            _beforeVerify?.Invoke(_expected);
            if (_verifyErrors.TryGetValue(_path, out var error))
            {
                throw error;
            }
        }

        public void Dispose()
        {
            _stream.Dispose();
        }
    }

    private sealed class TrackedContentStream : IStorageContentStream
    {
        private readonly IStorageContentStream _inner;
        private readonly FakeStorageFileSystem _owner;
        private int _disposed;

        public TrackedContentStream(IStorageContentStream inner, FakeStorageFileSystem owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public Stream Content => _inner.Content;

        public void VerifyUnchanged() => _inner.VerifyUnchanged();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _inner.Dispose();
                _owner.ExitContentStream();
            }
        }
    }
}

public sealed class FakeFolderPicker : IFolderPicker
{
    public string? NextFolder { get; set; }

    public string? LastTitle { get; private set; }

    public string? PickFolder(string title)
    {
        LastTitle = title;
        return NextFolder;
    }
}

public sealed class FakeFolderPresenter : IFolderPresenter
{
    public List<string> Calls { get; } = [];

    public Func<string, CancellationToken, Task<LaunchResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(LaunchResult.Opened());

    public async Task<LaunchResult> ShowInExplorerAsync(string path, CancellationToken cancellationToken)
    {
        Calls.Add(path);
        return await Handler(path, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class FakeFileHashProvider : IFileHashProvider
{
    private int _activeCalls;
    private int _maximumConcurrentCalls;
    private int _callCount;

    public Func<Stream, CancellationToken, Task<byte[]>>? Handler { get; set; }

    public int CallCount => Volatile.Read(ref _callCount);

    public int ActiveCalls => Volatile.Read(ref _activeCalls);

    public int MaximumConcurrentCalls => Volatile.Read(ref _maximumConcurrentCalls);

    public async ValueTask<byte[]> ComputeHashAsync(Stream content, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _callCount);
        var active = Interlocked.Increment(ref _activeCalls);
        var currentMax = Volatile.Read(ref _maximumConcurrentCalls);
        while (active > currentMax)
        {
            var observed = Interlocked.CompareExchange(ref _maximumConcurrentCalls, active, currentMax);
            if (observed == currentMax)
            {
                break;
            }

            currentMax = observed;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Handler is not null)
            {
                return await Handler(content, cancellationToken).ConfigureAwait(false);
            }

            return await SHA256.HashDataAsync(content, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeCalls);
        }
    }
}

public sealed class CollectingProgress<T> : IProgress<T>
{
    private readonly List<T> _values = [];

    public IReadOnlyList<T> Values
    {
        get
        {
            lock (_values)
            {
                return _values.ToArray();
            }
        }
    }

    public void Report(T value)
    {
        lock (_values)
        {
            _values.Add(value);
        }
    }
}
