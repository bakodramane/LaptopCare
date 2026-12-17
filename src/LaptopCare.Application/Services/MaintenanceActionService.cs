using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Application.Services;

/// <summary>
/// Validates the action against the fixed catalog, hands the fixed target to the
/// platform launcher and records the handoff outcome. Never claims cleanup success.
/// </summary>
public sealed class MaintenanceActionService
{
    private readonly IPlatformLauncher _launcher;
    private readonly IActivityStore _activityStore;
    private readonly IClock _clock;

    public MaintenanceActionService(IPlatformLauncher launcher, IActivityStore activityStore, IClock clock)
    {
        _launcher = launcher;
        _activityStore = activityStore;
        _clock = clock;
    }

    public async Task<ActionInvocationResult> InvokeAsync(
        MaintenanceActionId actionId,
        CancellationToken cancellationToken = default)
    {
        if (!LaunchPolicy.TryResolveAction(actionId, out var action))
        {
            // Rejected before any launcher call; unsupported input is never recorded as an action.
            return new ActionInvocationResult(
                actionId,
                LaunchResult.Blocked(ErrorCategory.InvalidRequest),
                ActivityOutcome.Blocked,
                HistorySaved: false);
        }

        LaunchResult launch;
        if (cancellationToken.IsCancellationRequested)
        {
            launch = LaunchResult.Failed(ErrorCategory.Cancelled);
        }
        else
        {
            try
            {
                launch = await _launcher.LaunchAsync(action.Target, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                launch = LaunchResult.Failed(ErrorCategory.Cancelled);
            }
            catch (Exception)
            {
                launch = LaunchResult.Failed(ErrorCategory.LaunchFailed);
            }
        }

        var outcome = MapOutcome(launch, action.Kind);
        var record = new ActivityRecord(
            Guid.NewGuid(),
            _clock.UtcNow,
            action.Id,
            outcome,
            launch.ErrorCategory);

        var saved = false;
        try
        {
            await _activityStore.AppendAsync(record, cancellationToken).ConfigureAwait(false);
            saved = true;
        }
        catch (Exception)
        {
            // History is best effort; a failed write must not turn a launch into a failure.
            saved = false;
        }

        return new ActionInvocationResult(action.Id, launch, outcome, saved);
    }

    internal static ActivityOutcome MapOutcome(LaunchResult launch, DestinationKind kind) =>
        launch.Status switch
        {
            LaunchStatus.Opened => kind switch
            {
                DestinationKind.WindowsSettings => ActivityOutcome.OpenedSettings,
                DestinationKind.TrustedTool => ActivityOutcome.OpenedTool,
                DestinationKind.ShellFolder => ActivityOutcome.OpenedFolder,
                _ => ActivityOutcome.Failed,
            },
            LaunchStatus.Unavailable => ActivityOutcome.Unavailable,
            LaunchStatus.Blocked => ActivityOutcome.Blocked,
            _ => ActivityOutcome.Failed,
        };
}
