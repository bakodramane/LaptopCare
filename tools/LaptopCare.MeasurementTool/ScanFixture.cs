namespace LaptopCare.MeasurementTool;

public interface IScanFixture : IDisposable
{
    string RootPath { get; }
    ScanFixtureInfo Info { get; }
    bool CleanupSucceeded { get; }
    string? CleanupFailureCode { get; }
}

public interface IScanFixtureFactory
{
    IScanFixture Create(ScanFixturePlan plan, string parentDirectory);
}

/// <summary>
/// Creates the synthetic fixture inside a uniquely named, harness-owned temporary directory
/// and removes only that directory. No fixture path is recorded in measurement reports.
/// </summary>
public sealed class PhysicalScanFixtureFactory : IScanFixtureFactory
{
    public const string DirectoryPrefix = "LaptopCareScanFixture-";
    private readonly object _cleanupGate = new();
    private string? _parentDirectory;
    private string? _ownedRoot;

    public IScanFixture Create(ScanFixturePlan plan, string parentDirectory)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (string.IsNullOrWhiteSpace(parentDirectory))
        {
            throw new ScanMeasurementFailureException(ScanMeasurementKinds.FailureKindFixtureCreationFailed);
        }

        var fullParent = Path.GetFullPath(parentDirectory);
        Directory.CreateDirectory(fullParent);
        var ownedRoot = Path.Combine(fullParent, DirectoryPrefix + Guid.NewGuid().ToString("N"));
        _parentDirectory = fullParent;
        _ownedRoot = Path.GetFullPath(ownedRoot);

        try
        {
            Directory.CreateDirectory(_ownedRoot);
            var buffer = new byte[ScanFixturePlan.MaximumFileBytes];
            var pattern = new byte[buffer.Length];
            for (var index = 0; index < pattern.Length; index++)
            {
                pattern[index] = (byte)((plan.Seed + index) & 0xFF);
            }

            foreach (var item in plan.Items)
            {
                var path = CombineOwnedRelativePath(_ownedRoot, item.RelativePath);
                if (item.IsDirectory)
                {
                    Directory.CreateDirectory(path);
                }
                else
                {
                    using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    var remaining = item.SizeBytes;
                    while (remaining > 0)
                    {
                        var chunk = (int)Math.Min(remaining, pattern.Length);
                        stream.Write(pattern, 0, chunk);
                        remaining -= chunk;
                    }
                }
            }

            return new PhysicalScanFixture(this, _ownedRoot, plan.Info);
        }
        catch
        {
            TryDeleteOwnedRoot();
            throw new ScanMeasurementFailureException(ScanMeasurementKinds.FailureKindFixtureCreationFailed);
        }
    }

    private static string CombineOwnedRelativePath(string root, string relativePath)
    {
        var normalized = relativePath.Replace('/', '\\');
        var segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 ||
            normalized.StartsWith('\\') ||
            normalized.Contains(':') ||
            segments.Any(static segment => segment is "." or ".."))
        {
            throw new ScanMeasurementFailureException(ScanMeasurementKinds.FailureKindFixtureCreationFailed);
        }

        var path = root;
        foreach (var segment in segments)
        {
            path = Path.Combine(path, segment);
        }

        var full = Path.GetFullPath(path);
        var rootWithSeparator = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ScanMeasurementFailureException(ScanMeasurementKinds.FailureKindFixtureCreationFailed);
        }

        return full;
    }

    private bool TryDeleteOwnedRoot()
    {
        lock (_cleanupGate)
        {
            if (_ownedRoot is null || _parentDirectory is null)
            {
                return true;
            }

            var fullRoot = Path.GetFullPath(_ownedRoot);
            var fullParent = Path.GetFullPath(_parentDirectory);
            var leaf = Path.GetFileName(fullRoot);
            var expectedParentWithSeparator = fullParent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!fullRoot.StartsWith(expectedParentWithSeparator, StringComparison.OrdinalIgnoreCase) ||
                !leaf.StartsWith(DirectoryPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                if (Directory.Exists(fullRoot))
                {
                    Directory.Delete(fullRoot, recursive: true);
                }

                return !Directory.Exists(fullRoot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return false;
            }
        }
    }

    private sealed class PhysicalScanFixture : IScanFixture
    {
        private readonly PhysicalScanFixtureFactory _owner;
        private bool _disposed;

        public PhysicalScanFixture(PhysicalScanFixtureFactory owner, string rootPath, ScanFixtureInfo info)
        {
            _owner = owner;
            RootPath = rootPath;
            Info = info;
        }

        public string RootPath { get; }

        public ScanFixtureInfo Info { get; }

        public bool CleanupSucceeded { get; private set; }

        public string? CleanupFailureCode { get; private set; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CleanupSucceeded = _owner.TryDeleteOwnedRoot();
            CleanupFailureCode = CleanupSucceeded ? null : ScanMeasurementKinds.FailureKindFixtureCleanupFailed;
        }
    }
}
