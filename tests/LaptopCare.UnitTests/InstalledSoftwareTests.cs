using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Software;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class InstalledSoftwareTests
{
    [Fact]
    public async Task Inventory_NormalizesMetadataAndLabelsMissingValues()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    Record("AppA", "  App A  ", " 1.0 ", " Contoso ", "20240229", 2048),
                    Record("AppB", "App B", null, "   ", "2024-01-01", 0),
                    Record("AppC", "App C", "", null, "20241301", long.MaxValue),
                    Record("AppD", "App D", null, "Pub", null, null),
                ],
                []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        Assert.Equal(4, result.Applications.Count);
        var appA = Assert.Single(result.Applications, app => app.Name == "App A");
        Assert.Equal("1.0", appA.Version);
        Assert.Equal("Contoso", appA.Publisher);
        Assert.Equal(new DateOnly(2024, 2, 29), appA.InstallDate);
        Assert.Equal(2048L * 1024, appA.EstimatedSizeBytes);
        Assert.Equal(InstalledSoftwareScope.AllUsers, appA.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry64, appA.View);

        var appB = Assert.Single(result.Applications, app => app.Name == "App B");
        Assert.Null(appB.Version);
        Assert.Null(appB.Publisher);
        Assert.Null(appB.InstallDate);
        Assert.Null(appB.EstimatedSizeBytes);

        var appC = Assert.Single(result.Applications, app => app.Name == "App C");
        Assert.Null(appC.Version);
        Assert.Null(appC.Publisher);
        Assert.Null(appC.InstallDate);
        Assert.Null(appC.EstimatedSizeBytes);

        var appD = Assert.Single(result.Applications, app => app.Name == "App D");
        Assert.Null(appD.InstallDate);
        Assert.Null(appD.EstimatedSizeBytes);

        Assert.Equal(3, result.MissingInstallDateCount);
        Assert.Equal(3, result.MissingEstimatedSizeCount);
        Assert.Equal(0, result.SkippedTotalCount);
    }

    [Fact]
    public async Task Inventory_IncludesPerUserPerMachineAndBothRegistryViews()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    Record("Machine64", "Shared Name", scope: InstalledSoftwareScope.AllUsers, view: InstalledSoftwareRegistryView.Registry64),
                    Record("Machine32", "Shared Name", scope: InstalledSoftwareScope.AllUsers, view: InstalledSoftwareRegistryView.Registry32),
                    Record("User64", "Shared Name", scope: InstalledSoftwareScope.CurrentUser, view: InstalledSoftwareRegistryView.Registry64),
                    Record("User32", "Shared Name", scope: InstalledSoftwareScope.CurrentUser, view: InstalledSoftwareRegistryView.Registry32),
                ],
                []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        Assert.Equal(4, result.Applications.Count);
        Assert.All(result.Applications, app => Assert.Equal("Shared Name", app.Name));
        Assert.Contains(result.Applications, app => app.Scope == InstalledSoftwareScope.AllUsers && app.View == InstalledSoftwareRegistryView.Registry64);
        Assert.Contains(result.Applications, app => app.Scope == InstalledSoftwareScope.AllUsers && app.View == InstalledSoftwareRegistryView.Registry32);
        Assert.Contains(result.Applications, app => app.Scope == InstalledSoftwareScope.CurrentUser && app.View == InstalledSoftwareRegistryView.Registry64);
        Assert.Contains(result.Applications, app => app.Scope == InstalledSoftwareScope.CurrentUser && app.View == InstalledSoftwareRegistryView.Registry32);
        Assert.Equal(0, result.DuplicateViewAliasCount);
    }

    [Fact]
    public async Task Inventory_MergesOnlyIdenticalViewAliasesAndKeepsScopeAndVersionDistinct()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    Record("SharedKey", "Shared App", "1.0", "Pub", "20240101", 100, view: InstalledSoftwareRegistryView.Registry32),
                    Record("SharedKey", "Shared App", "1.0", "Pub", "20240101", 100, view: InstalledSoftwareRegistryView.Registry64),
                    Record("SharedKey", "Shared App", "1.0", "Pub", "20240101", 100, scope: InstalledSoftwareScope.CurrentUser, view: InstalledSoftwareRegistryView.Registry64),
                    Record("SharedKey", "Shared App", "2.0", "Pub", "20240101", 100, view: InstalledSoftwareRegistryView.Registry64),
                ],
                []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        Assert.Equal(1, result.DuplicateViewAliasCount);
        Assert.Equal(3, result.Applications.Count);
        Assert.Single(
            result.Applications,
            app => app.Scope == InstalledSoftwareScope.AllUsers &&
                   app.View == InstalledSoftwareRegistryView.Registry64 &&
                   app.Version == "1.0");
        Assert.DoesNotContain(
            result.Applications,
            app => app.Scope == InstalledSoftwareScope.AllUsers &&
                   app.View == InstalledSoftwareRegistryView.Registry32 &&
                   app.Version == "1.0");
        Assert.Contains(
            result.Applications,
            app => app.Scope == InstalledSoftwareScope.CurrentUser && app.Version == "1.0");
        Assert.Contains(result.Applications, app => app.Scope == InstalledSoftwareScope.AllUsers && app.Version == "2.0");
    }

    [Fact]
    public async Task Inventory_SkipsUnnamedSystemComponentsAndUpdatesWithoutMakingResultPartial()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    Record("NoName", null),
                    Record("BlankName", "   "),
                    Record("Component", "System Component", systemComponent: true),
                    Record("ChildUpdate", "Child Update", parentKeyName: "Parent"),
                    Record("SecurityUpdate", "Security Update", releaseType: "Security Update"),
                    Record("Hotfix", "Hotfix", releaseType: "hotfix"),
                    Record("UpdateUpper", "Update", releaseType: " UPDATE "),
                    Record("RealApp", "Real App", releaseType: "Application"),
                ],
                []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        var app = Assert.Single(result.Applications);
        Assert.Equal("Real App", app.Name);
        Assert.Equal(7, result.SkippedTotalCount);
        Assert.Equal(2, result.SkippedCounts[InstalledSoftwareSkipReason.Unnamed]);
        Assert.Equal(1, result.SkippedCounts[InstalledSoftwareSkipReason.SystemComponent]);
        Assert.Equal(4, result.SkippedCounts[InstalledSoftwareSkipReason.UpdateEntry]);
        Assert.Contains(result.SkippedItems, item => item.KeyName == "NoName" && item.Reason == InstalledSoftwareSkipReason.Unnamed);
        Assert.Contains(result.SkippedItems, item => item.KeyName == "SecurityUpdate" && item.Reason == InstalledSoftwareSkipReason.UpdateEntry);
    }

    [Fact]
    public async Task Inventory_IsolatesReaderIssuesAndReportsPartial()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [Record("Good", "Good App")],
                [
                    new InstalledSoftwareIssue(
                        InstalledSoftwareScope.AllUsers,
                        InstalledSoftwareRegistryView.Registry64,
                        null,
                        InstalledSoftwareSkipReason.AccessDenied),
                    new InstalledSoftwareIssue(
                        InstalledSoftwareScope.CurrentUser,
                        InstalledSoftwareRegistryView.Registry32,
                        "BrokenKey",
                        InstalledSoftwareSkipReason.ReadFailed),
                ]),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Partial, result.Outcome);
        Assert.Equal("Good App", Assert.Single(result.Applications).Name);
        Assert.Equal(2, result.SkippedTotalCount);
        Assert.Equal(1, result.SkippedCounts[InstalledSoftwareSkipReason.AccessDenied]);
        Assert.Equal(1, result.SkippedCounts[InstalledSoftwareSkipReason.ReadFailed]);
        Assert.Contains(result.SkippedItems, item => item.KeyName is null && item.Reason == InstalledSoftwareSkipReason.AccessDenied);
        Assert.Contains(result.SkippedItems, item => item.KeyName == "BrokenKey" && item.Reason == InstalledSoftwareSkipReason.ReadFailed);
    }

    [Fact]
    public async Task Inventory_SortsByNameVersionPublisherScopeAndView()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    Record("Z", "zeta", "1.0"),
                    Record("A2", "alpha", "2.0", view: InstalledSoftwareRegistryView.Registry32),
                    Record("A1", "Alpha", "1.0", view: InstalledSoftwareRegistryView.Registry64),
                    Record("B", "beta", "1.0", scope: InstalledSoftwareScope.CurrentUser),
                ],
                []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(["Alpha", "alpha", "beta", "zeta"], result.Applications.Select(app => app.Name).ToArray());
        Assert.Equal("1.0", result.Applications[0].Version);
        Assert.Equal("2.0", result.Applications[1].Version);
    }

    [Fact]
    public async Task Inventory_PreCancelledTokenDoesNotCallReader()
    {
        var reader = new FakeInstalledSoftwareReader();
        var service = new InstalledSoftwareService(reader, new FakeClock());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await service.GetInventoryAsync(cts.Token);

        Assert.Equal(InstalledSoftwareOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Applications);
        Assert.Equal(0, reader.CallCount);
        Assert.False(service.IsLoading);
    }

    [Fact]
    public async Task Inventory_CancellationDuringReadReturnsCancelledAndAllowsLaterRun()
    {
        var reader = new FakeInstalledSoftwareReader();
        using var entered = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();
        reader.Handler = token =>
        {
            entered.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return new InstalledSoftwareReadResult([], []);
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var task = service.GetInventoryAsync(cts.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(service.IsLoading);
        cts.Cancel();
        var result = await task;

        Assert.Equal(InstalledSoftwareOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Applications);
        Assert.False(service.IsLoading);

        reader.Handler = null;
        reader.Result = new InstalledSoftwareReadResult([Record("After", "After Cancel")], []);
        var later = await service.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(InstalledSoftwareOutcome.Complete, later.Outcome);
        Assert.Equal("After Cancel", Assert.Single(later.Applications).Name);
    }

    [Fact]
    public async Task Inventory_RejectsOverlappingRunsAndAllowsLaterRun()
    {
        var reader = new FakeInstalledSoftwareReader();
        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        reader.Handler = _ =>
        {
            entered.Set();
            gate.Wait(TimeSpan.FromSeconds(5));
            return new InstalledSoftwareReadResult([Record("First", "First App")], []);
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var first = service.GetInventoryAsync(CancellationToken.None);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(service.IsLoading);
        await Assert.ThrowsAsync<InstalledSoftwareInProgressException>(
            () => service.GetInventoryAsync(CancellationToken.None));

        gate.Set();
        var firstResult = await first;
        Assert.Equal(InstalledSoftwareOutcome.Complete, firstResult.Outcome);
        Assert.False(service.IsLoading);

        reader.Handler = null;
        reader.Result = new InstalledSoftwareReadResult([Record("Second", "Second App")], []);
        var second = await service.GetInventoryAsync(CancellationToken.None);
        Assert.Equal("Second App", Assert.Single(second.Applications).Name);
    }

    [Fact]
    public async Task Inventory_ReaderFailureReleasesGateForNextRun()
    {
        var reader = new FakeInstalledSoftwareReader
        {
            Handler = _ => throw new InvalidOperationException("simulated reader failure"),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetInventoryAsync(CancellationToken.None));
        Assert.False(service.IsLoading);

        reader.Handler = null;
        reader.Result = new InstalledSoftwareReadResult([Record("Recovered", "Recovered App")], []);
        var result = await service.GetInventoryAsync(CancellationToken.None);
        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        Assert.Equal("Recovered App", Assert.Single(result.Applications).Name);
    }

    [Fact]
    public async Task Inventory_CapsStoredSkippedItemsButKeepsCompleteCounts()
    {
        var records = Enumerable.Range(0, InstalledSoftwareService.MaximumStoredSkippedItems + 5)
            .Select(index => Record($"Unnamed{index}", null))
            .ToArray();
        var reader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(records, []),
        };
        var service = new InstalledSoftwareService(reader, new FakeClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Complete, result.Outcome);
        Assert.Empty(result.Applications);
        Assert.Equal(InstalledSoftwareService.MaximumStoredSkippedItems + 5, result.SkippedTotalCount);
        Assert.Equal(InstalledSoftwareService.MaximumStoredSkippedItems, result.SkippedItems.Count);
        Assert.True(result.SkippedListTruncated);
        Assert.Equal(
            InstalledSoftwareService.MaximumStoredSkippedItems + 5,
            result.SkippedCounts[InstalledSoftwareSkipReason.Unnamed]);
    }

    private static InstalledSoftwareRecord Record(
        string keyName,
        string? displayName,
        string? version = null,
        string? publisher = null,
        string? installDate = null,
        long? estimatedSizeKb = null,
        bool systemComponent = false,
        string? parentKeyName = null,
        string? releaseType = null,
        InstalledSoftwareScope scope = InstalledSoftwareScope.AllUsers,
        InstalledSoftwareRegistryView view = InstalledSoftwareRegistryView.Registry64) =>
        new(
            scope,
            view,
            keyName,
            displayName,
            version,
            publisher,
            installDate,
            estimatedSizeKb,
            systemComponent,
            parentKeyName,
            releaseType);
}
