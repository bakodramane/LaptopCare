using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
/// Automated WPF layout and contrast-readiness checks. They use the real window,
/// fake services and synthetic data only. They do not render on an interactive
/// desktop, enable a real high-contrast theme, change DPI or use a screen reader.
/// </summary>
[Collection(nameof(WpfUiTestHost))]
public sealed class LayoutContrastTests
{
    private static readonly (double Width, double Height, string Name)[] WindowSizes =
    [
        (640, 320, "minimum 640x320"),
        (683, 344, "200% scaled laptop 683x344"),
        (1024, 768, "desktop 1024x768"),
    ];

    [Fact]
    public void EveryPage_AtRequiredWindowSizes_InEnglishAndFrench_StaysInBoundsAndReachable()
    {
        WpfUiTestHost.Run(RunPageLayoutMatrix, TimeSpan.FromSeconds(240));
    }

    [Fact]
    public void FrenchCards_UsageSummary_Activity_Browsers_StorageAndInventory_RenderWithoutClipping()
    {
        WpfUiTestHost.Run(RunFrenchCardsChecks, TimeSpan.FromSeconds(180));
    }

    [Fact]
    public void AppResourcesAndWindow_KeepFocusVisualsAndScrollableContentView()
    {
        WpfUiTestHost.Run(RunStyleChecks, TimeSpan.FromSeconds(120));
    }

    private static void RunPageLayoutMatrix()
    {
        using var fixture = new LayoutFixture();
        fixture.Show();
        fixture.WaitUntil(() => !fixture.ViewModel.Home.IsScanning, "initial Quick Scan");
        SeedContent(fixture);

        foreach (var language in new[] { "en-GB", "fr" })
        {
            fixture.Localization.SetLanguagePreference(language);
            fixture.Pump();

            foreach (var size in WindowSizes)
            {
                fixture.Resize(size.Width, size.Height);
                foreach (var page in fixture.ViewModel.Pages)
                {
                    fixture.ViewModel.SelectedPage = page;
                    fixture.Pump();
                    fixture.Window.UpdateLayout();
                    fixture.Pump();

                    AssertWindowWithinRequestedBounds(fixture.Window, size, language);
                    AssertPageLayout(fixture, page, size, language);
                }
            }
        }

        fixture.Close();
    }

    private static void RunFrenchCardsChecks()
    {
        using var fixture = new LayoutFixture();
        fixture.Show();
        fixture.WaitUntil(() => !fixture.ViewModel.Home.IsScanning, "initial Quick Scan");
        SeedContent(fixture);
        fixture.Localization.SetLanguagePreference("fr");
        fixture.Pump();
        var t = fixture.Localization.Current;
        fixture.ViewModel.Activity.SelectedRetention = fixture.ViewModel.Activity.RetentionOptions.Single(option => option.Days == 30);
        fixture.WaitUntil(
            () => fixture.SettingsStore.Settings.ActivityRetentionDays == 30 &&
                  fixture.ViewModel.Activity.RetentionStatus == t.ActivityRetentionSaved,
            "French retention status");
        Assert.Equal(2, fixture.ViewModel.Activity.Entries.Count);

        foreach (var size in WindowSizes)
        {
            fixture.Resize(size.Width, size.Height);

            fixture.ViewModel.SelectedPage = fixture.ViewModel.Storage;
            fixture.Pump();
            fixture.Window.UpdateLayout();
            fixture.Pump();
            Assert.Equal(10, fixture.ViewModel.Storage.FolderUsageRows.Count);
            Assert.Equal(t.FolderUsageOtherFoldersLabel(2), fixture.ViewModel.Storage.FolderUsageRows[8].Label);
            Assert.Equal(t.FolderUsageRootFilesLabel, fixture.ViewModel.Storage.FolderUsageRows[9].Label);
            Assert.Contains("Autres dossiers", fixture.ViewModel.Storage.FolderUsageRows[8].Label, StringComparison.Ordinal);
            Assert.Contains("Fichiers directement dans ce dossier", fixture.ViewModel.Storage.FolderUsageRows[9].Label, StringComparison.Ordinal);
            var usageItems = FindVisualChildByName<ItemsControl>(fixture.Window, "FolderUsageItems");
            Assert.NotNull(usageItems);
            Assert.True(usageItems!.IsVisible);
            var usageBars = FindVisualChildren<ProgressBar>(usageItems);
            Assert.Equal(10, usageBars.Count);
            Assert.All(usageBars, bar =>
            {
                Assert.True(bar.ActualWidth > 0 && bar.ActualHeight > 0, "Usage bar has zero rendered size.");
                Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(bar)));
            });
            AssertFrenchVisibleText(fixture.Window, "FolderUsageGroupingRuleText", t.FolderUsageGroupingRule(8));
            AssertFrenchVisibleText(fixture.Window, "DuplicateExplorerGuidance", t.FolderDuplicateExplorerGuidance);
            AssertFrenchVisibleText(fixture.Window, "DuplicateExplorerTargetText", fixture.ViewModel.Storage.DuplicateExplorerTargetText);
            AssertFrenchVisibleText(fixture.Window, "DuplicateExplorerStatusText", fixture.ViewModel.Storage.ExplorerStatusText);
            Assert.Contains("copie soumise", fixture.ViewModel.Storage.ExplorerStatusText, StringComparison.OrdinalIgnoreCase);

            fixture.ViewModel.SelectedPage = fixture.ViewModel.Activity;
            fixture.Pump();
            fixture.Window.UpdateLayout();
            fixture.Pump();
            AssertFrenchVisibleText(fixture.Window, "DiagnosticReportIntroText", t.ActivityDiagnosticIntro);
            AssertFrenchVisibleText(fixture.Window, "DiagnosticReportStatusText", fixture.ViewModel.Activity.DiagnosticReportStatus);
            AssertFrenchVisibleText(fixture.Window, "RetentionExplanationText", t.ActivityRetentionExplanation);
            AssertFrenchVisibleText(fixture.Window, "RetentionStatusText", fixture.ViewModel.Activity.RetentionStatus);
            AssertFrenchVisibleText(fixture.Window, "ShortcutsHeadingText", t.ShortcutsHeading);
            AssertFrenchVisibleText(fixture.Window, "ShortcutsNoteText", t.ShortcutsNote);
            var retentionCombo = FindVisualChildByName<ComboBox>(fixture.Window, "ActivityRetentionComboBox");
            Assert.NotNull(retentionCombo);
            Assert.True(retentionCombo!.IsVisible && retentionCombo.ActualWidth > 0 && retentionCombo.ActualHeight > 0);
            var saveDiagnosticButton = FindVisualChildByName<Button>(fixture.Window, "SaveDiagnosticReportButton");
            Assert.NotNull(saveDiagnosticButton);
            Assert.True(saveDiagnosticButton!.IsVisible && saveDiagnosticButton.ActualWidth > 0 && saveDiagnosticButton.ActualHeight > 0);

            fixture.ViewModel.SelectedPage = fixture.ViewModel.Browsers;
            fixture.Pump();
            fixture.Window.UpdateLayout();
            fixture.Pump();
            AssertFrenchVisibleText(fixture.Window, "BrowsersCacheHeadingText", t.BrowsersCacheHeading);
            AssertFrenchVisibleText(fixture.Window, "BrowsersDataDistinctionText", t.BrowsersDataDistinction);
            AssertFrenchVisibleText(fixture.Window, "BrowsersCacheEffectsText", t.BrowsersCacheEffects);
            AssertFrenchVisibleText(fixture.Window, "BrowsersControlsNoteText", t.BrowsersControlsNote);
            AssertFrenchVisibleText(fixture.Window, "BrowserCopyStatusText", fixture.ViewModel.Browsers.CopyStatus);
            var browserAddressBoxes = FindVisualChildren<TextBox>(fixture.Window)
                .Where(box => box.DataContext is BrowserCardViewModel && box.IsVisible)
                .ToList();
            Assert.Equal(6, browserAddressBoxes.Count);
            Assert.All(browserAddressBoxes, box => Assert.True(box.ActualWidth > 0 && box.ActualHeight > 0));
            var browserCopyButtons = FindVisualChildren<Button>(fixture.Window)
                .Where(button => button.DataContext is BrowserCardViewModel && button.IsVisible)
                .ToList();
            Assert.Equal(6, browserCopyButtons.Count);
            Assert.All(browserCopyButtons, button => Assert.True(button.ActualWidth > 0 && button.ActualHeight > 0));

            fixture.ViewModel.SelectedPage = fixture.ViewModel.AppsMemory;
            fixture.Pump();
            fixture.Window.UpdateLayout();
            fixture.Pump();
            AssertFrenchVisibleText(fixture.Window, "SoftwareUninstallNoteText", t.SoftwareUninstallNote);
            var softwareGrid = FindVisualChildByName<DataGrid>(fixture.Window, "InstalledSoftwareGrid");
            Assert.NotNull(softwareGrid);
            Assert.True(softwareGrid!.IsVisible && softwareGrid.ActualWidth > 0 && softwareGrid.ActualHeight > 0);
            Assert.Equal(2, softwareGrid.Items.Count);
            var softwareRows = FindVisualChildren<TextBlock>(softwareGrid)
                .Where(text => text.IsVisible && !string.IsNullOrWhiteSpace(text.Text))
                .ToList();
            Assert.NotEmpty(softwareRows);
            Assert.All(softwareRows, text => Assert.True(text.ActualWidth > 0 && text.ActualHeight > 0));
        }

        fixture.Close();
    }

    private static void RunStyleChecks()
    {
        using var fixture = new LayoutFixture();
        fixture.Show();
        fixture.WaitUntil(() => !fixture.ViewModel.Home.IsScanning, "initial Quick Scan");
        var app = Assert.IsType<App>(System.Windows.Application.Current);
        var resources = app.Resources;
        var styles = resources.Values.OfType<Style>().ToList();
        Assert.NotEmpty(styles);
        foreach (var style in styles)
        {
            foreach (var setter in style.Setters.OfType<Setter>())
            {
                if (setter.Property == FrameworkElement.FocusVisualStyleProperty)
                {
                    Assert.NotNull(setter.Value);
                }
            }
        }

        var cardStyle = Assert.IsType<Style>(resources["Card"]);
        AssertDynamicSystemBrush(cardStyle, Border.BackgroundProperty, SystemColors.WindowBrushKey);
        AssertDynamicSystemBrush(cardStyle, Border.BorderBrushProperty, SystemColors.ActiveBorderBrushKey);
        var actionButtonStyle = Assert.IsType<Style>(resources["ActionButton"]);
        var focusSetter = Assert.Single(
            actionButtonStyle.Setters.OfType<Setter>(),
            setter => setter.Property == FrameworkElement.FocusVisualStyleProperty);
        Assert.IsType<DynamicResourceExtension>(focusSetter.Value);
        Assert.Equal(SystemParameters.FocusVisualStyleKey, ((DynamicResourceExtension)focusSetter.Value).ResourceKey);

        var window = fixture.Window;
        var navList = FindVisualChildByName<ListBox>(window, "NavList");
        Assert.NotNull(navList);
        Assert.NotNull(navList!.FocusVisualStyle);
        var scroller = FindVisualChildByName<ScrollViewer>(window, "ContentScroller");
        Assert.NotNull(scroller);
        Assert.NotEqual(ScrollBarVisibility.Disabled, scroller!.VerticalScrollBarVisibility);
        var refreshButton = Assert.Single(
            FindVisualChildren<Button>(window),
            button => button.IsVisible && button.Content?.ToString() == fixture.Localization.Current.CommonRefresh);
        Assert.NotNull(refreshButton.FocusVisualStyle);
        Assert.Equal(SystemColors.WindowColor, Assert.IsType<SolidColorBrush>(window.Background).Color);
        Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<SolidColorBrush>(window.Foreground).Color);
        fixture.Close();
    }

    private static void AssertDynamicSystemBrush(Style style, DependencyProperty property, object expectedKey)
    {
        var setter = Assert.Single(style.Setters.OfType<Setter>(), item => item.Property == property);
        var extension = Assert.IsType<DynamicResourceExtension>(setter.Value);
        Assert.Equal(expectedKey, extension.ResourceKey);
    }

    private static void SeedContent(LayoutFixture fixture)
    {
        var storage = fixture.ViewModel.Storage;
        fixture.ViewModel.SelectedPage = storage;
        fixture.Pump();
        WaitWithDispatcher(storage.PickFolderAsync(), "folder pick for layout");
        WaitWithDispatcher(storage.StartScanAsync(), "folder scan for layout");
        WaitWithDispatcher(storage.FindDuplicatesAsync(), "duplicate search for layout");
        fixture.Pump();
        var copyRow = Assert.Single(storage.DuplicateRows, row => row.FullPath == LayoutFixture.CopyPath);
        copyRow.IsProposedCandidate = true;
        fixture.Pump();
        WaitWithDispatcher(storage.CheckProposalAsync(), "proposal check for layout");
        storage.SelectedDuplicateFile = copyRow;
        fixture.Pump();
        WaitWithDispatcher(storage.ShowDuplicateInExplorerAsync(), "duplicate explorer handoff for layout");
        fixture.Pump();
        Assert.True(storage.HasResult);
        Assert.True(storage.HasDuplicateResult);
        Assert.True(storage.HasRevalidationResult);
        Assert.True(storage.HasDuplicateExplorerStatus);

        fixture.ViewModel.SelectedPage = fixture.ViewModel.AppsMemory;
        fixture.Pump();
        WaitWithDispatcher(fixture.ViewModel.AppsMemory.LoadInstalledSoftwareAsync(), "installed software for layout");
        fixture.Pump();
        Assert.True(fixture.ViewModel.AppsMemory.HasSoftwareResult);
        Assert.Equal(2, fixture.ViewModel.AppsMemory.SoftwareRows.Count);

        fixture.ActivityStore.Records.Add(new ActivityRecord(
            Guid.NewGuid(),
            fixture.Clock.UtcNow.AddMinutes(-5),
            MaintenanceActionId.OpenTaskManager,
            ActivityOutcome.OpenedTool,
            ErrorCategory.None));
        fixture.ActivityStore.Records.Add(new ActivityRecord(
            Guid.NewGuid(),
            fixture.Clock.UtcNow.AddMinutes(-10),
            MaintenanceActionId.ReviewTemporaryFiles,
            ActivityOutcome.OpenedSettings,
            ErrorCategory.None));
        WaitWithDispatcher(fixture.ViewModel.Activity.LoadAsync(), "activity load for layout");
        fixture.Pump();
        Assert.Equal(2, fixture.ViewModel.Activity.Entries.Count);
        WaitWithDispatcher(fixture.ViewModel.Activity.ExportDiagnosticReportAsync(), "diagnostic export for layout");
        fixture.Pump();
        Assert.NotEqual(string.Empty, fixture.ViewModel.Activity.DiagnosticReportStatus);

        var edgeCard = Assert.Single(fixture.ViewModel.Browsers.Cards, card => card.Guide.Id == "edge");
        edgeCard.CacheCopyCommand.Execute(null);
        fixture.Pump();
        Assert.NotEqual(string.Empty, fixture.ViewModel.Browsers.CopyStatus);
    }

    private static void AssertWindowWithinRequestedBounds(
        Window window,
        (double Width, double Height, string Name) size,
        string language)
    {
        Assert.True(
            window.ActualWidth <= size.Width + 2,
            $"Window width {window.ActualWidth:0.0} exceeds requested {size.Width:0} in {language} ({size.Name}).");
        Assert.True(
            window.ActualHeight <= size.Height + 2,
            $"Window height {window.ActualHeight:0.0} exceeds requested {size.Height:0} in {language} ({size.Name}).");
        Assert.True(
            window.ActualWidth >= Math.Min(size.Width, window.MinWidth) - 2,
            $"Window width {window.ActualWidth:0.0} is below the minimum in {language} ({size.Name}).");
        Assert.True(
            window.ActualHeight >= Math.Min(size.Height, window.MinHeight) - 2,
            $"Window height {window.ActualHeight:0.0} is below the minimum in {language} ({size.Name}).");
    }

    private static void AssertPageLayout(
        LayoutFixture fixture,
        PageViewModel page,
        (double Width, double Height, string Name) size,
        string language)
    {
        var window = fixture.Window;
        var scroller = Assert.IsType<ScrollViewer>(FindVisualChildByName<ScrollViewer>(window, "ContentScroller"));
        var presenter = Assert.IsType<ScrollContentPresenter>(FindVisualChild<ScrollContentPresenter>(scroller));
        Assert.True(presenter.ActualWidth > 0, $"Content viewport has zero width for {page.NavTitle} ({language}, {size.Name}).");

        scroller.ScrollToHome();
        window.UpdateLayout();
        fixture.Pump();
        window.UpdateLayout();

        var targetElements = FindVisualChildren<FrameworkElement>(presenter)
            .Where(element => element.IsVisible && presenter.IsAncestorOf(element))
            .Where(element => !IsInside<DataGrid>(element))
            .Where(element => element is TextBlock or Button or TextBox or ComboBox or DatePicker or CheckBox or ProgressBar or Viewbox)
            .Where(element => element is not TextBlock text || !string.IsNullOrWhiteSpace(text.Text))
            .ToList();
        Assert.NotEmpty(targetElements);
        Assert.Contains(targetElements, element => element is TextBlock);
        Assert.Contains(targetElements, element => element is Button);

        foreach (var element in targetElements)
        {
            Assert.True(
                element.ActualWidth > 0 && element.ActualHeight > 0,
                $"{Describe(element)} has zero rendered size on {page.NavTitle} ({language}, {size.Name}).");
            AssertInsideHorizontalViewport(element, presenter, page, language, size);
        }

        foreach (var button in targetElements.OfType<Button>())
        {
            button.BringIntoView();
            window.UpdateLayout();
            fixture.Pump();
            window.UpdateLayout();
            var bounds = button.TransformToAncestor(presenter)
                .TransformBounds(new Rect(0, 0, button.ActualWidth, button.ActualHeight));
            Assert.True(
                bounds.Bottom >= -2 && bounds.Top <= presenter.ActualHeight + 2,
                $"Button '{button.Content}' on {page.NavTitle} ({language}, {size.Name}) is not reachable by vertical scroll.");
        }

        foreach (var grid in FindVisualChildren<DataGrid>(presenter).Where(grid => grid.IsVisible && presenter.IsAncestorOf(grid)))
        {
            Assert.True(
                grid.ActualWidth > 0 && grid.ActualHeight > 0,
                $"DataGrid '{grid.Name}' has zero rendered size on {page.NavTitle} ({language}, {size.Name}).");
            AssertInsideHorizontalViewport(grid, presenter, page, language, size);
            var horizontalVisibility = ScrollViewer.GetHorizontalScrollBarVisibility(grid);
            Assert.NotEqual(
                ScrollBarVisibility.Disabled,
                horizontalVisibility);
            grid.ApplyTemplate();
            var gridScroller = Assert.IsType<ScrollViewer>(FindVisualChild<ScrollViewer>(grid));
            if (gridScroller.ScrollableWidth > 0)
            {
                gridScroller.ScrollToHorizontalOffset(gridScroller.ScrollableWidth);
                grid.UpdateLayout();
                fixture.Pump();
                Assert.True(
                    gridScroller.HorizontalOffset > 0,
                    $"DataGrid '{grid.Name}' on {page.NavTitle} ({language}, {size.Name}) could not scroll horizontally.");
            }
        }

        scroller.ScrollToEnd();
        window.UpdateLayout();
        fixture.Pump();
        window.UpdateLayout();
        if (scroller.ScrollableHeight > 0)
        {
            Assert.True(
                scroller.VerticalOffset >= scroller.ScrollableHeight - 1.5,
                $"Content on {page.NavTitle} ({language}, {size.Name}) did not scroll to the end.");
        }

        var bottom = targetElements
            .Select(element => element.TransformToAncestor(presenter)
                .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight)).Bottom)
            .DefaultIfEmpty(0)
            .Max();
        Assert.True(
            bottom <= presenter.ActualHeight + 2,
            $"Bottom content on {page.NavTitle} ({language}, {size.Name}) is clipped ({bottom:0.0} > {presenter.ActualHeight:0.0}).");
        scroller.ScrollToHome();
        window.UpdateLayout();
        fixture.Pump();
    }

    private static void AssertInsideHorizontalViewport(
        FrameworkElement element,
        ScrollContentPresenter presenter,
        PageViewModel page,
        string language,
        (double Width, double Height, string Name) size)
    {
        var bounds = element.TransformToAncestor(presenter)
            .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        Assert.True(
            bounds.Left >= -2,
            $"{Describe(element)} on {page.NavTitle} ({language}, {size.Name}) extends left of the content viewport ({bounds.Left:0.0}).");
        Assert.True(
            bounds.Right <= presenter.ActualWidth + 2,
            $"{Describe(element)} on {page.NavTitle} ({language}, {size.Name}) extends past the content viewport ({bounds.Right:0.0} > {presenter.ActualWidth:0.0}).");
    }

    private static void AssertFrenchVisibleText(Window window, string name, string expected)
    {
        var text = FindVisualChildByName<TextBlock>(window, name);
        Assert.NotNull(text);
        Assert.True(text!.IsVisible, $"Text block '{name}' is not visible in French.");
        Assert.True(text.ActualWidth > 0 && text.ActualHeight > 0, $"Text block '{name}' has zero rendered size in French.");
        Assert.Equal(expected, text.Text);
    }

    private static string Describe(FrameworkElement element) =>
        element switch
        {
            TextBlock text => $"TextBlock '{text.Text}'",
            Button button => $"Button '{button.Content}'",
            FrameworkElement named when !string.IsNullOrEmpty(named.Name) => $"{element.GetType().Name} '{named.Name}'",
            _ => element.GetType().Name,
        };

    private static bool IsInside<T>(DependencyObject element)
        where T : DependencyObject
    {
        for (var current = VisualTreeHelper.GetParent(element); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is T)
            {
                return true;
            }
        }

        return false;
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

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class LayoutFixture : IDisposable
    {
        public const string DocumentRoot = "C:\\Users\\Test\\Documents";
        public const string ReportPath = "C:\\Users\\Test\\Documents\\rapport-doublon-nom-long.txt";
        public const string CopyPath = "C:\\Users\\Test\\Documents\\copie-doublon-nom-long.txt";
        public const string RootFilePath = "C:\\Users\\Test\\Documents\\fichier-direct-long.txt";
        public static readonly byte[] ReportContent = Enumerable.Repeat((byte)7, 1234).ToArray();

        public LayoutFixture()
        {
            Localization.SetLanguagePreference("en-GB");
            StorageFileSystem.AddFolder(DocumentRoot);
            StorageFileSystem.AddFile(RootFilePath, 4096, 4096, identity: new FileIdentity(1, 0, 100));
            StorageFileSystem.SetContent(RootFilePath, Enumerable.Repeat((byte)3, 4096).ToArray());
            for (var index = 1; index <= 10; index++)
            {
                var child = WindowsPath.Combine(DocumentRoot, $"Dossier partagé avec un nom très long {index:00}");
                StorageFileSystem.AddFolder(child);
                StorageFileSystem.AddFile(
                    WindowsPath.Combine(child, $"fichier-{index:00}.bin"),
                    (long)(11 - index) * 100_000,
                    (long)(11 - index) * 100_000,
                    identity: new FileIdentity(1, 0, (ulong)(index + 1)));
            }

            StorageFileSystem.AddFile(ReportPath, 1234, 4096, identity: new FileIdentity(1, 0, 201));
            StorageFileSystem.AddFile(CopyPath, 1234, 4096, identity: new FileIdentity(1, 0, 202));
            StorageFileSystem.SetContent(ReportPath, ReportContent);
            StorageFileSystem.SetContent(CopyPath, ReportContent.ToArray());
            FolderPicker.NextFolder = DocumentRoot;
            InstalledSoftwareReader.Result = new InstalledSoftwareReadResult(
                [
                    new InstalledSoftwareRecord(
                        InstalledSoftwareScope.AllUsers,
                        InstalledSoftwareRegistryView.Registry64,
                        "ApplicationDeTestAvecUnNomTresLong",
                        "Application de test avec un nom très long pour la mise en page",
                        "2026.12.1234",
                        "Éditeur de logiciel avec un nom très long",
                        "20260115",
                        1048576,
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
                ],
                [
                    new InstalledSoftwareIssue(
                        InstalledSoftwareScope.CurrentUser,
                        InstalledSoftwareRegistryView.Registry64,
                        null,
                        InstalledSoftwareSkipReason.AccessDenied),
                ]);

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

        public void Resize(double width, double height)
        {
            Window.Width = width;
            Window.Height = height;
            Pump();
            Window.UpdateLayout();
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
    }
}
