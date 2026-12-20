using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Persistence;
using LaptopCare.Application.Services;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.Windows;

namespace LaptopCare.Desktop;

public partial class App : System.Windows.Application
{
    // The installer and uninstaller check this named mutex before changing files.
    // The name must match AppMutex in packaging/installer.iss.
    public const string InstanceMutexName = "LaptopCare.AppMutex";

    private MainViewModel? _mainViewModel;
    private Mutex? _instanceMutex;
    private StartupReadinessSignal? _startupReadinessSignal;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));

        try
        {
            _startupReadinessSignal = StartupReadinessSignal.TryCreateFromEnvironment();
            try
            {
                _instanceMutex = new Mutex(initiallyOwned: true, name: InstanceMutexName, out var createdNew);
                if (!createdNew)
                {
                    // Another LaptopCare instance already holds the session mutex.
                    // Exit cleanly without creating a second window or touching data.
                    _instanceMutex.Dispose();
                    _instanceMutex = null;
                    Shutdown(0);
                    return;
                }
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                // Installer detection and single-instance enforcement are best effort;
                // startup must not fail because of them.
                _instanceMutex = null;
            }

            var dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LaptopCare");
            var settingsStore = new JsonSettingsStore(Path.Combine(dataDirectory, "settings.json"));
            var settings = await settingsStore.LoadAsync(CancellationToken.None);
            var localization = new LocalizationService();
            localization.SetLanguagePreference(settings.Language);

            var clock = new SystemClock();
            var activityStore = new JsonActivityStore(
                Path.Combine(dataDirectory, "activity.json"),
                clock,
                settings.ActivityRetentionDays);
            var memoryProvider = new WindowsMemoryInfoProvider();
            var launcher = new TrustedPlatformLauncher();
            var actions = new MaintenanceActionService(launcher, activityStore, clock);
            var dashboard = new DashboardService(clock, new WindowsDriveInfoProvider(), memoryProvider);
            var storageFileSystem = new WindowsStorageFileSystem();
            var folderScope = new FolderScopeService(storageFileSystem);
            var storageAnalysis = new StorageAnalysisService(storageFileSystem, clock);
            var duplicateDiscovery = new DuplicateDiscoveryService(
                storageFileSystem,
                storageAnalysis,
                storageFileSystem,
                new Sha256FileHashProvider(),
                clock);
            var duplicateRevalidation = new DuplicateProposalRevalidationService(
                storageFileSystem,
                storageAnalysis,
                storageFileSystem,
                clock);
            var folderPicker = new WindowsFolderPicker();
            var folderPresenter = new WindowsFolderPresenter();
            var installedSoftware = new InstalledSoftwareService(
                new WindowsInstalledSoftwareReader(),
                clock);

            _mainViewModel = new MainViewModel(
                localization,
                settingsStore,
                activityStore,
                dashboard,
                actions,
                memoryProvider,
                new WindowsProcessUsageProvider(),
                installedSoftware,
                folderScope,
                storageAnalysis,
                duplicateDiscovery,
                duplicateRevalidation,
                folderPicker,
                folderPresenter,
                new SystemClipboard(),
                new WindowsDiagnosticReportSaveBoundary(),
                clock);

            var window = new MainWindow { DataContext = _mainViewModel };
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"LaptopCare could not start: {ex.GetType().Name}",
                "LaptopCare",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    internal void NotifyStartupReady()
    {
        _startupReadinessSignal?.Signal();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _startupReadinessSignal?.Dispose();
        _startupReadinessSignal = null;
        _mainViewModel?.Dispose();
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        base.OnExit(e);
    }
}
