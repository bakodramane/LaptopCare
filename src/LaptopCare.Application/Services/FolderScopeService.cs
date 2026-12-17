using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Services;

/// <summary>
/// Validates the selected folder and exclusions before any scan is allowed.
/// </summary>
public sealed class FolderScopeService
{
    private readonly IStorageFileSystem _fileSystem;

    public FolderScopeService(IStorageFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public Task<FolderScopeValidation> ValidateAsync(
        string? rawPath,
        IReadOnlyList<string>? exclusionLines,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!WindowsPath.TryNormalizeLocalPath(rawPath, out var normalized, out var pathReason))
            {
                return FolderScopeValidation.Invalid(string.Empty, pathReason);
            }

            StorageRootProbe probe;
            try
            {
                probe = _fileSystem.InspectRoot(normalized, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.Inaccessible);
            }
            catch (IOException)
            {
                return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.Inaccessible);
            }

            return FolderScopePolicy.ValidateWithExclusions(normalized, probe, exclusionLines);
        }, cancellationToken);
    }
}
