namespace LaptopCare.Core.Actions;

public enum MaintenanceActionId
{
    ReviewTemporaryFiles,
    ScheduleCleanup,
    ReviewObsoleteWindowsUpdates,
    ReviewDeletedItems,
    OpenInstalledApps,
    OpenStartupApps,
    OpenTaskManager,
}

public enum MaintenanceCategory
{
    Storage,
    AppsAndMemory,
}

/// <summary>
/// One supported action and its fixed destination. No user-supplied path, URI,
/// executable name or argument is accepted anywhere in the launch path.
/// </summary>
public sealed record MaintenanceAction(
    MaintenanceActionId Id,
    MaintenanceCategory Category,
    LaunchTarget Target,
    DestinationKind Kind);
