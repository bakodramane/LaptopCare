using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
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
        var viewModel = new MainViewModel(
            localization,
            settingsStore,
            activityStore,
            dashboard,
            actions,
            memory,
            new FakeProcessUsageProvider(),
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

        // Switching language re-renders visible strings without throwing.
        localization.SetLanguagePreference("fr");
        PumpDispatcher();
        Assert.Equal("LaptopCare — Maintenance de l’ordinateur portable", window.Title);

        // No action was invoked during navigation or refresh.
        Assert.Empty(launcher.Calls);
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

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
