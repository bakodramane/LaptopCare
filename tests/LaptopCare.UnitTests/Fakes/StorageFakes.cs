using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.UnitTests.Fakes;

/// <summary>
/// In-memory file system for portable scanner tests. Paths are Windows paths.
/// </summary>
public sealed class FakeStorageFileSystem : IStorageFileSystem
{
    private int _activeOperations;
    private int _maximumConcurrentOperations;
    private int _enumerateCallCount;
    private int _metadataReadCount;
    private int _inspectRootCallCount;

    public StorageRootProbe RootProbe { get; set; } =
        new(true, true, StorageLocationKind.FixedDrive, false, false, false);

    public Func<string, CancellationToken, StorageRootProbe>? InspectRootHandler { get; set; }

    public Func<string, CancellationToken, IEnumerable<StorageEntry>>? EnumerateHandler { get; set; }

    public Func<StorageEntry, CancellationToken, StorageFileMetadata>? MetadataHandler { get; set; }

    public Dictionary<string, List<StorageEntry>> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, StorageFileMetadata> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> DirectoryErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Exception> FileErrors { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ProtectedRoots { get; } = [];

    public int EnumerateCallCount => Volatile.Read(ref _enumerateCallCount);

    public int MetadataReadCount => Volatile.Read(ref _metadataReadCount);

    public int InspectRootCallCount => Volatile.Read(ref _inspectRootCallCount);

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
