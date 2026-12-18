using LaptopCare.Application.Models;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Abstractions;

/// <summary>
/// Read-only file-system boundary for folder analysis. Implementations must read
/// attributes without following reparse points or hydrating offline placeholders.
/// </summary>
public interface IStorageFileSystem
{
    StorageRootProbe InspectRoot(string normalizedPath, CancellationToken cancellationToken);

    IEnumerable<StorageEntry> Enumerate(string normalizedDirectory, CancellationToken cancellationToken);

    StorageFileMetadata ReadFileMetadata(StorageEntry entry, CancellationToken cancellationToken);

    bool IsProtectedLocation(string normalizedPath);
}

/// <summary>
/// Read-only access to file contents for duplicate discovery. Implementations must
/// validate the opened handle before any bytes are read, must not follow reparse
/// points or hydrate offline placeholders, and must recheck the same handle after
/// reading.
/// </summary>
public interface IStorageContentReader
{
    IStorageContentStream OpenContent(ScannedFile expectedFile, string rootPath, CancellationToken cancellationToken);
}

public interface IStorageContentStream : IDisposable
{
    Stream Content { get; }

    /// <summary>Rechecks type, attributes, identity, size and last-write time on the same opened handle.</summary>
    void VerifyUnchanged();
}

/// <summary>
/// Incremental content hash provider. The built-in provider uses SHA-256 with a
/// bounded buffer; tests can substitute a deterministic collision provider.
/// </summary>
public interface IFileHashProvider
{
    ValueTask<byte[]> ComputeHashAsync(Stream content, CancellationToken cancellationToken);
}

/// <summary>
/// A content handle was rejected during validation: wrong type, unsafe attributes,
/// unsafe path traversal or a scope restriction. No bytes were read from it.
/// </summary>
public sealed class StorageFileContentRejectedException : IOException
{
    public StorageFileContentRejectedException(StorageSkipReason reason, string message)
        : base(message)
    {
        Reason = reason;
    }

    public StorageSkipReason Reason { get; }
}

/// <summary>
/// The file changed between enumeration and metadata reading.
/// </summary>
public sealed class StorageFileChangedException : IOException
{
    public StorageFileChangedException()
        : base("The file changed during scanning.")
    {
    }
}

/// <summary>
/// A queued directory could not be opened safely because its type, attributes
/// or resolved path changed after discovery.
/// </summary>
public sealed class StorageDirectoryRejectedException : IOException
{
    public StorageDirectoryRejectedException(
        StorageSkipReason skipReason,
        FolderScopeRejectionReason rootReason,
        string message)
        : base(message)
    {
        SkipReason = skipReason;
        RootReason = rootReason;
    }

    public StorageSkipReason SkipReason { get; }

    public FolderScopeRejectionReason RootReason { get; }
}

public interface IFolderPicker
{
    string? PickFolder(string title);
}

/// <summary>
/// Narrow shell boundary for showing one validated local file in Explorer.
/// </summary>
public interface IFolderPresenter
{
    Task<LaunchResult> ShowInExplorerAsync(string path, CancellationToken cancellationToken);
}
