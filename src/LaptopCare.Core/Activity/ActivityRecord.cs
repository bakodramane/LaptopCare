using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Core.Activity;

/// <summary>
/// Outcomes stay distinct: "opened" means a handoff was attempted or accepted by
/// Windows. It never means that cleanup happened or was verified.
/// </summary>
public enum ActivityOutcome
{
    OpenedSettings,
    OpenedTool,
    OpenedFolder,
    Failed,
    Unavailable,
    Blocked,
}

/// <summary>
/// One bounded, redacted history entry: when, which action, what outcome.
/// No paths, URIs, process names or command lines are stored.
/// </summary>
public sealed record ActivityRecord(
    Guid Id,
    DateTimeOffset TimestampUtc,
    MaintenanceActionId Action,
    ActivityOutcome Outcome,
    ErrorCategory ErrorCategory);
