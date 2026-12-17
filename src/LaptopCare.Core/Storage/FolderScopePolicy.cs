namespace LaptopCare.Core.Storage;

/// <summary>
/// Read-only scope rules for folder analysis. A scope must be an explicit local
/// drive folder, not a network/device path, a protected system location, a reparse
/// point or an offline/cloud placeholder.
/// </summary>
public static class FolderScopePolicy
{
    public static FolderScopeValidation Validate(string? rawPath, StorageRootProbe probe)
    {
        if (!WindowsPath.TryNormalizeLocalPath(rawPath, out var normalized, out var pathReason))
        {
            return FolderScopeValidation.Invalid(string.Empty, pathReason);
        }

        if (probe.LocationKind is StorageLocationKind.Network or StorageLocationKind.Missing &&
            !probe.Exists)
        {
            return FolderScopeValidation.Invalid(
                normalized,
                probe.LocationKind == StorageLocationKind.Network
                    ? FolderScopeRejectionReason.NetworkOrDevicePath
                    : FolderScopeRejectionReason.NotFound);
        }

        if (probe.LocationKind == StorageLocationKind.Network)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.NetworkOrDevicePath);
        }

        if (probe.LocationKind != StorageLocationKind.FixedDrive)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.NotFixedDrive);
        }

        if (!probe.IsTraversalVerified)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.TraversalNotVerified);
        }

        if (!probe.Exists)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.NotFound);
        }

        if (!probe.IsDirectory)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.NotDirectory);
        }

        if (probe.IsProtectedLocation)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.ProtectedLocation);
        }

        if (probe.IsReparsePoint)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.ReparsePoint);
        }

        if (probe.IsOfflinePlaceholder)
        {
            return FolderScopeValidation.Invalid(normalized, FolderScopeRejectionReason.OfflinePlaceholder);
        }

        return new FolderScopeValidation(
            true,
            normalized,
            FolderScopeRejectionReason.None,
            StorageExclusionSet.Empty,
            null);
    }

    public static FolderScopeValidation ValidateWithExclusions(
        string? rawPath,
        StorageRootProbe probe,
        IReadOnlyList<string>? exclusionLines)
    {
        var rootValidation = Validate(rawPath, probe);
        if (!rootValidation.IsValid)
        {
            return rootValidation;
        }

        if (!StorageExclusionSet.TryCreate(rootValidation.NormalizedPath, exclusionLines, out var exclusions, out var invalid))
        {
            return FolderScopeValidation.Invalid(
                rootValidation.NormalizedPath,
                FolderScopeRejectionReason.InvalidExclusion,
                invalidExclusion: invalid);
        }

        return new FolderScopeValidation(
            true,
            rootValidation.NormalizedPath,
            FolderScopeRejectionReason.None,
            exclusions,
            null);
    }
}
