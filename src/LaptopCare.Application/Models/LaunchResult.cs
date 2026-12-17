using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Application.Models;

public enum LaunchStatus
{
    Opened,
    Unavailable,
    Failed,
    Blocked,
}

public sealed record LaunchResult(LaunchStatus Status, ErrorCategory ErrorCategory)
{
    public static LaunchResult Opened() => new(LaunchStatus.Opened, ErrorCategory.None);

    public static LaunchResult Unavailable(ErrorCategory category = ErrorCategory.Unavailable) =>
        new(LaunchStatus.Unavailable, category);

    public static LaunchResult Failed(ErrorCategory category = ErrorCategory.LaunchFailed) =>
        new(LaunchStatus.Failed, category);

    public static LaunchResult Blocked(ErrorCategory category = ErrorCategory.Blocked) =>
        new(LaunchStatus.Blocked, category);
}

/// <summary>
/// Result of a user-invoked maintenance action. The outcome describes the handoff
/// only; it never claims that a cleanup was verified.
/// </summary>
public sealed record ActionInvocationResult(
    MaintenanceActionId ActionId,
    LaunchResult Launch,
    ActivityOutcome Outcome,
    bool HistorySaved);
