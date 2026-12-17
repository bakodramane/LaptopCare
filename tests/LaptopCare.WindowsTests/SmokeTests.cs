using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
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
public sealed class SmokeTests
{
    [Fact]
    public void MainWindow_ConstructsWithFakeServices_ChecksResources_AndClosesCleanly()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                RunMainWindowSmoke();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "The STA smoke test timed out.");
        Assert.Null(failure);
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
        storageFileSystem.AddFolder(documentRoot);
        storageFileSystem.AddFile(reportPath, 1234, 4096, identity: new FileIdentity(1, 0, 1));
        var folderPicker = new FakeFolderPicker { NextFolder = documentRoot };
        var folderPresenter = new FakeFolderPresenter();
        var folderScope = new FolderScopeService(storageFileSystem);
        var storageAnalysis = new StorageAnalysisService(storageFileSystem, clock);

        var viewModel = new MainViewModel(
            localization,
            settingsStore,
            activityStore,
            dashboard,
            actions,
            memory,
            new FakeProcessUsageProvider(),
            folderScope,
            storageAnalysis,
            folderPicker,
            folderPresenter,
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
        Assert.Equal(0, storageFileSystem.MetadataReadCount);

        WaitWithDispatcher(viewModel.Storage.PickFolderAsync(), "folder pick");
        Assert.Equal(documentRoot, folderPicker.NextFolder);
        Assert.True(viewModel.Storage.HasSelectedFolder);
        Assert.True(viewModel.Storage.CanStartScan);
        Assert.Contains(documentRoot, viewModel.Storage.SelectedScopeText);
        Assert.Contains("None", viewModel.Storage.ExclusionsSummaryText);
        Assert.False(viewModel.Storage.HasResult);
        Assert.Equal(0, storageFileSystem.MetadataReadCount);

        WaitWithDispatcher(viewModel.Storage.StartScanAsync(), "folder scan");
        Assert.True(viewModel.Storage.HasResult);
        Assert.StartsWith("Complete", viewModel.Storage.OutcomeText);
        Assert.Equal("Complete", viewModel.Storage.OutcomeText.Split(' ')[0]);
        var row = Assert.Single(viewModel.Storage.FileRows);
        Assert.Equal("report.txt", row.Name);
        Assert.Equal("1.2 KiB", row.LogicalSizeText);
        Assert.Equal("4 KiB", row.AllocatedSizeText);
        Assert.Equal("1.2 KiB", viewModel.Storage.TotalsLogicalText.Replace("Logical size: ", string.Empty));

        viewModel.Storage.FilterExtensions = ".jpg";
        Assert.Empty(viewModel.Storage.FileRows);
        Assert.True(viewModel.Storage.ShowNoResults);
        viewModel.Storage.FilterExtensions = "bad*.txt";
        Assert.True(viewModel.Storage.HasFilterError);
        Assert.Single(viewModel.Storage.FileRows);
        viewModel.Storage.ClearFiltersCommand.Execute(null);
        Assert.Empty(viewModel.Storage.FilterExtensions);
        Assert.False(viewModel.Storage.HasFilterError);
        Assert.Single(viewModel.Storage.FileRows);

        viewModel.Storage.SelectedFile = viewModel.Storage.FileRows[0];
        Assert.True(viewModel.Storage.ShowInExplorerCommand.CanExecute(null));
        WaitWithDispatcher(viewModel.Storage.ShowInExplorerAsync(), "Show in Explorer");
        Assert.Equal(reportPath, Assert.Single(folderPresenter.Calls));
        Assert.Equal(localization.Current.FolderExplorerSuccess, viewModel.Storage.ExplorerStatusText);

        // Switching language re-renders visible strings without throwing.
        localization.SetLanguagePreference("fr");
        PumpDispatcher();
        Assert.Equal("LaptopCare — Maintenance de l’ordinateur portable", window.Title);
        Assert.StartsWith("Terminée", viewModel.Storage.OutcomeText);
        Assert.Equal(localization.Current.FolderExplorerSuccess, viewModel.Storage.ExplorerStatusText);
        var grid = FindVisualChild<DataGrid>(window);
        Assert.NotNull(grid);
        Assert.Equal(localization.Current.FolderColumnName, grid!.Columns[0].Header?.ToString());
        Assert.Single(viewModel.Storage.FileRows);

        // No maintenance action was invoked during navigation, scan or Explorer handoff.
        Assert.Empty(launcher.Calls);
        Assert.Empty(activityStore.Records);
        Assert.True(viewModel.Home.Drives.Count > 0);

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

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
