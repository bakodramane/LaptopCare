namespace LaptopCare.Core.Actions;

/// <summary>
/// Fixed set of launch destinations. Nothing outside this enum can be launched.
/// </summary>
public enum LaunchTarget
{
    StorageSenseSettings,
    StoragePoliciesSettings,
    AppsFeaturesSettings,
    StartupAppsSettings,
    DiskCleanup,
    RecycleBin,
    TaskManager,
}

public enum DestinationKind
{
    WindowsSettings,
    TrustedTool,
    ShellFolder,
}
