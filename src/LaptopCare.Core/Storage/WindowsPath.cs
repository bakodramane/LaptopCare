namespace LaptopCare.Core.Storage;

/// <summary>
/// Portable Windows path rules. Paths are handled as Windows drive paths even when
/// tests run on Linux, so no host <see cref="System.IO.Path"/> semantics are used.
/// </summary>
public static class WindowsPath
{
    private const string InvalidCharacters = "<>\"|?*";

    public static bool TryNormalizeLocalPath(string? input, out string normalized)
    {
        return TryNormalizeLocalPath(input, out normalized, out _);
    }

    public static bool TryNormalizeLocalPath(
        string? input,
        out string normalized,
        out FolderScopeRejectionReason reason)
    {
        normalized = string.Empty;
        reason = FolderScopeRejectionReason.None;

        if (string.IsNullOrWhiteSpace(input))
        {
            reason = FolderScopeRejectionReason.EmptyPath;
            return false;
        }

        var text = input.Trim().Trim('"');
        if (text.Length == 0)
        {
            reason = FolderScopeRejectionReason.EmptyPath;
            return false;
        }

        if (text.Any(char.IsControl))
        {
            reason = FolderScopeRejectionReason.InvalidPath;
            return false;
        }

        text = text.Replace('/', '\\');

        if (text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            reason = FolderScopeRejectionReason.NetworkOrDevicePath;
            return false;
        }

        if (text.Length < 3 || !char.IsAsciiLetter(text[0]) || text[1] != ':' || text[2] != '\\')
        {
            if (text.StartsWith(@"\\", StringComparison.Ordinal) ||
                text.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                text.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                reason = FolderScopeRejectionReason.NetworkOrDevicePath;
            }
            else
            {
                reason = FolderScopeRejectionReason.RelativePath;
            }

            return false;
        }

        var drive = char.ToUpperInvariant(text[0]);
        var segments = new List<string>();
        foreach (var rawSegment in text[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawSegment == ".")
            {
                continue;
            }

            if (rawSegment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }

                continue;
            }

            if (rawSegment.IndexOf(':') >= 0 || rawSegment.IndexOfAny(InvalidCharacters.ToCharArray()) >= 0)
            {
                reason = FolderScopeRejectionReason.InvalidPath;
                return false;
            }

            segments.Add(rawSegment);
        }

        normalized = segments.Count == 0
            ? $"{drive}:\\"
            : $"{drive}:\\{string.Join('\\', segments)}";
        return true;
    }

    public static bool IsDriveRoot(string normalizedPath) =>
        normalizedPath.Length == 3 && normalizedPath[1] == ':' && normalizedPath[2] == '\\';

    public static bool IsSamePath(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when <paramref name="path"/> equals <paramref name="scope"/> or is below it.
    /// Both paths must be normalized local Windows paths.
    /// </summary>
    public static bool IsUnderOrEqual(string path, string scope)
    {
        if (IsSamePath(path, scope))
        {
            return true;
        }

        if (IsDriveRoot(scope))
        {
            return path.Length > scope.Length &&
                char.IsAsciiLetter(path[0]) &&
                char.ToUpperInvariant(path[0]) == char.ToUpperInvariant(scope[0]) &&
                path[1] == ':' &&
                path[2] == '\\';
        }

        return path.Length > scope.Length &&
            path.StartsWith(scope, StringComparison.OrdinalIgnoreCase) &&
            path[scope.Length] == '\\';
    }

    public static string GetName(string normalizedPath)
    {
        if (IsDriveRoot(normalizedPath))
        {
            return normalizedPath;
        }

        var index = normalizedPath.LastIndexOf('\\');
        return index < 0 ? normalizedPath : normalizedPath[(index + 1)..];
    }

    public static string? GetParent(string normalizedPath)
    {
        if (IsDriveRoot(normalizedPath))
        {
            return null;
        }

        var index = normalizedPath.LastIndexOf('\\');
        if (index < 0)
        {
            return null;
        }

        if (index == 2)
        {
            return normalizedPath[..3];
        }

        return normalizedPath[..index];
    }

    public static string GetRelativePath(string root, string path)
    {
        if (IsSamePath(root, path))
        {
            return string.Empty;
        }

        if (!IsUnderOrEqual(path, root))
        {
            return path;
        }

        if (IsDriveRoot(root))
        {
            return path[3..];
        }

        return path[(root.Length + 1)..];
    }

    public static string Combine(string normalizedDirectory, string name)
    {
        return IsDriveRoot(normalizedDirectory)
            ? $"{normalizedDirectory}{name}"
            : $"{normalizedDirectory}\\{name}";
    }

    public static string GetExtension(string name)
    {
        var index = name.LastIndexOf('.');
        return index <= 0 || index == name.Length - 1 ? string.Empty : name[index..];
    }

    public static string GetDriveRoot(string normalizedPath)
    {
        return $"{char.ToUpperInvariant(normalizedPath[0])}:\\";
    }

    /// <summary>
    /// Extends a normalized drive path for Win32 calls that must support long paths.
    /// </summary>
    public static string ToExtendedPath(string normalizedPath)
    {
        return normalizedPath.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? normalizedPath
            : $@"\\?\{normalizedPath}";
    }

    public static string StripExtendedPrefix(string path)
    {
        return path.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? path[4..]
            : path;
    }
}
