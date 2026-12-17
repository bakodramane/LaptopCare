namespace LaptopCare.Core.Storage;

/// <summary>
/// User-selected exclusions. A bare name matches a file or folder name anywhere in
/// the scope. A path with a separator matches that relative path (or an absolute
/// local path inside the scope) and its descendants.
/// </summary>
public sealed class StorageExclusionSet
{
    private readonly HashSet<string> _names;
    private readonly IReadOnlyList<string> _paths;
    private readonly IReadOnlyList<string> _displayEntries;

    private StorageExclusionSet(HashSet<string> names, IReadOnlyList<string> paths, IReadOnlyList<string> displayEntries)
    {
        _names = names;
        _paths = paths;
        _displayEntries = displayEntries;
    }

    public static StorageExclusionSet Empty { get; } =
        new(new HashSet<string>(StringComparer.OrdinalIgnoreCase), [], []);

    public IReadOnlyList<string> Entries => _displayEntries;

    public bool IsExcluded(string fullPath, string name)
    {
        if (_names.Count == 0 && _paths.Count == 0)
        {
            return false;
        }

        if (_names.Contains(name))
        {
            return true;
        }

        foreach (var path in _paths)
        {
            if (WindowsPath.IsUnderOrEqual(fullPath, path))
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryCreate(
        string normalizedRoot,
        IReadOnlyList<string>? lines,
        out StorageExclusionSet set,
        out string? invalidEntry)
    {
        set = Empty;
        invalidEntry = null;

        if (lines is null || lines.Count == 0)
        {
            return true;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        var display = new List<string>();

        foreach (var rawLine in lines)
        {
            foreach (var part in rawLine.Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var entry = part.Trim();
                if (entry.Length == 0)
                {
                    continue;
                }

                if (entry.Any(char.IsControl))
                {
                    invalidEntry = entry;
                    return false;
                }

                var slashed = entry.Replace('/', '\\');
                if (slashed.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    invalidEntry = entry;
                    return false;
                }

                var hasSeparator = slashed.Contains('\\');
                if (!hasSeparator && slashed.IndexOfAny(['<', '>', '"', '|', '?', ':']) < 0 && slashed != "." && slashed != "..")
                {
                    if (names.Add(slashed))
                    {
                        display.Add(slashed);
                    }

                    continue;
                }

                if (char.IsAsciiLetter(slashed[0]) && slashed.Length >= 2 && slashed[1] == ':')
                {
                    if (!WindowsPath.TryNormalizeLocalPath(slashed, out var absolute) ||
                        !WindowsPath.IsUnderOrEqual(absolute, normalizedRoot) ||
                        WindowsPath.IsSamePath(absolute, normalizedRoot))
                    {
                        invalidEntry = entry;
                        return false;
                    }

                    if (!paths.Any(path => WindowsPath.IsSamePath(path, absolute)))
                    {
                        paths.Add(absolute);
                        display.Add(WindowsPath.GetRelativePath(normalizedRoot, absolute));
                    }

                    continue;
                }

                var segments = slashed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 0 || segments.Any(segment => segment is "." or ".." || segment.IndexOfAny(['<', '>', '"', '|', '?', ':']) >= 0))
                {
                    invalidEntry = entry;
                    return false;
                }

                var relative = string.Join('\\', segments);
                var absolutePath = WindowsPath.Combine(normalizedRoot, relative);
                if (!paths.Any(path => WindowsPath.IsSamePath(path, absolutePath)))
                {
                    paths.Add(absolutePath);
                    display.Add(relative);
                }
            }
        }

        set = new StorageExclusionSet(names, paths, display);
        return true;
    }
}
