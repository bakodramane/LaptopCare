using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Application.Models;
using LaptopCare.Core.Localization;

namespace LaptopCare.Desktop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private readonly ActivityViewModel _activity;
    private PageViewModel _selectedPage;
    private bool _initialized;
    private bool _disposed;

    public MainViewModel(
        LocalizationService localization,
        ISettingsStore settingsStore,
        IActivityStore activityStore,
        DashboardService dashboard,
        MaintenanceActionService maintenanceActions,
        IMemoryInfoProvider memoryProvider,
        IProcessUsageProvider processProvider,
        InstalledSoftwareService installedSoftwareService,
        FolderScopeService folderScopeService,
        StorageAnalysisService storageAnalysisService,
        DuplicateDiscoveryService duplicateDiscoveryService,
        DuplicateProposalRevalidationService duplicateRevalidationService,
        IFolderPicker folderPicker,
        IFolderPresenter folderPresenter,
        IClipboard clipboard,
        IDiagnosticReportSaveBoundary reportSaveBoundary,
        IClock clock)
    {
        _localization = localization;
        Clock = clock;
        ActivityViewModel? activity = null;
        void OnActionCompleted()
        {
            if (activity is not null)
            {
                _ = activity.LoadAsync();
            }
        }

        Home = new HomeViewModel(localization, dashboard, maintenanceActions, OnActionCompleted);
        Storage = new StorageViewModel(
            localization,
            maintenanceActions,
            OnActionCompleted,
            folderScopeService,
            storageAnalysisService,
            duplicateDiscoveryService,
            duplicateRevalidationService,
            folderPicker,
            folderPresenter);
        AppsMemory = new AppsMemoryViewModel(localization, memoryProvider, processProvider, installedSoftwareService, maintenanceActions, OnActionCompleted);
        Browsers = new BrowsersViewModel(localization, clipboard);
        activity = new ActivityViewModel(
            localization,
            settingsStore,
            activityStore,
            reportSaveBoundary,
            clock,
            Home.CaptureReportDashboard,
            Storage.CaptureReportScan,
            Storage.CaptureReportDuplicates,
            AppsMemory.CaptureReportSoftware);
        _activity = activity;
        Pages = [Home, Storage, AppsMemory, Browsers, _activity];
        _selectedPage = Home;
        _localization.Changed += OnLocalizationChanged;
    }

    public IClock Clock { get; }

    public StringsCatalog T => _localization.Current;

    public IReadOnlyList<PageViewModel> Pages { get; }

    public HomeViewModel Home { get; }

    public StorageViewModel Storage { get; }

    public AppsMemoryViewModel AppsMemory { get; }

    public BrowsersViewModel Browsers { get; }

    public ActivityViewModel Activity => _activity;

    public PageViewModel SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (value is null || ReferenceEquals(_selectedPage, value))
            {
                return;
            }

            var previous = _selectedPage;
            if (SetProperty(ref _selectedPage, value))
            {
                previous.OnDeactivated();
                value.OnActivated();
            }
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized || _disposed)
        {
            return;
        }

        _initialized = true;
        await _activity.LoadAsync();
        await Home.ScanOnLaunchAsync();
    }

    private void OnLocalizationChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(T));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _localization.Changed -= OnLocalizationChanged;
        Home.Dispose();
        Storage.Dispose();
        AppsMemory.Dispose();
        Browsers.Dispose();
        _activity.Dispose();
        GC.SuppressFinalize(this);
    }
}
