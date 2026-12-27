using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
/// Windows UI keyboard and accessibility smoke checks. The tests run the real WPF
/// window with fake services and synthetic scan data, and inject Windows keyboard
/// messages through the window message queue. No user file, app, registry key or
/// external process is touched.
/// </summary>
[Collection(nameof(WpfUiTestHost))]
public sealed class KeyboardAccessibilityTests
{
    [Fact]
    public void KeyboardNavigation_FocusVisuals_F6_PageShortcuts_AndTabOrder_UseKeyInput()
    {
        WpfUiTestHost.Run(RunKeyboardNavigationChecks, TimeSpan.FromSeconds(120));
    }

    [Fact]
    public void EscapeKey_CancelsOnlyTheSelectedPageOperation_AndIsIdleElsewhere()
    {
        WpfUiTestHost.Run(RunEscapeChecks, TimeSpan.FromSeconds(120));
    }

    [Fact]
    public void AccessibleNamesAndRoles_ForPrimaryControls_AreLocalisedInEnglishAndFrench()
    {
        WpfUiTestHost.Run(RunAccessibilityChecks, TimeSpan.FromSeconds(120));
    }

    private static void RunKeyboardNavigationChecks()
    {
        using var fixture = new UiFixture();
        fixture.Show();
        fixture.WaitUntil(() => !fixture.ViewModel.Home.IsScanning, "initial Quick Scan");
        var window = fixture.Window;
        var viewModel = fixture.ViewModel;
        var navList = FindVisualChildByName<ListBox>(window, "NavList")!;
        var contentScroller = FindVisualChildByName<ScrollViewer>(window, "ContentScroller")!;
        var localization = fixture.Localization;

        // Initial focus lands in the navigation rail and has the system focus visual.
        fixture.WaitUntil(() => navList.IsKeyboardFocusWithin, "initial navigation focus");
        Assert.Same(navList, Keyboard.FocusedElement);
        Assert.NotNull(navList.FocusVisualStyle);

        // F6 moves to the first visible, enabled control in page content and back.
        fixture.SendKey(window, Key.F6);
        fixture.WaitUntil(() => contentScroller.IsKeyboardFocusWithin, "F6 to content");
        var focusedContent = Assert.IsAssignableFrom<Control>(Keyboard.FocusedElement);
        Assert.True(focusedContent.IsVisible);
        Assert.True(focusedContent.IsEnabled);
        Assert.NotNull(focusedContent.FocusVisualStyle);
        Assert.True(focusedContent.Focusable);
        Assert.True(focusedContent.IsTabStop);
        fixture.SendKey(window, Key.F6);
        fixture.WaitUntil(() => navList.IsKeyboardFocusWithin, "F6 to navigation");

        // Ctrl+Page Down / Up navigate and wrap without starting work or changing state.
        var settingsBefore = fixture.SettingsStore.Settings;
        fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Storage), "Ctrl+PageDown to Storage");
        Assert.True(navList.IsKeyboardFocusWithin);
        Assert.False(viewModel.Storage.HasResult);
        Assert.Equal(0, fixture.StorageFileSystem.EnumerateCallCount);
        Assert.Equal(0, fixture.InstalledSoftwareReader.CallCount);
        Assert.Empty(fixture.ActivityStore.Records);
        Assert.Empty(fixture.Launcher.Calls);

        foreach (var expectedPage in new PageViewModel[]
                 {
                     viewModel.AppsMemory,
                     viewModel.Browsers,
                     viewModel.Activity,
                     viewModel.Home,
                 })
        {
            fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
            fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, expectedPage), $"Ctrl+PageDown to {expectedPage.NavTitle}");
            Assert.True(navList.IsKeyboardFocusWithin);
        }

        Assert.False(viewModel.AppsMemory.HasSoftwareResult);
        Assert.Equal(0, fixture.InstalledSoftwareReader.CallCount);
        Assert.Equal(0, fixture.StorageFileSystem.EnumerateCallCount);
        Assert.Empty(fixture.Clipboard.Texts);
        Assert.Equal(settingsBefore, fixture.SettingsStore.Settings);
        Assert.Empty(fixture.ActivityStore.Records);
        Assert.Empty(fixture.Launcher.Calls);

        fixture.SendKey(window, Key.PageUp, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Activity), "Ctrl+PageUp wrap to Activity");
        fixture.ActivityStore.Records.Add(new ActivityRecord(
            Guid.NewGuid(),
            fixture.Clock.UtcNow.AddHours(-1),
            MaintenanceActionId.OpenTaskManager,
            ActivityOutcome.OpenedTool,
            ErrorCategory.None));
        WaitWithDispatcher(viewModel.Activity.LoadAsync(), "seed activity history for tab order");
        fixture.Pump();

        // A page change from content restores focus to the new page's first control.
        fixture.SendKey(window, Key.F6);
        fixture.WaitUntil(() => contentScroller.IsKeyboardFocusWithin, "F6 to Activity content");
        Assert.IsType<ComboBox>(Keyboard.FocusedElement);
        fixture.SendKey(window, Key.PageUp, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Browsers), "Ctrl+PageUp from content");
        fixture.WaitUntil(() => contentScroller.IsKeyboardFocusWithin, "focus restored on Browsers");
        var browserFocus = Assert.IsAssignableFrom<Control>(Keyboard.FocusedElement);
        Assert.True(browserFocus.IsVisible);
        Assert.True(browserFocus.IsEnabled);
        Assert.NotNull(browserFocus.FocusVisualStyle);

        fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Activity), "Ctrl+PageDown back to Activity");
        fixture.WaitUntil(
            () => contentScroller.IsKeyboardFocusWithin && Keyboard.FocusedElement is ComboBox,
            "focus restored on Activity language selector");

        fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Home), "Ctrl+PageDown to Home from content");
        fixture.WaitUntil(
            () => contentScroller.IsKeyboardFocusWithin && Keyboard.FocusedElement is Button,
            "focus restored on Home first button");
        var homeButton = Assert.IsType<Button>(Keyboard.FocusedElement);
        Assert.Equal(localization.Current.CommonRefresh, homeButton.Content?.ToString());
        Assert.NotNull(homeButton.FocusVisualStyle);

        fixture.SendKey(window, Key.PageUp, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Activity), "Ctrl+PageUp wrap to Activity from content");
        fixture.WaitUntil(
            () => contentScroller.IsKeyboardFocusWithin && Keyboard.FocusedElement is ComboBox,
            "focus restored on Activity after wrap");

        // Tab moves through the Activity controls in visual order.
        fixture.SendKey(window, Key.Tab);
        fixture.WaitUntil(
            () => Keyboard.FocusedElement is Button button && ReferenceEquals(button.Command, viewModel.Activity.SaveDiagnosticReportCommand),
            "Tab to Save diagnostic summary");
        var saveButton = Assert.IsType<Button>(Keyboard.FocusedElement);
        Assert.NotNull(saveButton.FocusVisualStyle);

        fixture.SendKey(window, Key.Tab);
        fixture.WaitUntil(
            () => Keyboard.FocusedElement is ComboBox combo && ReferenceEquals(combo, FindVisualChildByName<ComboBox>(window, "ActivityRetentionComboBox")),
            "Tab to History retention");
        var retentionCombo = Assert.IsType<ComboBox>(Keyboard.FocusedElement);
        Assert.NotNull(retentionCombo.FocusVisualStyle);

        fixture.SendKey(window, Key.Tab);
        fixture.WaitUntil(
            () => Keyboard.FocusedElement is Button button && button.Content?.ToString() == localization.Current.ActivityClearHistory,
            "Tab to Clear history");
        var clearHistoryButton = Assert.IsType<Button>(Keyboard.FocusedElement);
        Assert.NotNull(clearHistoryButton.FocusVisualStyle);
        fixture.SendKey(window, Key.Space);
        fixture.WaitUntil(() => viewModel.Activity.IsEmpty, "Space activates Clear history");
        Assert.Empty(fixture.ActivityStore.Records);

        // Actual Space key activation runs an explicit Storage action through the UI.
        viewModel.SelectedPage = viewModel.Storage;
        fixture.Pump();
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick for keyboard activation");
        fixture.Pump();
        var startScanButton = Assert.Single(
            FindVisualChildren<Button>(window),
            button => button.Content?.ToString() == localization.Current.FolderStartScan);
        Assert.NotNull(startScanButton.FocusVisualStyle);
        Assert.True(startScanButton.Focus());
        fixture.Pump();
        Assert.True(startScanButton.IsKeyboardFocused);
        fixture.SendKey(window, Key.Space);
        fixture.WaitUntil(() => viewModel.Storage.HasResult && !viewModel.Storage.IsScanning, "Space activates Start scan");
        Assert.StartsWith(localization.Current.FolderOutcomeComplete, viewModel.Storage.OutcomeText);
        Assert.Empty(fixture.ActivityStore.Records);
        Assert.Empty(fixture.Launcher.Calls);

        fixture.Close();
        Assert.False(window.IsLoaded);
    }

    private static void RunEscapeChecks()
    {
        using var fixture = new UiFixture();
        var window = fixture.Window;
        var viewModel = fixture.ViewModel;
        var localization = fixture.Localization;

        // Quick Scan starts on launch. Esc cancels the active operation and keeps the app open.
        var homeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var homeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Memory.Handler = async token =>
        {
            homeStarted.TrySetResult();
            await homeGate.Task.WaitAsync(token);
            return new MemoryMeasurement(16L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024);
        };
        fixture.Show();
        WaitWithDispatcher(homeStarted.Task, "startup Quick Scan start");
        fixture.WaitUntil(() => viewModel.Home.IsScanning, "Quick Scan active");
        fixture.SendKey(window, Key.Escape);
        fixture.WaitUntil(() => !viewModel.Home.IsScanning, "Esc cancels Quick Scan");
        Assert.Equal(localization.Current.HomeScanCancelled, viewModel.Home.SummaryText);
        Assert.True(window.IsLoaded);
        homeGate.TrySetResult();
        fixture.Memory.Handler = _ => Task.FromResult(new MemoryMeasurement(16L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024));

        // Idle Esc in text fields does nothing: no close, no text edit, no focus loss.
        viewModel.SelectedPage = viewModel.Storage;
        fixture.Pump();
        var exclusionsBox = FindVisualChildByName<TextBox>(window, "ExclusionsTextBox")!;
        Assert.True(exclusionsBox.Focus());
        fixture.Pump();
        exclusionsBox.Text = "skip.txt";
        fixture.Pump();
        Assert.True(exclusionsBox.IsKeyboardFocused);
        fixture.SendKey(window, Key.Escape);
        fixture.Pump();
        Assert.True(exclusionsBox.IsKeyboardFocused);
        Assert.Equal("skip.txt", exclusionsBox.Text);
        Assert.True(window.IsLoaded);
        exclusionsBox.Text = string.Empty;
        fixture.Pump();

        viewModel.SelectedPage = viewModel.Browsers;
        fixture.Pump();
        var addressBox = Assert.Single(
            FindVisualChildren<TextBox>(window),
            box => box.Text == "edge://extensions");
        Assert.True(addressBox.Focus());
        fixture.Pump();
        var addressBefore = addressBox.Text;
        fixture.SendKey(window, Key.Escape);
        fixture.Pump();
        Assert.True(addressBox.IsKeyboardFocused);
        Assert.Equal(addressBefore, addressBox.Text);
        Assert.True(window.IsLoaded);
        Assert.Empty(fixture.Clipboard.Texts);
        Assert.Empty(fixture.Launcher.Calls);
        Assert.Empty(fixture.ActivityStore.Records);

        // A hidden operation on another page is not cancelled by Esc on the selected page.
        viewModel.SelectedPage = viewModel.Storage;
        fixture.Pump();
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick for scan cancellation");
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.StorageFileSystem.EnumerateHandler = (_, token) =>
        {
            scanStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return fixture.StorageFileSystem.Directories[UiFixture.DocumentRoot];
        };
        var storageScan = viewModel.Storage.StartScanAsync();
        WaitWithDispatcher(scanStarted.Task, "folder scan start");
        fixture.WaitUntil(() => viewModel.Storage.IsScanning, "folder scan active");

        fixture.SendKey(window, Key.PageUp, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Home), "navigate to idle Home");
        fixture.SendKey(window, Key.Escape);
        fixture.Pump();
        Thread.Sleep(80);
        fixture.Pump();
        Assert.True(viewModel.Storage.IsScanning);
        Assert.False(storageScan.IsCompleted);
        Assert.True(window.IsLoaded);

        fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.Storage), "return to active Storage page");
        Assert.True(viewModel.Storage.CancelScanCommand.CanExecute(null));
        fixture.SendKey(window, Key.Escape);
        WaitWithDispatcher(storageScan, "Esc cancels folder scan");
        fixture.StorageFileSystem.EnumerateHandler = null;
        fixture.WaitUntil(() => !viewModel.Storage.IsScanning, "folder scan idle");
        Assert.Equal(localization.Current.FolderOutcomeCancelled, viewModel.Storage.OutcomeText);
        fixture.Pump();

        // Idle Esc in a filter box does not change text or close the window.
        var filterBox = Assert.Single(
            FindVisualChildren<TextBox>(window),
            box => AutomationProperties.GetName(box) == localization.Current.FolderFilterExtensions);
        Assert.True(filterBox.Focus());
        fixture.Pump();
        filterBox.Text = ".txt";
        fixture.Pump();
        fixture.SendKey(window, Key.Escape);
        fixture.Pump();
        Assert.True(filterBox.IsKeyboardFocused);
        Assert.Equal(".txt", filterBox.Text);
        Assert.True(window.IsLoaded);
        filterBox.Text = string.Empty;
        fixture.Pump();

        // Esc cancels duplicate discovery.
        var duplicateStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.StorageFileSystem.EnumerateHandler = (_, token) =>
        {
            duplicateStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return fixture.StorageFileSystem.Directories[UiFixture.DocumentRoot];
        };
        var duplicateTask = viewModel.Storage.FindDuplicatesAsync();
        WaitWithDispatcher(duplicateStarted.Task, "duplicate search start");
        fixture.WaitUntil(() => viewModel.Storage.IsDiscoveringDuplicates, "duplicate search active");
        fixture.SendKey(window, Key.Escape);
        WaitWithDispatcher(duplicateTask, "Esc cancels duplicate search");
        fixture.StorageFileSystem.EnumerateHandler = null;
        fixture.WaitUntil(() => !viewModel.Storage.IsDiscoveringDuplicates, "duplicate search idle");
        Assert.Equal(localization.Current.FolderDuplicateOutcomeCancelled, viewModel.Storage.DuplicateOutcomeText);
        fixture.Pump();

        // Esc cancels the read-only proposal check and restores proposal editing.
        WaitWithDispatcher(viewModel.Storage.FindDuplicatesAsync(), "complete duplicate search");
        fixture.Pump();
        var copyRow = Assert.Single(viewModel.Storage.DuplicateRows, row => row.FullPath == UiFixture.CopyPath);
        copyRow.IsProposedCandidate = true;
        fixture.Pump();
        Assert.True(viewModel.Storage.CanEditDuplicatePlan);
        var checkStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.StorageFileSystem.ContentOpenHandler = (_, _, _) =>
        {
            checkStarted.TrySetResult();
            return new GatedContentStream(checkGate.Task, UiFixture.ReportContent);
        };
        var checkTask = viewModel.Storage.CheckProposalAsync();
        WaitWithDispatcher(checkStarted.Task, "proposal check start");
        fixture.WaitUntil(() => viewModel.Storage.IsRevalidating, "proposal check active");
        fixture.SendKey(window, Key.Escape);
        WaitWithDispatcher(checkTask, "Esc cancels proposal check");
        checkGate.TrySetResult();
        fixture.StorageFileSystem.ContentOpenHandler = null;
        fixture.WaitUntil(() => !viewModel.Storage.IsRevalidating, "proposal check idle");
        fixture.Pump();
        Assert.Equal(localization.Current.FolderDuplicateRevalidationOutcomeCancelled, viewModel.Storage.RevalidationOutcomeText);
        Assert.True(viewModel.Storage.CanEditDuplicatePlan);
        Assert.True(copyRow.IsProposedCandidate);

        // Esc cancels the installed-application listing on Apps and memory.
        fixture.SendKey(window, Key.PageDown, ModifierKeys.Control);
        fixture.WaitUntil(() => ReferenceEquals(viewModel.SelectedPage, viewModel.AppsMemory), "navigate to Apps and memory");
        var softwareStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.InstalledSoftwareReader.Handler = token =>
        {
            softwareStarted.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return new InstalledSoftwareReadResult([], []);
        };
        var softwareTask = viewModel.AppsMemory.LoadInstalledSoftwareAsync();
        WaitWithDispatcher(softwareStarted.Task, "installed software start");
        fixture.WaitUntil(() => viewModel.AppsMemory.IsLoadingSoftware, "installed software active");
        fixture.SendKey(window, Key.Escape);
        WaitWithDispatcher(softwareTask, "Esc cancels installed software listing");
        fixture.InstalledSoftwareReader.Handler = null;
        fixture.WaitUntil(() => !viewModel.AppsMemory.IsLoadingSoftware, "installed software idle");
        Assert.Equal(localization.Current.SoftwareOutcomeCancelled, viewModel.AppsMemory.SoftwareOutcomeText);
        Assert.True(window.IsLoaded);
        Assert.Empty(fixture.Launcher.Calls);
        Assert.Empty(fixture.ActivityStore.Records);

        fixture.Close();
    }

    private static void RunAccessibilityChecks()
    {
        using var fixture = new UiFixture();
        fixture.Show();
        fixture.WaitUntil(() => !fixture.ViewModel.Home.IsScanning, "initial Quick Scan");
        var viewModel = fixture.ViewModel;
        var localization = fixture.Localization;

        // Seed synthetic results so grids, proposal controls and filters are present.
        viewModel.SelectedPage = viewModel.Storage;
        fixture.Pump();
        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick for accessibility");
        WaitWithDispatcher(viewModel.Storage.StartScanAsync(), "folder scan for accessibility");
        WaitWithDispatcher(viewModel.Storage.FindDuplicatesAsync(), "duplicate search for accessibility");
        fixture.Pump();
        var copyRow = Assert.Single(viewModel.Storage.DuplicateRows, row => row.FullPath == UiFixture.CopyPath);
        copyRow.IsProposedCandidate = true;
        fixture.Pump();
        viewModel.SelectedPage = viewModel.AppsMemory;
        fixture.Pump();
        WaitWithDispatcher(viewModel.AppsMemory.LoadInstalledSoftwareAsync(), "installed software for accessibility");
        fixture.Pump();

        AssertPrimaryAccessibleNamesAndRoles(fixture);

        localization.SetLanguagePreference("fr");
        fixture.Pump();
        AssertPrimaryAccessibleNamesAndRoles(fixture);

        fixture.Close();
    }

    private static void AssertPrimaryAccessibleNamesAndRoles(UiFixture fixture)
    {
        var window = fixture.Window;
        var viewModel = fixture.ViewModel;
        var t = fixture.Localization.Current;

        var navList = FindVisualChildByName<ListBox>(window, "NavList")!;
        AssertAccessible(navList, AutomationControlType.List, t.NavNavigationList);
        for (var index = 0; index < viewModel.Pages.Count; index++)
        {
            window.UpdateLayout();
            fixture.Pump();
            var item = Assert.IsType<ListBoxItem>(navList.ItemContainerGenerator.ContainerFromIndex(index));
            AssertAccessible(item, AutomationControlType.ListItem, viewModel.Pages[index].NavTitle);
        }

        viewModel.SelectedPage = viewModel.Home;
        fixture.Pump();
        window.UpdateLayout();
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.CommonRefresh),
            AutomationControlType.Button,
            t.CommonRefresh);

        viewModel.SelectedPage = viewModel.Storage;
        fixture.Pump();
        window.UpdateLayout();
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.FolderPickFolder),
            AutomationControlType.Button,
            t.FolderPickFolder);
        AssertAccessible(
            FindVisualChildByName<TextBox>(window, "ExclusionsTextBox")!,
            AutomationControlType.Edit,
            t.FolderExclusionsLabel);
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.FolderStartScan),
            AutomationControlType.Button,
            t.FolderStartScan);
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.FolderFindDuplicates),
            AutomationControlType.Button,
            t.FolderFindDuplicates);
        AssertAccessible(FindVisualChildByName<DataGrid>(window, "ResultsGrid")!, AutomationControlType.DataGrid, t.FolderResultsHeading);
        AssertAccessible(FindVisualChildByName<DataGrid>(window, "DuplicateGrid")!, AutomationControlType.DataGrid, t.FolderDuplicateGroupsHeading);
        AssertAccessible(
            FindVisualChildByName<Button>(window, "CheckProposalButton")!,
            AutomationControlType.Button,
            t.FolderDuplicateRevalidationCheckButton);
        AssertAccessible(
            FindVisualChildByName<Button>(window, "ShowDuplicateInExplorerButton")!,
            AutomationControlType.Button,
            t.FolderDuplicateExplorerButtonName);
        AssertAccessible(
            Assert.Single(FindVisualChildren<TextBox>(window), box => AutomationProperties.GetName(box) == t.FolderFilterExtensions),
            AutomationControlType.Edit,
            t.FolderFilterExtensions);
        var proposalBox = Assert.Single(
            FindVisualChildren<CheckBox>(window),
            box => box.DataContext is DuplicateMemberRow row && row.FullPath == UiFixture.CopyPath);
        var proposalRow = Assert.IsType<DuplicateMemberRow>(proposalBox.DataContext);
        AssertAccessible(proposalBox, AutomationControlType.CheckBox, proposalRow.ProposalCheckboxName);
        Assert.Contains(proposalRow.FullPath, proposalRow.ProposalCheckboxName, StringComparison.Ordinal);

        viewModel.SelectedPage = viewModel.AppsMemory;
        fixture.Pump();
        window.UpdateLayout();
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.SoftwareLoadButton),
            AutomationControlType.Button,
            t.SoftwareLoadButton);
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.AppsMemoryTopProcessesButton),
            AutomationControlType.Button,
            t.AppsMemoryTopProcessesButton);
        AssertAccessible(
            FindVisualChildByName<DataGrid>(window, "InstalledSoftwareGrid")!,
            AutomationControlType.DataGrid,
            t.SoftwareResultsHeading);

        viewModel.SelectedPage = viewModel.Browsers;
        fixture.Pump();
        window.UpdateLayout();
        var edgeCard = Assert.Single(viewModel.Browsers.Cards, card => card.Guide.Id == "edge");
        var edgeCopyButton = Assert.Single(
            FindVisualChildren<Button>(window),
            button => button.Command == edgeCard.CopyCommand);
        AssertAccessible(edgeCopyButton, AutomationControlType.Button, edgeCard.CopyButtonName);
        var edgeCacheButton = Assert.Single(
            FindVisualChildren<Button>(window),
            button => button.Command == edgeCard.CacheCopyCommand);
        AssertAccessible(edgeCacheButton, AutomationControlType.Button, edgeCard.CacheCopyButtonName);
        var edgeAddressBox = Assert.Single(
            FindVisualChildren<TextBox>(window),
            box => box.Text == edgeCard.InternalAddress);
        AssertAccessible(edgeAddressBox, AutomationControlType.Edit, edgeCard.AddressLabel);
        var edgeCacheBox = Assert.Single(
            FindVisualChildren<TextBox>(window),
            box => box.Text == edgeCard.CacheInternalAddress);
        AssertAccessible(edgeCacheBox, AutomationControlType.Edit, edgeCard.CacheAddressLabel);

        viewModel.SelectedPage = viewModel.Activity;
        fixture.Pump();
        window.UpdateLayout();
        var activityCombos = FindVisualChildren<ComboBox>(window);
        var languageCombo = Assert.Single(activityCombos, combo => combo.SelectedItem is LanguageOption);
        AssertAccessible(languageCombo, AutomationControlType.ComboBox, t.ActivityLanguageLabel);
        AssertAccessible(
            FindVisualChildByName<Button>(window, "SaveDiagnosticReportButton")!,
            AutomationControlType.Button,
            t.ActivitySaveDiagnostic);
        AssertAccessible(
            FindVisualChildByName<ComboBox>(window, "ActivityRetentionComboBox")!,
            AutomationControlType.ComboBox,
            t.ActivityRetentionLabel);
        AssertAccessible(
            Assert.Single(FindVisualChildren<Button>(window), button => button.Content?.ToString() == t.ActivityClearHistory),
            AutomationControlType.Button,
            t.ActivityClearHistory);

    }

    private static void AssertAccessible(FrameworkElement element, AutomationControlType expectedType, string expectedName)
    {
        Assert.True(element.IsVisible, $"Control '{expectedName}' is not visible.");
        var peer = UIElementAutomationPeer.CreatePeerForElement(element);
        Assert.NotNull(peer);
        Assert.Equal(expectedType, peer!.GetAutomationControlType());
        Assert.Equal(expectedName, peer.GetName());
        Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
    }

    private sealed class UiFixture : IDisposable
    {
        public const string DocumentRoot = "C:\\Users\\Test\\Documents";
        public const string ReportPath = "C:\\Users\\Test\\Documents\\report.txt";
        public const string CopyPath = "C:\\Users\\Test\\Documents\\copy.txt";
        public const string UniquePath = "C:\\Users\\Test\\Documents\\unique.txt";
        public static readonly byte[] ReportContent = Enumerable.Repeat((byte)7, 1234).ToArray();

        public UiFixture()
        {
            Localization.SetLanguagePreference("en-GB");
            StorageFileSystem.AddFolder(DocumentRoot);
            StorageFileSystem.AddFile(ReportPath, 1234, 4096, identity: new FileIdentity(1, 0, 1));
            StorageFileSystem.AddFile(CopyPath, 1234, 4096, identity: new FileIdentity(1, 0, 2));
            StorageFileSystem.AddFile(UniquePath, 10, 10, identity: new FileIdentity(1, 0, 3));
            StorageFileSystem.SetContent(ReportPath, ReportContent);
            StorageFileSystem.SetContent(CopyPath, ReportContent.ToArray());
            StorageFileSystem.SetContent(UniquePath, Enumerable.Repeat((byte)9, 10).ToArray());
            FolderPicker.NextFolder = DocumentRoot;
            InstalledSoftwareReader.Result = new InstalledSoftwareReadResult(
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
                ],
                []);

            var dashboard = new DashboardService(Clock, new FakeDriveInfoProvider(), Memory);
            var actions = new MaintenanceActionService(Launcher, ActivityStore, Clock);
            var folderScope = new FolderScopeService(StorageFileSystem);
            var storageAnalysis = new StorageAnalysisService(StorageFileSystem, Clock);
            var duplicateDiscovery = new DuplicateDiscoveryService(
                StorageFileSystem,
                storageAnalysis,
                StorageFileSystem,
                HashProvider,
                Clock);
            var duplicateRevalidation = new DuplicateProposalRevalidationService(
                StorageFileSystem,
                storageAnalysis,
                StorageFileSystem,
                Clock);
            var installedSoftware = new InstalledSoftwareService(InstalledSoftwareReader, Clock);
            ViewModel = new MainViewModel(
                Localization,
                SettingsStore,
                ActivityStore,
                dashboard,
                actions,
                Memory,
                new FakeProcessUsageProvider(),
                installedSoftware,
                folderScope,
                storageAnalysis,
                duplicateDiscovery,
                duplicateRevalidation,
                FolderPicker,
                FolderPresenter,
                Clipboard,
                ReportSaveBoundary,
                Clock);
            Window = new MainWindow { DataContext = ViewModel };
        }

        public LocalizationService Localization { get; } = new();
        public InMemorySettingsStore SettingsStore { get; } = new();
        public InMemoryActivityStore ActivityStore { get; } = new();
        public FakeClock Clock { get; } = new();
        public FakeMemoryInfoProvider Memory { get; } = new();
        public FakePlatformLauncher Launcher { get; } = new();
        public FakeStorageFileSystem StorageFileSystem { get; } = new()
        {
            RootProbe = new StorageRootProbe(true, true, StorageLocationKind.FixedDrive, false, false, false),
        };
        public FakeFileHashProvider HashProvider { get; } = new();
        public FakeFolderPicker FolderPicker { get; } = new();
        public FakeFolderPresenter FolderPresenter { get; } = new();
        public FakeClipboard Clipboard { get; } = new();
        public FakeDiagnosticReportSaveBoundary ReportSaveBoundary { get; } = new();
        public FakeInstalledSoftwareReader InstalledSoftwareReader { get; } = new();
        public MainViewModel ViewModel { get; }
        public MainWindow Window { get; }

        public void Show()
        {
            Window.Show();
            Pump();
            Window.UpdateLayout();
        }

        public void Close()
        {
            if (Window.IsLoaded)
            {
                Window.Close();
            }

            Pump();
        }

        public void Dispose()
        {
            Close();
            ViewModel.Dispose();
        }

        public void Pump() => PumpDispatcher();

        public void WaitUntil(Func<bool> condition, string description)
        {
            WaitUntil(condition, description, TimeSpan.FromSeconds(20));
        }

        public void WaitUntil(Func<bool> condition, string description, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException($"{description} timed out.");
                }

                Pump();
                Thread.Sleep(5);
            }

            Pump();
        }

        public void SendKey(Window window, Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            EnsureForeground(window);
            WindowsKeyboard.Send(key, modifiers);
        }

        private static void EnsureForeground(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("The WPF window has no native handle.");
            }

            window.Activate();
            SetForegroundWindow(handle);
            PumpDispatcher();
        }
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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static class WindowsKeyboard
    {
        private const uint InputKeyboard = 1;
        private const uint KeyEventExtended = 0x0001;
        private const uint KeyEventKeyUp = 0x0002;
        private const ushort VirtualKeyControl = 0xA2;
        private const ushort VirtualKeyShift = 0xA0;
        private const ushort VirtualKeyMenu = 0xA4;

        public static void Send(Key key, ModifierKeys modifiers)
        {
            // WPF evaluates KeyBinding modifiers from the live keyboard state when it
            // processes the key message. Hold each modifier until that state is visible,
            // then release it only after the key has been processed.
            if (modifiers.HasFlag(ModifierKeys.Control))
            {
                SendOne(VirtualKeyControl, keyUp: false);
                WaitForModifier(ModifierKeys.Control, pressed: true);
            }

            if (modifiers.HasFlag(ModifierKeys.Shift))
            {
                SendOne(VirtualKeyShift, keyUp: false);
                WaitForModifier(ModifierKeys.Shift, pressed: true);
            }

            if (modifiers.HasFlag(ModifierKeys.Alt))
            {
                SendOne(VirtualKeyMenu, keyUp: false);
                WaitForModifier(ModifierKeys.Alt, pressed: true);
            }

            var virtualKey = (ushort)KeyInterop.VirtualKeyFromKey(key);
            SendOne(virtualKey, keyUp: false);
            SendOne(virtualKey, keyUp: true);

            if (modifiers.HasFlag(ModifierKeys.Alt))
            {
                SendOne(VirtualKeyMenu, keyUp: true);
                WaitForModifier(ModifierKeys.Alt, pressed: false);
            }

            if (modifiers.HasFlag(ModifierKeys.Shift))
            {
                SendOne(VirtualKeyShift, keyUp: true);
                WaitForModifier(ModifierKeys.Shift, pressed: false);
            }

            if (modifiers.HasFlag(ModifierKeys.Control))
            {
                SendOne(VirtualKeyControl, keyUp: true);
                WaitForModifier(ModifierKeys.Control, pressed: false);
            }
        }

        private static void SendOne(ushort virtualKey, bool keyUp)
        {
            var input = new INPUT
            {
                Type = InputKeyboard,
                Union = new InputUnion
                {
                    Keyboard = new KEYBDINPUT
                    {
                        VirtualKey = virtualKey,
                        ScanCode = (ushort)MapVirtualKey(virtualKey, 0),
                        Flags = (keyUp ? KeyEventKeyUp : 0) | (IsExtendedKey(virtualKey) ? KeyEventExtended : 0),
                        Time = 0,
                        ExtraInfo = IntPtr.Zero,
                    },
                },
            };
            var sent = SendInput(1, [input], Marshal.SizeOf<INPUT>());
            Assert.True(
                sent == 1,
                $"SendInput sent {sent} of 1 keyboard event for virtual key {virtualKey}; Win32 error {Marshal.GetLastWin32Error()}.");
            PumpDispatcher();
            Thread.Sleep(15);
            PumpDispatcher();
        }

        private static void WaitForModifier(ModifierKeys modifier, bool pressed)
        {
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (Keyboard.Modifiers.HasFlag(modifier) != pressed && DateTime.UtcNow < deadline)
            {
                PumpDispatcher();
                Thread.Sleep(10);
            }

            Assert.Equal(pressed, Keyboard.Modifiers.HasFlag(modifier));
        }

        private static bool IsExtendedKey(ushort virtualKey) =>
            virtualKey is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E;

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint code, uint mapType);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint Type;
            public InputUnion Union;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT Mouse;

            [FieldOffset(0)]
            public KEYBDINPUT Keyboard;

            [FieldOffset(0)]
            public HARDWAREINPUT Hardware;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int X;
            public int Y;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort VirtualKey;
            public ushort ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint Message;
            public ushort ParameterLow;
            public ushort ParameterHigh;
        }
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
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
