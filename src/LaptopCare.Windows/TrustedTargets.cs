using LaptopCare.Core.Actions;

namespace LaptopCare.Windows;

/// <summary>
/// Fixed mapping from allowed launch targets to documented Windows destinations.
/// All values are constants; nothing here reads user input, settings or metadata.
/// </summary>
public static class TrustedTargets
{
    public const string RecycleBinShellArgument = "shell:RecycleBinFolder";

    public static string? SettingsUri(LaunchTarget target) => target switch
    {
        LaunchTarget.StorageSenseSettings => "ms-settings:storagesense",
        LaunchTarget.StoragePoliciesSettings => "ms-settings:storagepolicies",
        LaunchTarget.AppsFeaturesSettings => "ms-settings:appsfeatures",
        LaunchTarget.StartupAppsSettings => "ms-settings:startupapps",
        _ => null,
    };

    public static string? ExecutableFileName(LaunchTarget target) => target switch
    {
        LaunchTarget.DiskCleanup => "cleanmgr.exe",
        LaunchTarget.TaskManager => "Taskmgr.exe",
        _ => null,
    };

    /// <summary>
    /// Resolves a trusted Windows tool only from the Windows system directory.
    /// Returns null when the file is missing or the directory is not valid.
    /// </summary>
    public static string? ResolveSystemExecutable(LaunchTarget target)
    {
        var fileName = ExecutableFileName(target);
        if (fileName is null)
        {
            return null;
        }

        var systemDirectory = Environment.SystemDirectory;
        if (string.IsNullOrWhiteSpace(systemDirectory) || !Path.IsPathFullyQualified(systemDirectory))
        {
            return null;
        }

        var candidate = Path.Combine(systemDirectory, fileName);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// Resolves explorer.exe from the Windows folder for opening the Recycle Bin.
    /// </summary>
    public static string? ResolveExplorerExecutable()
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windowsDirectory) || !Path.IsPathFullyQualified(windowsDirectory))
        {
            return null;
        }

        var candidate = Path.Combine(windowsDirectory, "explorer.exe");
        return File.Exists(candidate) ? candidate : null;
    }
}
