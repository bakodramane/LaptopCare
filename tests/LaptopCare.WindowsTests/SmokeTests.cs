using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;
using LaptopCare.Desktop;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using LaptopCare.Windows;
using Xunit;

namespace LaptopCare.WindowsTests;

/// <summary>
/// Windows-only smoke tests. They construct WPF views with fake services and never
/// open Settings, tools or folders on the test machine.
/// </summary>
[Collection(nameof(WpfUiTestHost))]
public sealed class SmokeTests
{
    [Fact]
    public void MainWindow_ConstructsWithFakeServices_ChecksResources_AndClosesCleanly()
    {
        WpfUiTestHost.Run(RunMainWindowSmoke, TimeSpan.FromSeconds(90));
    }

    private static void RunMainWindowSmoke()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if (System.Windows.Application.Current is null)
        {
            // App.InitializeComponent uses the explicit "/LaptopCare;component/app.xaml"
            // pack URI, so ResourceAssembly must not be set (WPF rejects changing it).
            var app = new App();
            app.InitializeComponent();
        }

        Assert.NotNull(System.Windows.Application.Current);
        Assert.NotNull(System.Windows.Application.Current!.TryFindResource("Card"));
        Assert.NotNull(System.Windows.Application.Current.TryFindResource("ActionCardTemplate"));
        Assert.NotNull(System.Windows.Application.Current.TryFindResource("ActionButton"));

        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");

        var settingsStore = new InMemorySettingsStore();
        var activityStore = new InMemoryActivityStore();
        var clock = new FakeClock();
        var memory = new FakeMemoryInfoProvider();
        var dashboard = new DashboardService(clock, new FakeDriveInfoProvider(), memory);
        var launcher = new FakePlatformLauncher();
        var actions = new MaintenanceActionService(launcher, activityStore, clock);

        var storageFileSystem = new FakeStorageFileSystem
        {
            RootProbe = new StorageRootProbe(true, true, StorageLocationKind.FixedDrive, false, false, false),
        };
        var documentRoot = "C:\\Users\\Test\\Documents";
        var reportPath = WindowsPath.Combine(documentRoot, "report.txt");
        var copyPath = WindowsPath.Combine(documentRoot, "copy.txt");
        var uniquePath = WindowsPath.Combine(documentRoot, "unique.txt");
        var reportContent = Enumerable.Repeat((byte)7, 1234).ToArray();
        storageFileSystem.AddFolder(documentRoot);
        storageFileSystem.AddFile(reportPath, 1234, 4096, identity: new FileIdentity(1, 0, 1));
        storageFileSystem.AddFile(copyPath, 1234, 4096, identity: new FileIdentity(1, 0, 2));
        storageFileSystem.AddFile(uniquePath, 10, 10, identity: new FileIdentity(1, 0, 3));
        storageFileSystem.SetContent(reportPath, reportContent);
        storageFileSystem.SetContent(copyPath, reportContent.ToArray());
        storageFileSystem.SetContent(uniquePath, Enumerable.Repeat((byte)9, 10).ToArray());
        var hashProvider = new FakeFileHashProvider();
        var folderPicker = new FakeFolderPicker { NextFolder = documentRoot };
        var folderPresenter = new FakeFolderPresenter();
        var clipboard = new FakeClipboard();
        var reportSaveBoundary = new FakeDiagnosticReportSaveBoundary();
        var folderScope = new FolderScopeService(storageFileSystem);
        var storageAnalysis = new StorageAnalysisService(storageFileSystem, clock);
        var duplicateDiscovery = new DuplicateDiscoveryService(
            storageFileSystem,
            storageAnalysis,
            storageFileSystem,
            hashProvider,
            clock);
        var duplicateRevalidation = new DuplicateProposalRevalidationService(
            storageFileSystem,
            storageAnalysis,
            storageFileSystem,
            clock);
        var installedSoftwareReader = new FakeInstalledSoftwareReader
        {
            Result = new InstalledSoftwareReadResult(
                [
                    new InstalledSoftwareRecord(
                        InstalledSoftwareScope.AllUsers,
                        InstalledSoftwareRegistryView.Registry64,
                        "FixtureApp",
                        "Fixture App",
                        "1.2",
                        "Test Publisher",
                        "20260115",
                        2048,
                        false,
                        null,
                        null),
                    new InstalledSoftwareRecord(
                        InstalledSoftwareScope.CurrentUser,
                        InstalledSoftwareRegistryView.Registry32,
                        "UserApp",
                        "User App",
                        null,
                        null,
                        null,
                        null,
                        false,
                        null,
                        null),
                    new InstalledSoftwareRecord(
                        InstalledSoftwareScope.AllUsers,
                        InstalledSoftwareRegistryView.Registry64,
                        "UnnamedApp",
                        null,
                        null,
                        null,
                        null,
                        null,
                        false,
                        null,
                        null),
                ],
                [
                    new InstalledSoftwareIssue(
                        InstalledSoftwareScope.CurrentUser,
                        InstalledSoftwareRegistryView.Registry64,
                        null,
                        InstalledSoftwareSkipReason.AccessDenied),
                ]),
        };
        var installedSoftware = new InstalledSoftwareService(installedSoftwareReader, clock);

        var viewModel = new MainViewModel(
            localization,
            settingsStore,
            activityStore,
            dashboard,
            actions,
            memory,
            new FakeProcessUsageProvider(),
            installedSoftware,
            folderScope,
            storageAnalysis,
            duplicateDiscovery,
            duplicateRevalidation,
            folderPicker,
            folderPresenter,
            clipboard,
            reportSaveBoundary,
            clock);

        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        PumpDispatcher();

        Assert.Equal("LaptopCare — Laptop maintenance", window.Title);
        Assert.True(window.IsLoaded);
        Assert.NotNull(window.Content);
        Assert.Equal(5, viewModel.Pages.Count);

        // Visit every page so each view template and activation path is constructed.
        foreach (var page in viewModel.Pages)
        {
            viewModel.SelectedPage = page;
            PumpDispatcher();
        }

        // Exercise the folder analysis screen with fake services. No scan starts automatically.
        viewModel.SelectedPage = viewModel.Storage;
        PumpDispatcher();
        Assert.False(viewModel.Storage.HasResult);
        Assert.False(viewModel.Storage.CanStartScan);
        Assert.False(viewModel.Storage.StartScanCommand.CanExecute(null));
        Assert.False(viewModel.Storage.FindDuplicatesCommand.CanExecute(null));
        Assert.Equal(0, storageFileSystem.MetadataReadCount);
        Assert.Equal(0, storageFileSystem.ContentOpenCount);
        Assert.Equal(0, hashProvider.CallCount);

        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick");
        Assert.Equal(documentRoot, folderPicker.NextFolder);
        Assert.True(viewModel.Storage.HasSelectedFolder);
        Assert.True(viewModel.Storage.CanStartScan);
        Assert.True(viewModel.Storage.CanFindDuplicates);
        Assert.True(viewModel.Storage.FindDuplicatesCommand.CanExecute(null));
        Assert.Contains(documentRoot, viewModel.Storage.SelectedScopeText);
        Assert.Contains("None", viewModel.Storage.ExclusionsSummaryText);
        Assert.False(viewModel.Storage.HasResult);
        Assert.False(viewModel.Storage.HasDuplicateResult);
        Assert.True(viewModel.Storage.ShowDuplicateNotStarted);
        Assert.Equal(0, storageFileSystem.MetadataReadCount);
        Assert.Equal(0, storageFileSystem.ContentOpenCount);
        Assert.Equal(0, hashProvider.CallCount);

        WaitWithDispatcher(viewModel.Storage.StartScanAsync(), "folder scan");
        Assert.True(viewModel.Storage.HasResult);
        Assert.StartsWith("Complete", viewModel.Storage.OutcomeText);
        Assert.Equal("Complete", viewModel.Storage.OutcomeText.Split(' ')[0]);
        Assert.Equal(3, viewModel.Storage.FileRows.Count);
        var row = Assert.Single(viewModel.Storage.FileRows, item => item.Name == "report.txt");
        Assert.Equal("1.2 KiB", row.LogicalSizeText);
        Assert.Equal("4 KiB", row.AllocatedSizeText);
        Assert.Equal("2.4 KiB", viewModel.Storage.TotalsLogicalText.Replace("Logical size: ", string.Empty));
        Assert.Equal(0, storageFileSystem.ContentOpenCount);
        Assert.Equal(0, hashProvider.CallCount);
        var initialUsage = Assert.Single(viewModel.Storage.FolderUsageRows);
        Assert.Equal(localization.Current.FolderUsageRootFilesLabel, initialUsage.Label);
        Assert.Equal(2478, initialUsage.LogicalBytes);
        Assert.Equal(3, initialUsage.FileCount);
        Assert.Equal(100.0, initialUsage.SharePercent, 6);
        Assert.Equal("2.4 KiB", initialUsage.SizeText);
        Assert.Equal(localization.Current.FolderUsagePercent(100.0), initialUsage.PercentText);
        Assert.Equal(
            localization.Current.FolderUsageValue("2.4 KiB", localization.Current.FolderUsagePercent(100.0)),
            initialUsage.ValueText);
        Assert.Equal(
            localization.Current.FolderUsageRowAccessible(initialUsage.Label, "2.4 KiB", initialUsage.PercentText),
            initialUsage.AccessibleText);
        Assert.Contains("Files directly in this folder", initialUsage.AccessibleText, StringComparison.Ordinal);
        Assert.True(viewModel.Storage.HasFolderUsageSummary);
        Assert.False(viewModel.Storage.ShowFolderUsageInaccessible);
        Assert.False(viewModel.Storage.ShowFolderUsageOutcomeNote);
        Assert.False(viewModel.Storage.ShowFolderUsageSkippedNote);
        Assert.False(viewModel.Storage.ShowFolderUsageEmptyNote);
        Assert.False(viewModel.Storage.ShowFolderUsageZeroBytesNote);
        var initialUsageItems = FindVisualChildByName<ItemsControl>(window, "FolderUsageItems");
        Assert.NotNull(initialUsageItems);
        PumpDispatcher();
        var initialUsageBar = Assert.Single(FindVisualChildren<ProgressBar>(initialUsageItems!));
        Assert.Equal(initialUsage.AccessibleText, System.Windows.Automation.AutomationProperties.GetName(initialUsageBar));
        Assert.InRange(initialUsageBar.Value, 99.9, 100.0);

        viewModel.Storage.FilterExtensions = ".jpg";
        Assert.Empty(viewModel.Storage.FileRows);
        Assert.True(viewModel.Storage.ShowNoResults);
        viewModel.Storage.FilterExtensions = "bad*.txt";
        Assert.True(viewModel.Storage.HasFilterError);
        Assert.Equal(3, viewModel.Storage.FileRows.Count);
        PumpDispatcher();
        var extensionInput = Assert.Single(FindVisualChildren<TextBox>(window),
            input => AutomationProperties.GetName(input) == localization.Current.FolderFilterExtensions);
        Assert.Equal(viewModel.Storage.FilterErrorText, AutomationProperties.GetHelpText(extensionInput));
        var resultSummary = FindVisualChildByName<TextBlock>(window, "FilterResultSummary");
        Assert.NotNull(resultSummary);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(resultSummary));
        Assert.Contains("Invalid filter", resultSummary.Text);
        viewModel.Storage.ClearFiltersCommand.Execute(null);
        PumpDispatcher();
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(extensionInput));
        Assert.Equal(localization.Current.FolderResultsSummary(3, 3), resultSummary.Text);
        Assert.Empty(viewModel.Storage.FilterExtensions);
        Assert.False(viewModel.Storage.HasFilterError);
        Assert.Equal(3, viewModel.Storage.FileRows.Count);

        viewModel.Storage.SelectedFile = viewModel.Storage.FileRows.Single(item => item.Name == "report.txt");
        Assert.True(viewModel.Storage.ShowInExplorerCommand.CanExecute(null));
        WaitWithDispatcher(viewModel.Storage.ShowInExplorerAsync(), "Show in Explorer");
        Assert.Equal(reportPath, Assert.Single(folderPresenter.Calls));
        Assert.Equal(localization.Current.FolderExplorerSuccess, viewModel.Storage.ExplorerStatusText);
        Assert.True(viewModel.Storage.HasScanExplorerStatus);
        Assert.False(viewModel.Storage.HasDuplicateExplorerStatus);

        // A new scan result replaces the summary; the summary never starts a scan itself.
        for (var index = 1; index <= 9; index++)
        {
            var child = WindowsPath.Combine(documentRoot, $"Child{index}");
            storageFileSystem.AddFolder(child);
            storageFileSystem.AddFile(
                WindowsPath.Combine(child, $"item{index}.bin"),
                index * 100L,
                index * 100L,
                identity: new FileIdentity(1, 0, (ulong)(10 + index)));
        }
        WaitWithDispatcher(viewModel.Storage.StartScanAsync(), "second folder scan");
        Assert.Equal(12, viewModel.Storage.FileRows.Count);
        Assert.Equal(10, viewModel.Storage.FolderUsageRows.Count);
        Assert.Equal("Child9", viewModel.Storage.FolderUsageRows[0].Label);
        Assert.Equal("Child2", viewModel.Storage.FolderUsageRows[7].Label);
        Assert.Equal(localization.Current.FolderUsageOtherFoldersLabel(1), viewModel.Storage.FolderUsageRows[8].Label);
        Assert.Equal(100, viewModel.Storage.FolderUsageRows[8].LogicalBytes);
        Assert.Equal(localization.Current.FolderUsageRootFilesLabel, viewModel.Storage.FolderUsageRows[9].Label);
        Assert.Equal(2478, viewModel.Storage.FolderUsageRows[9].LogicalBytes);
        Assert.Equal(6978, viewModel.Storage.FolderUsageRows.Sum(row => row.LogicalBytes));
        Assert.InRange(viewModel.Storage.FolderUsageRows.Sum(row => row.SharePercent), 99.99, 100.01);
        Assert.Equal(localization.Current.FolderUsageGroupingRule(8), viewModel.Storage.FolderUsageGroupingRuleText);
        Assert.False(viewModel.Storage.ShowFolderUsageEmptyNote);
        var usageItems = FindVisualChildByName<ItemsControl>(window, "FolderUsageItems");
        Assert.NotNull(usageItems);
        PumpDispatcher();
        var usageBars = FindVisualChildren<ProgressBar>(usageItems!);
        Assert.Equal(10, usageBars.Count);
        Assert.All(usageBars, bar => Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(bar))));
        Assert.Contains("current scan result", System.Windows.Automation.AutomationProperties.GetName(usageBars[8]), StringComparison.OrdinalIgnoreCase);

        // Duplicate discovery is explicit: nothing was hashed before this action.
        WaitWithDispatcher(viewModel.Storage.FindDuplicatesAsync(), "duplicate search");
        Assert.True(viewModel.Storage.HasDuplicateResult);
        Assert.Equal("Complete", viewModel.Storage.DuplicateOutcomeText.Split(' ')[0]);
        Assert.Single(viewModel.Storage.DuplicateGroupHeaderRows);
        Assert.Equal(2, viewModel.Storage.DuplicateRows.Count);
        Assert.Equal(["copy.txt", "report.txt"], viewModel.Storage.DuplicateRows.Select(item => System.IO.Path.GetFileName(item.FullPath)).OrderBy(name => name));
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.Equal("1.2 KiB", item.SizeText));
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.Equal(localization.Current.FolderDuplicateStatusConfirmedIdentical, item.StatusText));
        Assert.Contains("Confirmed duplicate groups: 1", viewModel.Storage.DuplicateSummaryText);
        Assert.True(viewModel.Storage.ShowDuplicateSkippedNone);
        Assert.True(storageFileSystem.ContentOpenCount >= 3);
        Assert.True(hashProvider.CallCount >= 2);
        Assert.Null(viewModel.Storage.SelectedFile);
        Assert.False(viewModel.Storage.ShowInExplorerCommand.CanExecute(null));

        // The recycling plan starts empty, labels itself as a proposal and enforces keep-one.
        Assert.True(viewModel.Storage.HasDuplicatePlan);
        Assert.True(viewModel.Storage.CanEditDuplicatePlan);
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.True(item.CanPropose));
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.False(item.IsProposedCandidate));
        Assert.Contains("No copies are marked", viewModel.Storage.DuplicatePlanSummaryText);
        Assert.Equal(localization.Current.FolderDuplicatePlanAvailableNote, viewModel.Storage.DuplicatePlanPolicyText);
        Assert.False(viewModel.Storage.HasProposalNotice);
        Assert.False(viewModel.Storage.CanCheckProposal);
        Assert.False(viewModel.Storage.CheckProposalCommand.CanExecute(null));
        Assert.False(viewModel.Storage.HasRevalidationResult);
        var proposalNoticeText = FindVisualChildByName<TextBlock>(window, "DuplicatePlanProposalNotice");
        Assert.NotNull(proposalNoticeText);
        Assert.Equal(localization.Current.FolderDuplicatePlanProposalNotice, proposalNoticeText!.Text);
        var planExplanationText = FindVisualChildByName<TextBlock>(window, "DuplicatePlanExplanation");
        Assert.NotNull(planExplanationText);
        Assert.Equal(localization.Current.FolderDuplicatePlanExplanation, planExplanationText!.Text);
        var planGrid = FindVisualChildByName<DataGrid>(window, "DuplicateGrid");
        Assert.NotNull(planGrid);
        Assert.Equal(localization.Current.FolderDuplicatePlanColumnPropose, planGrid!.Columns[0].Header?.ToString());
        var copyRow = viewModel.Storage.DuplicateRows.Single(item => item.FullPath == copyPath);
        var reportRow = viewModel.Storage.DuplicateRows.Single(item => item.FullPath == reportPath);
        copyRow.IsProposedCandidate = true;
        Assert.True(copyRow.IsProposedCandidate);
        Assert.False(reportRow.IsProposedCandidate);
        Assert.Contains("Proposed recycling candidates: 1 in 1 group(s)", viewModel.Storage.DuplicatePlanSummaryText);
        Assert.Contains("not guaranteed recoverable", viewModel.Storage.DuplicatePlanSummaryText, StringComparison.OrdinalIgnoreCase);
        var proposalBeforeFilter = viewModel.Storage.DuplicatePlanSummaryText;
        var contentReadsBeforeFilter = storageFileSystem.ContentOpenCount;
        viewModel.Storage.FilterExtensions = ".jpg";
        Assert.Empty(viewModel.Storage.FileRows);
        Assert.True(copyRow.IsProposedCandidate);
        Assert.Equal(proposalBeforeFilter, viewModel.Storage.DuplicatePlanSummaryText);
        viewModel.Storage.ClearFiltersCommand.Execute(null);
        Assert.True(copyRow.IsProposedCandidate);
        Assert.Equal(contentReadsBeforeFilter, storageFileSystem.ContentOpenCount);
        reportRow.IsProposedCandidate = true;
        Assert.False(reportRow.IsProposedCandidate);
        Assert.True(viewModel.Storage.HasProposalNotice);
        Assert.Equal(localization.Current.FolderDuplicatePlanKeepOneRequired, viewModel.Storage.ProposalNoticeText);
        Assert.Equal(1, viewModel.Storage.DuplicateRows.Count(item => item.IsProposedCandidate));
        Assert.True(viewModel.Storage.ClearProposedCommand.CanExecute(null));
        viewModel.Storage.ClearProposedCommand.Execute(null);
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.False(item.IsProposedCandidate));
        Assert.False(viewModel.Storage.HasProposalNotice);
        Assert.Contains("No copies are marked", viewModel.Storage.DuplicatePlanSummaryText);
        reportRow.IsProposedCandidate = true;
        Assert.True(reportRow.IsProposedCandidate);
        PumpDispatcher();
        var proposalCheckBoxes = FindVisualChildren<CheckBox>(planGrid!)
            .Where(box => box.DataContext is DuplicateMemberRow)
            .ToDictionary(box => ((DuplicateMemberRow)box.DataContext).FullPath);
        var reportCheckBox = proposalCheckBoxes[reportPath];
        var copyCheckBox = proposalCheckBoxes[copyPath];
        Assert.True(reportCheckBox.IsEnabled);
        Assert.True(copyCheckBox.IsEnabled);
        Assert.True(reportCheckBox.IsChecked ?? false);
        Assert.False(copyCheckBox.IsChecked ?? true);

        // While a check is active, proposal editing is disabled and rejected in the callback.
        var openStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storageFileSystem.ContentOpenHandler = (_, _, _) =>
        {
            openStarted.TrySetResult();
            return new GatedContentStream(releaseOpen.Task, reportContent);
        };
        var activeCheck = viewModel.Storage.CheckProposalAsync();
        WaitWithDispatcher(openStarted.Task, "proposal check start");
        PumpDispatcher();
        Assert.True(viewModel.Storage.IsRevalidating);
        Assert.False(viewModel.Storage.CanEditDuplicatePlan);
        Assert.False(viewModel.Storage.CanClearProposals);
        Assert.False(reportCheckBox.IsEnabled);
        Assert.False(copyCheckBox.IsEnabled);
        copyRow.IsProposedCandidate = true;
        Assert.False(copyRow.IsProposedCandidate);
        reportRow.IsProposedCandidate = false;
        Assert.True(reportRow.IsProposedCandidate);
        copyCheckBox.IsChecked = true;
        reportCheckBox.IsChecked = false;
        PumpDispatcher();
        Assert.False(copyRow.IsProposedCandidate);
        Assert.False(copyCheckBox.IsChecked ?? true);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.True(reportCheckBox.IsChecked ?? false);
        Assert.Single(viewModel.Storage.DuplicateRows, item => item.IsProposedCandidate);
        releaseOpen.SetResult();
        WaitWithDispatcher(activeCheck, "active proposal revalidation");
        storageFileSystem.ContentOpenHandler = null;
        PumpDispatcher();
        Assert.False(viewModel.Storage.IsRevalidating);
        Assert.True(viewModel.Storage.CanEditDuplicatePlan);
        Assert.True(reportCheckBox.IsEnabled);
        Assert.True(copyCheckBox.IsEnabled);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, viewModel.Storage.RevalidationOutcomeText);

        // Cancelling restores editing and reports a distinct cancelled result.
        var cancelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storageFileSystem.ContentOpenHandler = (_, _, _) =>
        {
            cancelStarted.TrySetResult();
            return new GatedContentStream(cancelGate.Task, reportContent);
        };
        var cancelledCheck = viewModel.Storage.CheckProposalAsync();
        WaitWithDispatcher(cancelStarted.Task, "cancellation check start");
        PumpDispatcher();
        Assert.True(viewModel.Storage.IsRevalidating);
        Assert.False(reportCheckBox.IsEnabled);
        viewModel.Storage.CancelRevalidationCommand.Execute(null);
        WaitWithDispatcher(cancelledCheck, "cancelled proposal revalidation");
        cancelGate.TrySetResult();
        storageFileSystem.ContentOpenHandler = null;
        PumpDispatcher();
        Assert.False(viewModel.Storage.IsRevalidating);
        Assert.True(viewModel.Storage.CanEditDuplicatePlan);
        Assert.True(reportCheckBox.IsEnabled);
        Assert.True(copyCheckBox.IsEnabled);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomeCancelled, viewModel.Storage.RevalidationOutcomeText);
        reportRow.IsProposedCandidate = false;
        Assert.False(reportRow.IsProposedCandidate);
        Assert.False(viewModel.Storage.HasRevalidationResult);
        reportRow.IsProposedCandidate = true;
        Assert.True(reportRow.IsProposedCandidate);

        // The explicit read-only proposal check reopens copies and compares fresh content.
        Assert.True(viewModel.Storage.CanCheckProposal);
        Assert.True(viewModel.Storage.CheckProposalCommand.CanExecute(null));
        var revalidationGuidance = FindVisualChildByName<TextBlock>(window, "DuplicateRevalidationGuidance");
        Assert.NotNull(revalidationGuidance);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationGuidance, revalidationGuidance!.Text);
        var checkButton = FindVisualChildByName<Button>(window, "CheckProposalButton");
        Assert.NotNull(checkButton);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationCheckButton, checkButton!.Content?.ToString());
        var opensBeforeCheck = storageFileSystem.ContentOpenCount;
        var hashesBeforeCheck = hashProvider.CallCount;
        WaitWithDispatcher(viewModel.Storage.CheckProposalAsync(), "proposal revalidation");
        Assert.True(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, viewModel.Storage.RevalidationOutcomeText);
        Assert.Contains("point-in-time", viewModel.Storage.RevalidationSummaryText, StringComparison.OrdinalIgnoreCase);
        Assert.Single(viewModel.Storage.RevalidationGroupRows);
        Assert.Contains("Group 1", viewModel.Storage.RevalidationGroupRows[0]);
        Assert.Contains("passed", viewModel.Storage.RevalidationGroupRows[0], StringComparison.OrdinalIgnoreCase);
        Assert.True(storageFileSystem.ContentOpenCount > opensBeforeCheck);
        Assert.Equal(hashesBeforeCheck, hashProvider.CallCount);
        Assert.Equal(0, storageFileSystem.ActiveContentStreams);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.False(viewModel.Storage.HasRevalidationNotice);
        Assert.Empty(activityStore.Records);
        var revalidationOutcomeText = FindVisualChildByName<TextBlock>(window, "DuplicateRevalidationOutcomeText");
        Assert.NotNull(revalidationOutcomeText);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, revalidationOutcomeText!.Text);

        // Any selection change invalidates the stored check result.
        reportRow.IsProposedCandidate = false;
        Assert.False(viewModel.Storage.HasRevalidationResult);
        Assert.Empty(viewModel.Storage.RevalidationGroupRows);
        Assert.Equal(string.Empty, viewModel.Storage.RevalidationSummaryText);
        reportRow.IsProposedCandidate = true;
        Assert.False(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(string.Empty, viewModel.Storage.RevalidationSummaryText);
        WaitWithDispatcher(viewModel.Storage.CheckProposalAsync(), "second proposal revalidation");
        Assert.True(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, viewModel.Storage.RevalidationOutcomeText);

        // Fresh content mismatch with equal size fails the check and keeps selections.
        storageFileSystem.SetContent(copyPath, Enumerable.Repeat((byte)8, reportContent.Length).ToArray());
        WaitWithDispatcher(viewModel.Storage.CheckProposalAsync(), "failing proposal revalidation");
        Assert.True(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomeFailed, viewModel.Storage.RevalidationOutcomeText);
        Assert.Single(viewModel.Storage.RevalidationGroupRows);
        Assert.Contains("failed", viewModel.Storage.RevalidationGroupRows[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("fresh content", viewModel.Storage.RevalidationGroupRows[0], StringComparison.OrdinalIgnoreCase);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.Equal(0, storageFileSystem.ActiveContentStreams);
        storageFileSystem.SetContent(copyPath, reportContent.ToArray());
        WaitWithDispatcher(viewModel.Storage.CheckProposalAsync(), "restored proposal revalidation");
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, viewModel.Storage.RevalidationOutcomeText);
        Assert.Empty(activityStore.Records);

        var duplicateExplorerGuidance = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerGuidance");
        Assert.NotNull(duplicateExplorerGuidance);
        Assert.Equal(localization.Current.FolderDuplicateExplorerGuidance, duplicateExplorerGuidance!.Text);
        var duplicateExplorerButton = FindVisualChildByName<Button>(window, "ShowDuplicateInExplorerButton");
        Assert.NotNull(duplicateExplorerButton);
        Assert.Equal(
            localization.Current.FolderDuplicateExplorerButtonName,
            System.Windows.Automation.AutomationProperties.GetName(duplicateExplorerButton!));
        Assert.False(viewModel.Storage.HasDuplicateExplorerTarget);
        Assert.Equal(string.Empty, viewModel.Storage.DuplicateExplorerTargetText);
        var proposalSummaryBeforeExplorer = viewModel.Storage.DuplicatePlanSummaryText;

        viewModel.Storage.SelectedDuplicateFile = viewModel.Storage.DuplicateRows.Single(item => item.FullPath == copyPath);
        Assert.True(viewModel.Storage.HasDuplicateExplorerTarget);
        Assert.Contains(copyPath, viewModel.Storage.DuplicateExplorerTargetText);
        Assert.Contains("not marked", viewModel.Storage.DuplicateExplorerTargetText, StringComparison.OrdinalIgnoreCase);
        var duplicateExplorerTargetText = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerTargetText");
        Assert.NotNull(duplicateExplorerTargetText);
        Assert.Equal(viewModel.Storage.DuplicateExplorerTargetText, duplicateExplorerTargetText!.Text);
        Assert.True(viewModel.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));
        WaitWithDispatcher(viewModel.Storage.ShowDuplicateInExplorerAsync(), "duplicate Show in Explorer");
        Assert.Equal([reportPath, copyPath], folderPresenter.Calls);
        Assert.Equal(localization.Current.FolderDuplicateExplorerSuccess(copyPath), viewModel.Storage.ExplorerStatusText);
        var duplicateExplorerStatusText = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerStatusText");
        Assert.NotNull(duplicateExplorerStatusText);
        Assert.Equal(viewModel.Storage.ExplorerStatusText, duplicateExplorerStatusText!.Text);
        Assert.Contains(copyPath, duplicateExplorerStatusText.Text);
        Assert.DoesNotContain("currently selected", duplicateExplorerStatusText.Text, StringComparison.OrdinalIgnoreCase);
        Assert.True(viewModel.Storage.HasDuplicateExplorerStatus);
        Assert.False(viewModel.Storage.HasScanExplorerStatus);
        Assert.False(viewModel.Storage.HasDuplicateExplorerFailure);
        Assert.Equal(string.Empty, viewModel.Storage.ExplorerFailureGuidanceText);
        Assert.Equal(proposalSummaryBeforeExplorer, viewModel.Storage.DuplicatePlanSummaryText);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.False(copyRow.IsProposedCandidate);
        Assert.Empty(activityStore.Records);

        // A failed handoff reports the structured error and manual guidance without changing proposals.
        folderPresenter.Handler = (_, _) => Task.FromResult(LaunchResult.Blocked(ErrorCategory.InvalidRequest));
        WaitWithDispatcher(viewModel.Storage.ShowDuplicateInExplorerAsync(), "blocked duplicate Show in Explorer");
        Assert.Equal(copyPath, folderPresenter.Calls[^1]);
        Assert.Equal(localization.Current.FolderExplorerFailure(ErrorCategory.InvalidRequest), viewModel.Storage.ExplorerStatusText);
        Assert.True(viewModel.Storage.HasDuplicateExplorerFailure);
        Assert.Equal(
            localization.Current.FolderExplorerFailureGuidance(ErrorCategory.InvalidRequest),
            viewModel.Storage.ExplorerFailureGuidanceText);
        Assert.Contains("safety check", viewModel.Storage.ExplorerFailureGuidanceText, StringComparison.OrdinalIgnoreCase);
        PumpDispatcher();
        var failureGuidance = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerFailureGuidance");
        Assert.NotNull(failureGuidance);
        Assert.Equal(localization.Current.FolderExplorerFailureGuidance(ErrorCategory.InvalidRequest), failureGuidance!.Text);
        Assert.Equal(viewModel.Storage.ExplorerStatusText, duplicateExplorerStatusText!.Text);
        Assert.Equal(proposalSummaryBeforeExplorer, viewModel.Storage.DuplicatePlanSummaryText);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.False(copyRow.IsProposedCandidate);
        Assert.Empty(activityStore.Records);
        folderPresenter.Handler = (_, _) => Task.FromResult(LaunchResult.Opened());
        WaitWithDispatcher(viewModel.Storage.ShowDuplicateInExplorerAsync(), "restored duplicate Show in Explorer");
        Assert.Equal(localization.Current.FolderDuplicateExplorerSuccess(copyPath), viewModel.Storage.ExplorerStatusText);
        Assert.False(viewModel.Storage.HasDuplicateExplorerFailure);
        Assert.Equal(string.Empty, viewModel.Storage.ExplorerFailureGuidanceText);
        Assert.Equal(proposalSummaryBeforeExplorer, viewModel.Storage.DuplicatePlanSummaryText);
        Assert.True(reportRow.IsProposedCandidate);
        Assert.False(copyRow.IsProposedCandidate);
        Assert.Empty(activityStore.Records);

        // Installed software is explicit, read-only and uses the fake registry reader.
        viewModel.SelectedPage = viewModel.AppsMemory;
        PumpDispatcher();
        Assert.Equal(0, installedSoftwareReader.CallCount);
        Assert.True(viewModel.AppsMemory.ShowSoftwareNotLoaded);
        Assert.False(viewModel.AppsMemory.HasSoftwareResult);
        var uninstallNote = FindVisualChildByName<TextBlock>(window, "SoftwareUninstallNoteText");
        Assert.NotNull(uninstallNote);
        Assert.Equal(localization.Current.SoftwareUninstallNote, uninstallNote!.Text);
        var installedAppsAction = Assert.Single(
            viewModel.AppsMemory.Actions,
            item => item.ActionId == MaintenanceActionId.OpenInstalledApps);
        Assert.Equal(localization.Current.ActionTitle(MaintenanceActionId.OpenInstalledApps), installedAppsAction.Title);
        Assert.Equal(localization.Current.ActionDescription(MaintenanceActionId.OpenInstalledApps), installedAppsAction.Description);
        Assert.Equal(localization.Current.ActionSteps(MaintenanceActionId.OpenInstalledApps), installedAppsAction.StepsText);
        WaitWithDispatcher(viewModel.AppsMemory.LoadInstalledSoftwareAsync(), "installed software");
        Assert.Equal(1, installedSoftwareReader.CallCount);
        Assert.True(viewModel.AppsMemory.HasSoftwareResult);
        Assert.StartsWith("Partial", viewModel.AppsMemory.SoftwareOutcomeText);
        Assert.Equal(2, viewModel.AppsMemory.SoftwareRows.Count);
        var fixtureRow = Assert.Single(viewModel.AppsMemory.SoftwareRows, item => item.Name == "Fixture App");
        Assert.Equal("1.2", fixtureRow.VersionText);
        Assert.Equal("Test Publisher", fixtureRow.PublisherText);
        Assert.Equal("2026-01-15", fixtureRow.InstalledText);
        Assert.Equal("2 MiB", fixtureRow.EstimatedSizeText);
        Assert.Equal(localization.Current.InstalledSoftwareScopeText(InstalledSoftwareScope.AllUsers), fixtureRow.ScopeText);
        Assert.Equal(localization.Current.InstalledSoftwareViewText(InstalledSoftwareRegistryView.Registry64), fixtureRow.ViewText);
        var userRow = Assert.Single(viewModel.AppsMemory.SoftwareRows, item => item.Name == "User App");
        Assert.Equal(localization.Current.CommonUnknown, userRow.VersionText);
        Assert.Equal(localization.Current.CommonUnknown, userRow.PublisherText);
        Assert.Equal(localization.Current.CommonUnknown, userRow.InstalledText);
        Assert.Equal(localization.Current.CommonUnknown, userRow.EstimatedSizeText);
        Assert.Equal(localization.Current.InstalledSoftwareScopeText(InstalledSoftwareScope.CurrentUser), userRow.ScopeText);
        Assert.Equal(localization.Current.InstalledSoftwareViewText(InstalledSoftwareRegistryView.Registry32), userRow.ViewText);
        Assert.Contains("Installed applications shown: 2", viewModel.AppsMemory.SoftwareSummaryText);
        Assert.Contains("Skipped entries or sources: 2", viewModel.AppsMemory.SoftwareSummaryText);
        Assert.True(viewModel.AppsMemory.HasSoftwareSkippedItems);
        Assert.False(viewModel.AppsMemory.ShowSoftwareSkippedNone);
        var softwareGrid = FindVisualChildByName<DataGrid>(window, "InstalledSoftwareGrid");
        Assert.NotNull(softwareGrid);
        Assert.Equal(localization.Current.SoftwareColumnName, softwareGrid!.Columns[0].Header?.ToString());
        Assert.Equal(localization.Current.SoftwareColumnInstalled, softwareGrid.Columns[3].Header?.ToString());
        Assert.Equal(2, softwareGrid.Items.Count);
        Assert.Empty(activityStore.Records);

        // History retention is explicit, persisted before pruning and uses only local files.
        activityStore.Records.Add(new ActivityRecord(
            Guid.NewGuid(),
            clock.UtcNow.AddDays(-10),
            MaintenanceActionId.ReviewTemporaryFiles,
            ActivityOutcome.OpenedSettings,
            ErrorCategory.None));
        activityStore.Records.Add(new ActivityRecord(
            Guid.NewGuid(),
            clock.UtcNow.AddDays(-1),
            MaintenanceActionId.OpenTaskManager,
            ActivityOutcome.OpenedTool,
            ErrorCategory.None));
        viewModel.SelectedPage = viewModel.Activity;
        PumpDispatcher();
        var retentionCombo = FindVisualChildByName<ComboBox>(window, "ActivityRetentionComboBox");
        Assert.NotNull(retentionCombo);
        Assert.Equal(localization.Current.ActivityRetentionLabel, System.Windows.Automation.AutomationProperties.GetName(retentionCombo!));
        Assert.Equal(4, retentionCombo!.Items.Count);
        var languageStatusText = FindVisualChildByName<TextBlock>(window, "LanguageStatusText");
        Assert.NotNull(languageStatusText);
        Assert.Equal(string.Empty, languageStatusText!.Text);
        var retentionExplanation = FindVisualChildByName<TextBlock>(window, "RetentionExplanationText");
        Assert.NotNull(retentionExplanation);
        Assert.Equal(localization.Current.ActivityRetentionExplanation, retentionExplanation!.Text);
        var historyCountText = FindVisualChildByName<TextBlock>(window, "ActivityHistoryCountText");
        Assert.NotNull(historyCountText);
        Assert.Equal("Entries shown: 2", historyCountText!.Text);
        viewModel.Activity.SelectedRetention = viewModel.Activity.RetentionOptions.Single(option => option.Days == 7);
        PumpDispatcher();
        Assert.Equal(7, settingsStore.Settings.ActivityRetentionDays);
        Assert.Single(activityStore.Records);
        Assert.Single(viewModel.Activity.Entries);
        Assert.Equal("Entries shown: 1", viewModel.Activity.HistoryCountText);
        Assert.Equal("Entries shown: 1", historyCountText.Text);
        var retentionStatus = FindVisualChildByName<TextBlock>(window, "RetentionStatusText");
        Assert.NotNull(retentionStatus);
        Assert.Equal(localization.Current.ActivityRetentionSaved, retentionStatus!.Text);
        Assert.Equal("7 days", viewModel.Activity.SelectedRetention.Label);
        viewModel.Activity.ClearHistoryCommand.Execute(null);
        PumpDispatcher();
        Assert.Empty(activityStore.Records);
        Assert.Empty(viewModel.Activity.Entries);
        Assert.Equal("Entries shown: 0", historyCountText.Text);

        // Diagnostic summary export is explicit, local and redacted; the boundary is fake.
        var diagnosticIntro = FindVisualChildByName<TextBlock>(window, "DiagnosticReportIntroText");
        Assert.NotNull(diagnosticIntro);
        Assert.Equal(localization.Current.ActivityDiagnosticIntro, diagnosticIntro!.Text);
        var diagnosticButton = FindVisualChildByName<Button>(window, "SaveDiagnosticReportButton");
        Assert.NotNull(diagnosticButton);
        Assert.Equal(localization.Current.ActivitySaveDiagnostic, diagnosticButton!.Content?.ToString());
        Assert.True(viewModel.Activity.SaveDiagnosticReportCommand.CanExecute(null));
        WaitWithDispatcher(viewModel.Activity.ExportDiagnosticReportAsync(), "diagnostic report export");
        Assert.Equal(1, reportSaveBoundary.ChooseCount);
        var diagnosticSave = Assert.Single(reportSaveBoundary.Saves);
        Assert.Contains("LaptopCare diagnostic summary", diagnosticSave.Content);
        Assert.Contains("Generated by: LaptopCare 0.1.0", diagnosticSave.Content);
        Assert.Contains("Scan result: Available", diagnosticSave.Content);
        Assert.Contains("Duplicate result: Available", diagnosticSave.Content);
        Assert.Contains("Inventory result: Partial", diagnosticSave.Content);
        Assert.DoesNotContain(documentRoot, diagnosticSave.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("report.txt", diagnosticSave.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Fixture App", diagnosticSave.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FixtureApp", diagnosticSave.Content, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(localization.Current.ActivityReportSaved, viewModel.Activity.DiagnosticReportStatus);
        var diagnosticStatus = FindVisualChildByName<TextBlock>(window, "DiagnosticReportStatusText");
        Assert.NotNull(diagnosticStatus);
        Assert.Equal(localization.Current.ActivityReportSaved, diagnosticStatus!.Text);
        Assert.Empty(activityStore.Records);

        // Browser cache guidance uses fixed internal destinations and a fake clipboard only.
        viewModel.SelectedPage = viewModel.Browsers;
        PumpDispatcher();
        Assert.Equal(3, viewModel.Browsers.Cards.Count);
        var browserIntro = FindVisualChildByName<TextBlock>(window, "BrowsersIntroText");
        Assert.NotNull(browserIntro);
        Assert.Equal(localization.Current.BrowsersIntro, browserIntro!.Text);
        var browserCacheHeading = FindVisualChildByName<TextBlock>(window, "BrowsersCacheHeadingText");
        Assert.NotNull(browserCacheHeading);
        Assert.Equal(localization.Current.BrowsersCacheHeading, browserCacheHeading!.Text);
        var browserDataText = FindVisualChildByName<TextBlock>(window, "BrowsersDataDistinctionText");
        Assert.NotNull(browserDataText);
        Assert.Equal(localization.Current.BrowsersDataDistinction, browserDataText!.Text);
        var browserEffectsText = FindVisualChildByName<TextBlock>(window, "BrowsersCacheEffectsText");
        Assert.NotNull(browserEffectsText);
        Assert.Equal(localization.Current.BrowsersCacheEffects, browserEffectsText!.Text);
        var browserControlsNote = FindVisualChildByName<TextBlock>(window, "BrowsersControlsNoteText");
        Assert.NotNull(browserControlsNote);
        Assert.Equal(localization.Current.BrowsersControlsNote, browserControlsNote!.Text);
        var browserAddressBoxes = FindVisualChildren<TextBox>(window)
            .Where(box => box.DataContext is BrowserCardViewModel)
            .ToList();
        Assert.Equal(6, browserAddressBoxes.Count);
        Assert.Contains(browserAddressBoxes, box => box.Text == "edge://settings/clearBrowserData");
        Assert.Contains(browserAddressBoxes, box => box.Text == "chrome://settings/clearBrowserData");
        Assert.Contains(browserAddressBoxes, box => box.Text == "about:preferences#privacy");
        Assert.All(browserAddressBoxes, box => Assert.True(box.IsReadOnly));
        var browserButtons = FindVisualChildren<Button>(window)
            .Where(button => button.DataContext is BrowserCardViewModel)
            .ToList();
        Assert.Equal(6, browserButtons.Count);
        var edgeCard = Assert.Single(viewModel.Browsers.Cards, card => card.Guide.Id == "edge");
        var edgeCacheButton = Assert.Single(browserButtons, button => button.Command == edgeCard.CacheCopyCommand);
        Assert.Equal(
            localization.Current.BrowserCopyButtonName(edgeCard.CacheInternalAddress),
            System.Windows.Automation.AutomationProperties.GetName(edgeCacheButton));
        edgeCard.CacheCopyCommand.Execute(null);
        PumpDispatcher();
        Assert.Equal(["edge://settings/clearBrowserData"], clipboard.Texts);
        Assert.Equal(localization.Current.CommonCopied, viewModel.Browsers.CopyStatus);
        var browserCopyStatus = FindVisualChildByName<TextBlock>(window, "BrowserCopyStatusText");
        Assert.NotNull(browserCopyStatus);
        Assert.Equal(localization.Current.CommonCopied, browserCopyStatus!.Text);
        Assert.Empty(activityStore.Records);
        clipboard.Failure = new InvalidOperationException("clipboard locked for test");
        edgeCard.CopyCommand.Execute(null);
        PumpDispatcher();
        Assert.Single(clipboard.Texts);
        Assert.Equal(localization.Current.CommonCopyFailed, viewModel.Browsers.CopyStatus);
        Assert.Equal(localization.Current.CommonCopyFailed, browserCopyStatus.Text);
        clipboard.Failure = null;
        viewModel.SelectedPage = viewModel.AppsMemory;
        PumpDispatcher();

        // Switching language re-renders visible strings without throwing.
        localization.SetLanguagePreference("fr");
        PumpDispatcher();
        Assert.Equal("LaptopCare — Maintenance de l’ordinateur portable", window.Title);
        Assert.Equal("7 jours", viewModel.Activity.SelectedRetention.Label);
        Assert.Equal(localization.Current.ActivityRetentionExplanation, viewModel.Activity.RetentionExplanation);
        Assert.Equal("Entrées affichées : 0", viewModel.Activity.HistoryCountText);
        Assert.Equal(7, settingsStore.Settings.ActivityRetentionDays);
        Assert.StartsWith("Terminée", viewModel.Storage.OutcomeText);
        Assert.StartsWith("Terminée", viewModel.Storage.DuplicateOutcomeText);
        Assert.Equal(localization.Current.FolderDuplicateExplorerSuccess(copyPath), viewModel.Storage.ExplorerStatusText);
        Assert.Contains("non marquée", viewModel.Storage.DuplicateExplorerTargetText, StringComparison.OrdinalIgnoreCase);
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.Equal(localization.Current.FolderDuplicateStatusConfirmedIdentical, item.StatusText));
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.True(item.IsProposedCandidate == (item.FullPath == reportPath)));
        Assert.Equal(localization.Current.FolderDuplicatePlanAvailableNote, viewModel.Storage.DuplicatePlanPolicyText);
        Assert.True(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomePassed, viewModel.Storage.RevalidationOutcomeText);
        Assert.Single(viewModel.Storage.RevalidationGroupRows);
        Assert.StartsWith("Groupe 1", viewModel.Storage.RevalidationGroupRows[0]);
        Assert.Contains("à cet instant", viewModel.Storage.RevalidationSummaryText, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Partielle", viewModel.AppsMemory.SoftwareOutcomeText);
        var frenchUserRow = Assert.Single(viewModel.AppsMemory.SoftwareRows, item => item.Name == "User App");
        Assert.Equal(localization.Current.CommonUnknown, frenchUserRow.InstalledText);
        Assert.Equal(localization.Current.InstalledSoftwareScopeText(InstalledSoftwareScope.CurrentUser), frenchUserRow.ScopeText);
        var frenchSoftwareGrid = FindVisualChildByName<DataGrid>(window, "InstalledSoftwareGrid");
        Assert.NotNull(frenchSoftwareGrid);
        Assert.Equal(localization.Current.SoftwareColumnName, frenchSoftwareGrid!.Columns[0].Header?.ToString());
        Assert.Equal(localization.Current.SoftwareColumnInstalled, frenchSoftwareGrid.Columns[3].Header?.ToString());
        Assert.Equal(2, frenchSoftwareGrid.Items.Count);
        var frenchUninstallNote = FindVisualChildByName<TextBlock>(window, "SoftwareUninstallNoteText");
        Assert.NotNull(frenchUninstallNote);
        Assert.Equal(localization.Current.SoftwareUninstallNote, frenchUninstallNote!.Text);
        Assert.Equal(localization.Current.ActionTitle(MaintenanceActionId.OpenInstalledApps), installedAppsAction.Title);
        Assert.Equal(localization.Current.ActionDescription(MaintenanceActionId.OpenInstalledApps), installedAppsAction.Description);
        Assert.Equal(localization.Current.ActionSteps(MaintenanceActionId.OpenInstalledApps), installedAppsAction.StepsText);
        viewModel.SelectedPage = viewModel.Browsers;
        PumpDispatcher();
        var frenchBrowserIntro = FindVisualChildByName<TextBlock>(window, "BrowsersIntroText");
        Assert.NotNull(frenchBrowserIntro);
        Assert.Equal(localization.Current.BrowsersIntro, frenchBrowserIntro!.Text);
        var frenchEdgeCard = Assert.Single(viewModel.Browsers.Cards, card => card.Guide.Id == "edge");
        Assert.Equal(localization.Current.GetBrowserCacheMenu(frenchEdgeCard.Guide), frenchEdgeCard.CacheMenu);
        Assert.Contains("Confidentialité", frenchEdgeCard.CacheMenu, StringComparison.Ordinal);
        var frenchCacheAddressBox = Assert.Single(
            FindVisualChildren<TextBox>(window).Where(box => box.DataContext is BrowserCardViewModel),
            box => box.Text == "edge://settings/clearBrowserData");
        Assert.Equal(
            localization.Current.BrowsersCacheAddressLabel,
            System.Windows.Automation.AutomationProperties.GetName(frenchCacheAddressBox));
        Assert.Equal(localization.Current.CommonCopyFailed, viewModel.Browsers.CopyStatus);
        viewModel.SelectedPage = viewModel.Storage;
        PumpDispatcher();
        var grid = FindVisualChildByName<DataGrid>(window, "ResultsGrid");
        Assert.NotNull(grid);
        Assert.Equal(localization.Current.FolderColumnName, grid!.Columns[0].Header?.ToString());
        Assert.Equal(12, viewModel.Storage.FileRows.Count);
        Assert.Equal(localization.Current.FolderUsageRootFilesLabel, viewModel.Storage.FolderUsageRows[^1].Label);
        Assert.Contains("Fichiers directement dans ce dossier", viewModel.Storage.FolderUsageRows[^1].Label, StringComparison.Ordinal);
        Assert.Equal(localization.Current.FolderUsageOtherFoldersLabel(1), viewModel.Storage.FolderUsageRows[8].Label);
        Assert.Contains("Autres dossiers", viewModel.Storage.FolderUsageRows[8].Label, StringComparison.Ordinal);
        Assert.Equal(localization.Current.FolderUsageGroupingRule(8), viewModel.Storage.FolderUsageGroupingRuleText);
        var frenchGroupingText = FindVisualChildByName<TextBlock>(window, "FolderUsageGroupingRuleText");
        Assert.NotNull(frenchGroupingText);
        Assert.Equal(localization.Current.FolderUsageGroupingRule(8), frenchGroupingText!.Text);
        var frenchUsageItems = FindVisualChildByName<ItemsControl>(window, "FolderUsageItems");
        Assert.NotNull(frenchUsageItems);
        PumpDispatcher();
        var frenchFirstUsageBar = FindVisualChildren<ProgressBar>(frenchUsageItems!).First();
        Assert.Equal(viewModel.Storage.FolderUsageRows[0].AccessibleText, System.Windows.Automation.AutomationProperties.GetName(frenchFirstUsageBar));
        Assert.Contains("taille logique observée", System.Windows.Automation.AutomationProperties.GetName(frenchFirstUsageBar), StringComparison.OrdinalIgnoreCase);
        var frenchExplorerGuidance = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerGuidance");
        Assert.NotNull(frenchExplorerGuidance);
        Assert.Equal(localization.Current.FolderDuplicateExplorerGuidance, frenchExplorerGuidance!.Text);
        var frenchExplorerStatus = FindVisualChildByName<TextBlock>(window, "DuplicateExplorerStatusText");
        Assert.NotNull(frenchExplorerStatus);
        Assert.Equal(localization.Current.FolderDuplicateExplorerSuccess(copyPath), frenchExplorerStatus!.Text);
        Assert.Contains("copie soumise", frenchExplorerStatus.Text, StringComparison.OrdinalIgnoreCase);
        var duplicateGrid = FindVisualChildByName<DataGrid>(window, "DuplicateGrid");
        Assert.NotNull(duplicateGrid);
        Assert.Equal(localization.Current.FolderDuplicatePlanColumnPropose, duplicateGrid!.Columns[0].Header?.ToString());
        Assert.Equal(localization.Current.FolderDuplicateColumnPath, duplicateGrid.Columns[2].Header?.ToString());
        Assert.Equal(localization.Current.FolderDuplicateColumnStatus, duplicateGrid.Columns[4].Header?.ToString());
        Assert.Equal(2, duplicateGrid.Items.Count);

        // Changing exclusions clears the result and the in-memory plan; stale rows cannot reattach.
        var staleRow = viewModel.Storage.DuplicateRows.Single(item => item.FullPath == reportPath);
        Assert.True(staleRow.IsProposedCandidate);
        viewModel.Storage.ExclusionsText = "skip.txt";
        PumpDispatcher();
        Assert.False(viewModel.Storage.HasDuplicateResult);
        Assert.False(viewModel.Storage.HasDuplicatePlan);
        Assert.False(viewModel.Storage.CanEditDuplicatePlan);
        Assert.False(viewModel.Storage.HasRevalidationResult);
        Assert.Empty(viewModel.Storage.RevalidationGroupRows);
        Assert.Equal(string.Empty, viewModel.Storage.DuplicatePlanSummaryText);
        staleRow.SyncProposalState();
        staleRow.IsProposedCandidate = true;
        Assert.False(staleRow.IsProposedCandidate);

        // A partial result may be reviewed but candidate marking stays unavailable.
        localization.SetLanguagePreference("en-GB");
        PumpDispatcher();
        viewModel.Storage.ExclusionsText = string.Empty;
        PumpDispatcher();
        var unknownIdentityPath = WindowsPath.Combine(documentRoot, "unknown-identity.txt");
        storageFileSystem.AddFile(unknownIdentityPath, 1234, 4096, identity: null);
        storageFileSystem.SetContent(unknownIdentityPath, reportContent.ToArray());
        WaitWithDispatcher(viewModel.Storage.FindDuplicatesAsync(), "partial duplicate search");
        Assert.True(viewModel.Storage.HasDuplicateResult);
        Assert.StartsWith("Partial", viewModel.Storage.DuplicateOutcomeText);
        Assert.True(viewModel.Storage.HasDuplicatePlan);
        Assert.False(viewModel.Storage.CanEditDuplicatePlan);
        Assert.False(viewModel.Storage.CanCheckProposal);
        Assert.False(viewModel.Storage.HasRevalidationResult);
        Assert.Equal(localization.Current.FolderDuplicatePlanUnavailablePartial, viewModel.Storage.DuplicatePlanPolicyText);
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.False(item.CanPropose));
        Assert.All(viewModel.Storage.DuplicateRows, item => Assert.False(item.IsProposedCandidate));
        var partialRow = viewModel.Storage.DuplicateRows[0];
        partialRow.IsProposedCandidate = true;
        Assert.False(partialRow.IsProposedCandidate);
        staleRow.IsProposedCandidate = true;
        Assert.False(staleRow.IsProposedCandidate);
        Assert.Contains("No copies are marked", viewModel.Storage.DuplicatePlanSummaryText);
        Assert.False(viewModel.Storage.ClearProposedCommand.CanExecute(null));

        // No maintenance action was invoked during navigation, scan or Explorer handoff.
        Assert.Empty(launcher.Calls);
        Assert.Empty(activityStore.Records);
        Assert.True(viewModel.Home.Drives.Count > 0);

        // Keyboard shortcuts are registered WPF key bindings that reuse existing commands.
        viewModel.SelectedPage = viewModel.Home;
        PumpDispatcher();
        var bindings = window.InputBindings.OfType<KeyBinding>().ToArray();
        Assert.Equal(4, bindings.Length);
        var nextPageBinding = Assert.Single(bindings, binding => binding.Key == Key.PageDown && binding.Modifiers == ModifierKeys.Control);
        var previousPageBinding = Assert.Single(bindings, binding => binding.Key == Key.PageUp && binding.Modifiers == ModifierKeys.Control);
        var escapeBinding = Assert.Single(bindings, binding => binding.Key == Key.Escape && binding.Modifiers == ModifierKeys.None);
        var focusBinding = Assert.Single(bindings, binding => binding.Key == Key.F6 && binding.Modifiers == ModifierKeys.None);
        Assert.Same(viewModel.NextPageCommand, nextPageBinding.Command);
        Assert.Same(viewModel.PreviousPageCommand, previousPageBinding.Command);
        Assert.Same(viewModel.CancelActiveOperationCommand, escapeBinding.Command);
        Assert.Same(window.ToggleFocusCommand, focusBinding.Command);
        Assert.DoesNotContain(bindings, binding =>
            binding.Key is Key.Tab or Key.C or Key.V or Key.X or Key.A or Key.Z ||
            binding.Key is Key.Delete or Key.Enter or Key.Space);

        // Page navigation works and wraps in both directions without changing settings or history.
        var settingsBeforeShortcuts = settingsStore.Settings;
        nextPageBinding.Command.Execute(null);
        Assert.Same(viewModel.Storage, viewModel.SelectedPage);
        previousPageBinding.Command.Execute(null);
        Assert.Same(viewModel.Home, viewModel.SelectedPage);
        previousPageBinding.Command.Execute(null);
        Assert.Same(viewModel.Activity, viewModel.SelectedPage);
        nextPageBinding.Command.Execute(null);
        Assert.Same(viewModel.Home, viewModel.SelectedPage);
        Assert.Equal(settingsBeforeShortcuts, settingsStore.Settings);
        Assert.Empty(activityStore.Records);
        Assert.Empty(launcher.Calls);

        // Escape is disabled when idle, does nothing and does not close the window.
        Assert.False(escapeBinding.Command.CanExecute(null));
        escapeBinding.Command.Execute(null);
        PumpDispatcher();
        Assert.True(window.IsLoaded);

        // F6 moves keyboard focus between the navigation rail and page content.
        var navList = FindVisualChildByName<ListBox>(window, "NavList");
        var contentScroller = FindVisualChildByName<ScrollViewer>(window, "ContentScroller");
        Assert.NotNull(navList);
        Assert.NotNull(contentScroller);
        window.Activate();
        PumpDispatcher();
        navList!.Focus();
        Keyboard.Focus(navList);
        PumpDispatcher();
        Assert.True(navList.IsKeyboardFocusWithin);
        focusBinding.Command.Execute(null);
        PumpDispatcher();
        Assert.True(contentScroller!.IsKeyboardFocusWithin);
        Assert.False(navList.IsKeyboardFocusWithin);
        var focusedContentControl = Assert.IsAssignableFrom<Control>(Keyboard.FocusedElement);
        Assert.True(focusedContentControl.IsVisible);
        Assert.True(focusedContentControl.IsEnabled);
        focusBinding.Command.Execute(null);
        PumpDispatcher();
        Assert.True(navList.IsKeyboardFocusWithin);

        // Focused text controls keep their editing state; shortcuts do not bind standard editing keys.
        viewModel.SelectedPage = viewModel.Storage;
        PumpDispatcher();
        var exclusionsBox = FindVisualChildByName<TextBox>(window, "ExclusionsTextBox");
        Assert.NotNull(exclusionsBox);
        Assert.True(exclusionsBox!.Focus());
        PumpDispatcher();
        exclusionsBox.Text = "skip.txt";
        PumpDispatcher();
        Assert.True(exclusionsBox.IsKeyboardFocused);
        Assert.False(escapeBinding.Command.CanExecute(null));
        escapeBinding.Command.Execute(null);
        PumpDispatcher();
        Assert.True(exclusionsBox.IsKeyboardFocused);
        Assert.Equal("skip.txt", exclusionsBox.Text);
        Assert.True(window.IsLoaded);
        nextPageBinding.Command.Execute(null);
        Assert.Same(viewModel.AppsMemory, viewModel.SelectedPage);
        Assert.Equal("skip.txt", viewModel.Storage.ExclusionsText);
        previousPageBinding.Command.Execute(null);
        Assert.Same(viewModel.Storage, viewModel.SelectedPage);
        PumpDispatcher();
        viewModel.Storage.ExclusionsText = string.Empty;
        PumpDispatcher();

        // Escape cancels the active read-only operation on the current page using its existing cancel command.
        viewModel.SelectedPage = viewModel.Home;
        PumpDispatcher();
        var homeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var homeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        memory.Handler = async token =>
        {
            homeStarted.TrySetResult();
            await homeGate.Task.WaitAsync(token);
            return new MemoryMeasurement(16L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024);
        };
        var homeScanTask = viewModel.Home.ScanOnLaunchAsync();
        WaitWithDispatcher(homeStarted.Task, "home scan shortcut start");
        PumpDispatcher();
        Assert.True(viewModel.Home.IsScanning);
        Assert.True(viewModel.Home.CancelCommand.CanExecute(null));
        Assert.True(escapeBinding.Command.CanExecute(null));
        escapeBinding.Command.Execute(null);
        WaitWithDispatcher(homeScanTask, "home scan shortcut cancellation");
        memory.Handler = _ => Task.FromResult(new MemoryMeasurement(16L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024));
        PumpDispatcher();
        Assert.False(viewModel.Home.IsScanning);
        Assert.Equal(localization.Current.HomeScanCancelled, viewModel.Home.SummaryText);
        Assert.False(escapeBinding.Command.CanExecute(null));

        viewModel.SelectedPage = viewModel.AppsMemory;
        PumpDispatcher();
        var softwareStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        installedSoftwareReader.Handler = token =>
        {
            softwareStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return new InstalledSoftwareReadResult([], []);
        };
        var softwareTask = viewModel.AppsMemory.LoadInstalledSoftwareAsync();
        WaitWithDispatcher(softwareStarted.Task, "software shortcut start");
        PumpDispatcher();
        Assert.True(viewModel.AppsMemory.IsLoadingSoftware);
        Assert.True(viewModel.AppsMemory.CancelSoftwareCommand.CanExecute(null));
        Assert.True(escapeBinding.Command.CanExecute(null));
        escapeBinding.Command.Execute(null);
        WaitWithDispatcher(softwareTask, "software shortcut cancellation");
        installedSoftwareReader.Handler = null;
        PumpDispatcher();
        Assert.False(viewModel.AppsMemory.IsLoadingSoftware);
        Assert.False(escapeBinding.Command.CanExecute(null));
        Assert.Equal(localization.Current.SoftwareOutcomeCancelled, viewModel.AppsMemory.SoftwareOutcomeText);

        viewModel.SelectedPage = viewModel.Storage;
        PumpDispatcher();
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick for shortcut scan");
        var storageScanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storageFileSystem.EnumerateHandler = (_, token) =>
        {
            storageScanStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return storageFileSystem.Directories[documentRoot];
        };
        var storageScanTask = viewModel.Storage.StartScanAsync();
        WaitWithDispatcher(storageScanStarted.Task, "folder scan shortcut start");
        PumpDispatcher();
        Assert.True(viewModel.Storage.IsScanning);
        Assert.True(viewModel.Storage.CancelScanCommand.CanExecute(null));
        Assert.True(escapeBinding.Command.CanExecute(null));
        escapeBinding.Command.Execute(null);
        WaitWithDispatcher(storageScanTask, "folder scan shortcut cancellation");
        storageFileSystem.EnumerateHandler = null;
        PumpDispatcher();
        Assert.False(viewModel.Storage.IsScanning);
        Assert.False(escapeBinding.Command.CanExecute(null));
        Assert.Equal(localization.Current.FolderOutcomeCancelled, viewModel.Storage.OutcomeText);
        Assert.Empty(viewModel.Storage.FolderUsageRows);
        Assert.True(viewModel.Storage.ShowFolderUsageEmptyNote);
        Assert.True(viewModel.Storage.ShowFolderUsageCancelledNote);
        Assert.True(viewModel.Storage.ShowFolderUsageOutcomeNote);
        Assert.Equal(localization.Current.FolderUsageCancelledNote, viewModel.Storage.FolderUsageOutcomeNote);
        Assert.Empty(activityStore.Records);
        Assert.Empty(launcher.Calls);

        // Shortcut help is visible, localised and switches language with the rest of the page.
        viewModel.SelectedPage = viewModel.Activity;
        PumpDispatcher();
        var shortcutsHeading = FindVisualChildByName<TextBlock>(window, "ShortcutsHeadingText");
        var shortcutsNextPage = FindVisualChildByName<TextBlock>(window, "ShortcutsNextPageText");
        var shortcutsPreviousPage = FindVisualChildByName<TextBlock>(window, "ShortcutsPreviousPageText");
        var shortcutsToggleFocus = FindVisualChildByName<TextBlock>(window, "ShortcutsToggleFocusText");
        var shortcutsCancel = FindVisualChildByName<TextBlock>(window, "ShortcutsCancelOperationText");
        var shortcutsNote = FindVisualChildByName<TextBlock>(window, "ShortcutsNoteText");
        Assert.NotNull(shortcutsHeading);
        Assert.NotNull(shortcutsNextPage);
        Assert.NotNull(shortcutsPreviousPage);
        Assert.NotNull(shortcutsToggleFocus);
        Assert.NotNull(shortcutsCancel);
        Assert.NotNull(shortcutsNote);
        Assert.True(shortcutsHeading!.IsVisible);
        Assert.Equal(localization.Current.ShortcutsHeading, shortcutsHeading.Text);
        Assert.Equal(localization.Current.ShortcutsNextPage, shortcutsNextPage!.Text);
        Assert.Equal(localization.Current.ShortcutsPreviousPage, shortcutsPreviousPage!.Text);
        Assert.Equal(localization.Current.ShortcutsToggleFocus, shortcutsToggleFocus!.Text);
        Assert.Equal(localization.Current.ShortcutsCancelOperation, shortcutsCancel!.Text);
        Assert.Equal(localization.Current.ShortcutsNote, shortcutsNote!.Text);
        Assert.Contains("Ctrl+Page Down", shortcutsNextPage.Text, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Page Up", shortcutsPreviousPage.Text, StringComparison.Ordinal);
        Assert.Contains("F6", shortcutsToggleFocus.Text, StringComparison.Ordinal);
        Assert.Contains("Esc", shortcutsCancel.Text, StringComparison.Ordinal);
        Assert.Contains("does not close LaptopCare", shortcutsNote.Text, StringComparison.OrdinalIgnoreCase);
        localization.SetLanguagePreference("fr");
        PumpDispatcher();
        Assert.Equal(localization.Current.ShortcutsHeading, shortcutsHeading.Text);
        Assert.Equal(localization.Current.ShortcutsNextPage, shortcutsNextPage.Text);
        Assert.Equal(localization.Current.ShortcutsPreviousPage, shortcutsPreviousPage.Text);
        Assert.Equal(localization.Current.ShortcutsToggleFocus, shortcutsToggleFocus.Text);
        Assert.Equal(localization.Current.ShortcutsCancelOperation, shortcutsCancel.Text);
        Assert.Equal(localization.Current.ShortcutsNote, shortcutsNote.Text);
        Assert.Contains("Ctrl+Page vers le bas", shortcutsNextPage.Text, StringComparison.Ordinal);
        Assert.Contains("Échap", shortcutsCancel.Text, StringComparison.Ordinal);
        Assert.Contains("ne ferme pas LaptopCare", shortcutsNote.Text, StringComparison.OrdinalIgnoreCase);
        localization.SetLanguagePreference("en-GB");
        PumpDispatcher();

        // An inaccessible scan result shows no invented usage or percentages.
        viewModel.SelectedPage = viewModel.Storage;
        PumpDispatcher();
        var inaccessibleRoot = "C:\\Scope\\Missing";
        var inaccessibleRootInspections = 0;
        storageFileSystem.InspectRootHandler = (path, _) =>
        {
            if (WindowsPath.IsSamePath(path, inaccessibleRoot))
            {
                inaccessibleRootInspections++;
                return inaccessibleRootInspections >= 3
                    ? new StorageRootProbe(false, false, StorageLocationKind.Missing, false, false, false)
                    : storageFileSystem.RootProbe;
            }

            return storageFileSystem.RootProbe;
        };
        folderPicker.NextFolder = inaccessibleRoot;
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "inaccessible folder pick");
        WaitWithDispatcher(viewModel.Storage.StartScanAsync(), "inaccessible folder scan");
        Assert.True(viewModel.Storage.HasResult);
        Assert.Equal(localization.Current.FolderOutcomeInaccessible, viewModel.Storage.OutcomeText);
        Assert.Empty(viewModel.Storage.FolderUsageRows);
        Assert.False(viewModel.Storage.HasFolderUsageSummary);
        Assert.True(viewModel.Storage.ShowFolderUsageInaccessible);
        var inaccessibleUsageText = FindVisualChildByName<TextBlock>(window, "FolderUsageInaccessibleText");
        Assert.NotNull(inaccessibleUsageText);
        Assert.True(inaccessibleUsageText!.IsVisible);
        Assert.Equal(localization.Current.FolderUsageInaccessibleNote, inaccessibleUsageText.Text);
        storageFileSystem.InspectRootHandler = null;
        folderPicker.NextFolder = documentRoot;
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "restore folder pick");
        PumpDispatcher();

        // A 1366x768 display at 200% scaling has a 683x384 DIP screen area
        // (less taskbar space). The window must shrink to that area instead of
        // enforcing an oversized minimum, and every page must still construct.
        window.Width = 683;
        window.Height = 344;
        window.UpdateLayout();
        PumpDispatcher();
        Assert.InRange(window.ActualWidth, 640, 684);
        Assert.InRange(window.ActualHeight, 320, 345);
        foreach (var page in viewModel.Pages)
        {
            viewModel.SelectedPage = page;
            PumpDispatcher();
            window.UpdateLayout();
        }

        Assert.True(window.ActualWidth <= 684);
        Assert.True(window.ActualHeight <= 345);

        window.Close();
        PumpDispatcher();

        Assert.False(window.IsLoaded);
        Assert.Empty(launcher.Calls);
    }

    [Fact]
    public async Task TrustedPlatformLauncher_RejectsUnsupportedTargetsWithoutStartingProcesses()
    {
        var launcher = new TrustedPlatformLauncher();

        var invalid = await launcher.LaunchAsync((LaunchTarget)9999, CancellationToken.None);
        Assert.Equal(LaunchStatus.Blocked, invalid.Status);
        Assert.Equal(ErrorCategory.InvalidRequest, invalid.ErrorCategory);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = await launcher.LaunchAsync(LaunchTarget.StorageSenseSettings, cts.Token);
        Assert.Equal(LaunchStatus.Failed, cancelled.Status);
        Assert.Equal(ErrorCategory.Cancelled, cancelled.ErrorCategory);
    }

    [Fact]
    public void TrustedTargets_UseFixedSettingsUrisAndTrustedExecutableNames()
    {
        Assert.Equal("ms-settings:storagesense", TrustedTargets.SettingsUri(LaunchTarget.StorageSenseSettings));
        Assert.Equal("ms-settings:storagepolicies", TrustedTargets.SettingsUri(LaunchTarget.StoragePoliciesSettings));
        Assert.Equal("ms-settings:appsfeatures", TrustedTargets.SettingsUri(LaunchTarget.AppsFeaturesSettings));
        Assert.Null(TrustedTargets.ExecutableFileName(LaunchTarget.AppsFeaturesSettings));
        Assert.Equal("ms-settings:startupapps", TrustedTargets.SettingsUri(LaunchTarget.StartupAppsSettings));
        Assert.Null(TrustedTargets.SettingsUri(LaunchTarget.DiskCleanup));
        Assert.Null(TrustedTargets.SettingsUri(LaunchTarget.RecycleBin));

        Assert.Equal("cleanmgr.exe", TrustedTargets.ExecutableFileName(LaunchTarget.DiskCleanup));
        Assert.Equal("Taskmgr.exe", TrustedTargets.ExecutableFileName(LaunchTarget.TaskManager));
        Assert.Null(TrustedTargets.ExecutableFileName(LaunchTarget.StartupAppsSettings));
        Assert.Null(TrustedTargets.ExecutableFileName((LaunchTarget)12345));

        Assert.Equal("shell:RecycleBinFolder", TrustedTargets.RecycleBinShellArgument);

        var systemDirectory = Environment.SystemDirectory;
        Assert.True(Path.IsPathFullyQualified(systemDirectory));

        var resolvedCleanup = TrustedTargets.ResolveSystemExecutable(LaunchTarget.DiskCleanup);
        if (resolvedCleanup is not null)
        {
            Assert.StartsWith(systemDirectory, resolvedCleanup, StringComparison.OrdinalIgnoreCase);
        }

        var resolvedTaskManager = TrustedTargets.ResolveSystemExecutable(LaunchTarget.TaskManager);
        if (resolvedTaskManager is not null)
        {
            Assert.StartsWith(systemDirectory, resolvedTaskManager, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(resolvedTaskManager));
        }

        var explorer = TrustedTargets.ResolveExplorerExecutable();
        Assert.NotNull(explorer);
        Assert.True(File.Exists(explorer));
        Assert.EndsWith("explorer.exe", explorer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WindowsMemoryProvider_ReturnsPlausibleTotalAndAvailable()
    {
        var provider = new WindowsMemoryInfoProvider();

        var measurement = await provider.GetMemoryAsync(CancellationToken.None);

        Assert.NotNull(measurement.TotalBytes);
        Assert.True(measurement.TotalBytes > 0);
        Assert.NotNull(measurement.AvailableBytes);
        Assert.InRange(measurement.AvailableBytes!.Value, 0, measurement.TotalBytes!.Value);
        Assert.NotNull(measurement.UsedBytes);
        Assert.Equal(measurement.TotalBytes - measurement.AvailableBytes, measurement.UsedBytes);
    }

    [Fact]
    public async Task WindowsDriveProvider_ReturnsFixedDrivesWithGuardedValues()
    {
        var provider = new WindowsDriveInfoProvider();

        var drives = await provider.GetDrivesAsync(CancellationToken.None);

        Assert.All(drives, drive =>
        {
            Assert.False(string.IsNullOrWhiteSpace(drive.Name));
            if (drive.TotalBytes is { } total)
            {
                Assert.True(total > 0);
                Assert.NotNull(drive.FreeBytes);
                Assert.InRange(drive.FreeBytes!.Value, 0, total);
            }
        });
    }

    private static void WaitWithDispatcher(Task task, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            PumpDispatcher();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, $"{description} timed out.");
        task.GetAwaiter().GetResult();
    }

    private static T? FindVisualChildByName<T>(DependencyObject parent, string name)
        where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            var nested = FindVisualChildByName<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static List<T> FindVisualChildren<T>(DependencyObject parent)
        where T : DependencyObject
    {
        var results = new List<T>();
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                results.Add(match);
            }

            results.AddRange(FindVisualChildren<T>(child));
        }

        return results;
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class GatedContentStream : IStorageContentStream
    {
        private readonly MemoryStream _inner;
        private readonly GatedStream _stream;

        public GatedContentStream(Task gate, byte[] content)
        {
            _inner = new MemoryStream(content, writable: false);
            _stream = new GatedStream(_inner, gate);
        }

        public Stream Content => _stream;

        public void VerifyUnchanged()
        {
        }

        public void Dispose()
        {
            _inner.Dispose();
        }
    }

    private sealed class GatedStream : Stream
    {
        private readonly Stream _inner;
        private readonly Task _gate;

        public GatedStream(Stream inner, Task gate)
        {
            _inner = inner;
            _gate = gate;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_gate.IsCompleted)
            {
                return _inner.ReadAsync(buffer, cancellationToken);
            }

            return WaitAndReadAsync(buffer, cancellationToken);
        }

        private async ValueTask<int> WaitAndReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _gate.GetAwaiter().GetResult();
            return _inner.Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new InvalidOperationException();
        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException();
    }
}
