using System.Collections.Frozen;

namespace LaptopCare.Core.Actions;

/// <summary>
/// The only mapping from actions to launch targets.
/// </summary>
public static class ActionCatalog
{
    private static readonly MaintenanceAction[] ActionList =
    [
        new(MaintenanceActionId.ReviewTemporaryFiles, MaintenanceCategory.Storage,
            LaunchTarget.StorageSenseSettings, DestinationKind.WindowsSettings),
        new(MaintenanceActionId.ScheduleCleanup, MaintenanceCategory.Storage,
            LaunchTarget.StoragePoliciesSettings, DestinationKind.WindowsSettings),
        new(MaintenanceActionId.ReviewObsoleteWindowsUpdates, MaintenanceCategory.Storage,
            LaunchTarget.DiskCleanup, DestinationKind.TrustedTool),
        new(MaintenanceActionId.ReviewDeletedItems, MaintenanceCategory.Storage,
            LaunchTarget.RecycleBin, DestinationKind.ShellFolder),
        new(MaintenanceActionId.OpenInstalledApps, MaintenanceCategory.AppsAndMemory,
            LaunchTarget.AppsFeaturesSettings, DestinationKind.WindowsSettings),
        new(MaintenanceActionId.OpenStartupApps, MaintenanceCategory.AppsAndMemory,
            LaunchTarget.StartupAppsSettings, DestinationKind.WindowsSettings),
        new(MaintenanceActionId.OpenTaskManager, MaintenanceCategory.AppsAndMemory,
            LaunchTarget.TaskManager, DestinationKind.TrustedTool),
    ];

    private static readonly FrozenDictionary<MaintenanceActionId, MaintenanceAction> ById =
        ActionList.ToFrozenDictionary(action => action.Id);

    public static IReadOnlyList<MaintenanceAction> All => ActionList;

    public static IReadOnlyList<MaintenanceAction> ForCategory(MaintenanceCategory category) =>
        ActionList.Where(action => action.Category == category).ToArray();

    public static bool TryGet(MaintenanceActionId id, out MaintenanceAction action) =>
        ById.TryGetValue(id, out action!);
}

/// <summary>
/// Launch safety checks. Undefined enum values, targets outside the fixed set and
/// actions not present in the catalog are rejected before any process call.
/// </summary>
public static class LaunchPolicy
{
    public static bool TryResolveAction(MaintenanceActionId id, out MaintenanceAction action)
    {
        if (!Enum.IsDefined(id) || !ActionCatalog.TryGet(id, out action))
        {
            action = null!;
            return false;
        }

        return IsDefinedTarget(action.Target);
    }

    public static bool IsDefinedTarget(LaunchTarget target) =>
        Enum.IsDefined(target) && ActionCatalog.All.Any(action => action.Target == target);
}
