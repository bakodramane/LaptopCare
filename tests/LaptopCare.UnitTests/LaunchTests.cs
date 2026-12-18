using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class LaunchTests
{
    [Fact]
    public void Catalog_MapsEveryActionExactlyOnceToAFixedTarget()
    {
        var actions = ActionCatalog.All;

        Assert.Equal(Enum.GetValues<MaintenanceActionId>().Length, actions.Count);
        Assert.Equal(actions.Count, actions.Select(action => action.Id).Distinct().Count());
        Assert.All(actions, action => Assert.True(LaunchPolicy.IsDefinedTarget(action.Target)));
        Assert.Equal(actions.Count, actions.Select(action => action.Target).Distinct().Count());
    }

    [Theory]
    [InlineData(MaintenanceActionId.ReviewTemporaryFiles, LaunchTarget.StorageSenseSettings, DestinationKind.WindowsSettings)]
    [InlineData(MaintenanceActionId.ScheduleCleanup, LaunchTarget.StoragePoliciesSettings, DestinationKind.WindowsSettings)]
    [InlineData(MaintenanceActionId.ReviewObsoleteWindowsUpdates, LaunchTarget.DiskCleanup, DestinationKind.TrustedTool)]
    [InlineData(MaintenanceActionId.ReviewDeletedItems, LaunchTarget.RecycleBin, DestinationKind.ShellFolder)]
    [InlineData(MaintenanceActionId.OpenInstalledApps, LaunchTarget.AppsFeaturesSettings, DestinationKind.WindowsSettings)]
    [InlineData(MaintenanceActionId.OpenStartupApps, LaunchTarget.StartupAppsSettings, DestinationKind.WindowsSettings)]
    [InlineData(MaintenanceActionId.OpenTaskManager, LaunchTarget.TaskManager, DestinationKind.TrustedTool)]
    public void Catalog_ActionMapsToExpectedDestination(
        MaintenanceActionId id,
        LaunchTarget expectedTarget,
        DestinationKind expectedKind)
    {
        Assert.True(LaunchPolicy.TryResolveAction(id, out var action));
        Assert.Equal(expectedTarget, action.Target);
        Assert.Equal(expectedKind, action.Kind);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(999)]
    [InlineData(int.MaxValue)]
    public void UnsupportedActionIds_AreRejected(int rawActionId)
    {
        var actionId = (MaintenanceActionId)rawActionId;

        Assert.False(LaunchPolicy.TryResolveAction(actionId, out _));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(1234)]
    public void UndefinedLaunchTargets_AreRejected(int rawTarget)
    {
        Assert.False(LaunchPolicy.IsDefinedTarget((LaunchTarget)rawTarget));
    }

    [Fact]
    public void InstalledAppsHandoff_IsRestrictedToTheFixedWindowsSettingsTarget()
    {
        Assert.True(LaunchPolicy.TryResolveAction(MaintenanceActionId.OpenInstalledApps, out var action));
        Assert.Equal(LaunchTarget.AppsFeaturesSettings, action.Target);
        Assert.Equal(DestinationKind.WindowsSettings, action.Kind);

        var targets = Enum.GetValues<LaunchTarget>();
        Assert.Equal(
            new[]
            {
                LaunchTarget.StorageSenseSettings,
                LaunchTarget.StoragePoliciesSettings,
                LaunchTarget.AppsFeaturesSettings,
                LaunchTarget.StartupAppsSettings,
                LaunchTarget.DiskCleanup,
                LaunchTarget.RecycleBin,
                LaunchTarget.TaskManager,
            },
            targets);
        Assert.DoesNotContain(targets, target => target.ToString().Contains("Uninstall", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Enum.GetNames<MaintenanceActionId>(), name => name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(LaunchStatus.Blocked, ErrorCategory.AccessDenied, ActivityOutcome.Blocked)]
    [InlineData(LaunchStatus.Blocked, ErrorCategory.InvalidRequest, ActivityOutcome.Blocked)]
    [InlineData(LaunchStatus.Unavailable, ErrorCategory.NotFound, ActivityOutcome.Unavailable)]
    [InlineData(LaunchStatus.Failed, ErrorCategory.LaunchFailed, ActivityOutcome.Failed)]
    [InlineData(LaunchStatus.Failed, ErrorCategory.Cancelled, ActivityOutcome.Failed)]
    public async Task InstalledAppsHandoff_ReportsStructuredFailureAndOnlyTheFixedTarget(
        LaunchStatus status,
        ErrorCategory category,
        ActivityOutcome expectedOutcome)
    {
        var launcher = new FakePlatformLauncher
        {
            Handler = (_, _) => Task.FromResult(new LaunchResult(status, category)),
        };
        var store = new InMemoryActivityStore();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.OpenInstalledApps);

        Assert.Equal(MaintenanceActionId.OpenInstalledApps, result.ActionId);
        Assert.Equal(status, result.Launch.Status);
        Assert.Equal(category, result.Launch.ErrorCategory);
        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Equal(new[] { LaunchTarget.AppsFeaturesSettings }, launcher.Calls);
        var record = Assert.Single(store.Records);
        Assert.Equal(MaintenanceActionId.OpenInstalledApps, record.Action);
        Assert.Equal(expectedOutcome, record.Outcome);
        Assert.Equal(category, record.ErrorCategory);
    }

    [Fact]
    public async Task InvokeAsync_EachActionUsesFixedTargetAndRecordsOpenedOutcome()
    {
        foreach (var action in ActionCatalog.All)
        {
            var launcher = new FakePlatformLauncher();
            var store = new InMemoryActivityStore();
            var clock = new FakeClock();
            var service = new MaintenanceActionService(launcher, store, clock);

            var result = await service.InvokeAsync(action.Id);

            Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
            Assert.Equal(new[] { action.Target }, launcher.Calls);
            Assert.True(result.HistorySaved);

            var record = Assert.Single(store.Records);
            Assert.Equal(action.Id, record.Action);
            Assert.Equal(clock.UtcNow, record.TimestampUtc);
            Assert.Equal(ErrorCategory.None, record.ErrorCategory);
            var expectedOutcome = action.Kind switch
            {
                DestinationKind.WindowsSettings => ActivityOutcome.OpenedSettings,
                DestinationKind.TrustedTool => ActivityOutcome.OpenedTool,
                DestinationKind.ShellFolder => ActivityOutcome.OpenedFolder,
                _ => throw new InvalidOperationException(),
            };
            Assert.Equal(expectedOutcome, record.Outcome);
            Assert.Equal(expectedOutcome, result.Outcome);
        }
    }

    [Theory]
    [InlineData(LaunchStatus.Failed, ErrorCategory.LaunchFailed, ActivityOutcome.Failed)]
    [InlineData(LaunchStatus.Unavailable, ErrorCategory.NotFound, ActivityOutcome.Unavailable)]
    [InlineData(LaunchStatus.Blocked, ErrorCategory.AccessDenied, ActivityOutcome.Blocked)]
    [InlineData(LaunchStatus.Blocked, ErrorCategory.InvalidRequest, ActivityOutcome.Blocked)]
    public async Task InvokeAsync_PreservesErrorCategoryAndRecordsAccurateOutcome(
        LaunchStatus status,
        ErrorCategory category,
        ActivityOutcome expectedOutcome)
    {
        var launcher = new FakePlatformLauncher
        {
            Handler = (_, _) => Task.FromResult(new LaunchResult(status, category)),
        };
        var store = new InMemoryActivityStore();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.OpenTaskManager);

        Assert.Equal(status, result.Launch.Status);
        Assert.Equal(category, result.Launch.ErrorCategory);
        Assert.Equal(expectedOutcome, result.Outcome);
        var record = Assert.Single(store.Records);
        Assert.Equal(expectedOutcome, record.Outcome);
        Assert.Equal(category, record.ErrorCategory);
    }

    [Fact]
    public async Task InvokeAsync_LauncherExceptionBecomesStructuredFailure()
    {
        var launcher = new FakePlatformLauncher
        {
            Handler = (_, _) => throw new InvalidOperationException("simulated"),
        };
        var store = new InMemoryActivityStore();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.ReviewDeletedItems);

        Assert.Equal(LaunchStatus.Failed, result.Launch.Status);
        Assert.Equal(ErrorCategory.LaunchFailed, result.Launch.ErrorCategory);
        Assert.Equal(ActivityOutcome.Failed, result.Outcome);
        Assert.Single(store.Records);
    }

    [Fact]
    public async Task InvokeAsync_InvalidActionNeverCallsLauncherOrHistory()
    {
        var launcher = new FakePlatformLauncher();
        var store = new InMemoryActivityStore();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync((MaintenanceActionId)999);

        Assert.Empty(launcher.Calls);
        Assert.Empty(store.Records);
        Assert.Equal(LaunchStatus.Blocked, result.Launch.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, result.Launch.ErrorCategory);
        Assert.Equal(ActivityOutcome.Blocked, result.Outcome);
        Assert.False(result.HistorySaved);
    }

    [Fact]
    public async Task InvokeAsync_CancelledTokenDoesNotCallLauncher()
    {
        var launcher = new FakePlatformLauncher();
        var store = new InMemoryActivityStore();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await service.InvokeAsync(MaintenanceActionId.OpenInstalledApps, cts.Token);

        Assert.Empty(launcher.Calls);
        Assert.Equal(LaunchStatus.Failed, result.Launch.Status);
        Assert.Equal(ErrorCategory.Cancelled, result.Launch.ErrorCategory);
        Assert.Equal(ActivityOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task InvokeAsync_HistoryWriteFailureDoesNotFailTheLaunch()
    {
        var launcher = new FakePlatformLauncher();
        var store = new InMemoryActivityStore
        {
            OnAppend = _ => throw new IOException("simulated disk error"),
        };
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.ReviewTemporaryFiles);

        Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
        Assert.Equal(ActivityOutcome.OpenedSettings, result.Outcome);
        Assert.False(result.HistorySaved);
        Assert.Equal(new[] { LaunchTarget.StorageSenseSettings }, launcher.Calls);
    }

    [Fact]
    public void ActivityOutcomes_AreDistinctAndNeverClaimCleanupWasVerified()
    {
        var catalog = new LaptopCare.Core.Localization.StringsCatalog(System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        var labels = Enum.GetValues<ActivityOutcome>().Select(catalog.OutcomeText).ToArray();

        Assert.Equal(labels.Length, labels.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(labels, label => label.Contains("verified", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(labels, label => label.Contains("cleaned", StringComparison.OrdinalIgnoreCase));
    }
}
