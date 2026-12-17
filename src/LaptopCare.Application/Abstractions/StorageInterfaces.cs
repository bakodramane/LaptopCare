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
