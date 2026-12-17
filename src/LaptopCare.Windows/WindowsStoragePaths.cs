using LaptopCare.Core.Storage;

namespace LaptopCare.Windows;

internal static class WindowsStoragePaths
{
    private static readonly Lazy<string[]> ProtectedRoots = new(
        ComputeProtectedRoots,
        LazyThreadSafetyMode.ExecutionAndPublication);

    public static bool IsProtectedLocation(string normalizedPath)
    {
        if (!WindowsPath.TryNormalizeLocalPath(normalizedPath, out var path))
        {
            return true;
        }

        foreach (var protectedRoot in ProtectedRoots.Value)
        {
            if (WindowsPath.IsUnderOrEqual(path, protectedRoot))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsFixedDrivePath(string normalizedPath)
    {
        try
        {
            var driveRoot = WindowsPath.GetDriveRoot(normalizedPath);
            return new DriveInfo(driveRoot).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string[] ComputeProtectedRoots()
    {
        var roots = new List<string>();
        AddEnvironmentRoot(roots, Environment.SpecialFolder.Windows);
        AddEnvironmentRoot(roots, Environment.SpecialFolder.ProgramFiles);
        AddEnvironmentRoot(roots, Environment.SpecialFolder.ProgramFilesX86);
        AddEnvironmentRoot(roots, Environment.SpecialFolder.CommonApplicationData);

        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            drives = [];
        }

        var protectedNames = new[]
        {
            "$Recycle.Bin",
            "System Volume Information",
            "Recovery",
            "PerfLogs",
            "Boot",
            "Config.Msi",
            "$WinREAgent",
            "Windows.old",
            "$WINDOWS.~BT",
            "$WINDOWS.~WS",
        };

        foreach (var drive in drives)
        {
            if (drive.DriveType != DriveType.Fixed ||
                !WindowsPath.TryNormalizeLocalPath(drive.Name, out var driveRoot))
            {
                continue;
            }

            foreach (var name in protectedNames)
            {
                roots.Add(WindowsPath.Combine(driveRoot, name));
            }
        }

        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AddEnvironmentRoot(List<string> roots, Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);
        if (WindowsPath.TryNormalizeLocalPath(path, out var normalized) && !WindowsPath.IsDriveRoot(normalized))
        {
            roots.Add(normalized);
        }
    }
}
