using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;
using LaptopCare.Desktop;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.Desktop.Views;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

/// <summary>Recording warnings, the unexpected-failure notice and their announcements.</summary>
[Collection(nameof(WpfUiTestHost))]
public sealed class OutcomeNoticeTests
{
    private const string Secret = @"C:\Users\someone\secret.exe failed";

    [Theory]
    [InlineData(LaunchStatus.Opened)]
    [InlineData(LaunchStatus.Failed)]
    [InlineData(LaunchStatus.Unavailable)]
    [InlineData(LaunchStatus.Blocked)]
    public void UnrecordedLaunch_KeepsItsOutcomeAndAddsAWarningUntilTheNextRun(LaunchStatus status) => Run(() =>
    {
        var launcher = new FakePlatformLauncher
        {
            Handler = (_, _) => Task.FromResult(new LaunchResult(
                status, status == LaunchStatus.Opened ? ErrorCategory.None : ErrorCategory.LaunchFailed)),
        };
        var store = new InMemoryActivityStore();
        var localization = Localization("en-GB");
        var service = new MaintenanceActionService(launcher, store, new FakeClock());
        using var saved = new ActionItemViewModel(MaintenanceActionId.OpenTaskManager, service, localization);
        using var unsaved = new ActionItemViewModel(MaintenanceActionId.OpenTaskManager, service, localization);
        Execute(saved.ExecuteCommand);
        Assert.False(saved.HasRecordingWarning);
        store.OnAppend = _ => throw new IOException(Secret);
        Execute(unsaved.ExecuteCommand);

        foreach (var language in new[] { "en-GB", "fr" })
        {
            localization.SetLanguagePreference(language);
            Assert.Equal(saved.ResultMessage, unsaved.ResultMessage);
            Assert.Equal(saved.IsFailure, unsaved.IsFailure);
            Assert.True(unsaved.HasRecordingWarning);
            Assert.Equal(localization.Current.ActionNotRecorded, unsaved.RecordingWarning);
        }

        Assert.Contains("historique", unsaved.RecordingWarning, StringComparison.Ordinal);
        store.OnAppend = null;
        Execute(unsaved.ExecuteCommand);
        Assert.False(unsaved.HasRecordingWarning);
        Assert.Empty(unsaved.RecordingWarning);
    });

    [Fact]
    public void RejectedRequest_HasNoRecordingWarning() => Run(() =>
    {
        var launcher = new FakePlatformLauncher();
        using var item = new ActionItemViewModel((MaintenanceActionId)999,
            new MaintenanceActionService(launcher, new InMemoryActivityStore(), new FakeClock()), Localization("en-GB"));
        Execute(item.ExecuteCommand);
        Assert.True(item.IsFailure);
        Assert.False(item.HasRecordingWarning);
        Assert.Empty(launcher.Calls);
    });

    [Fact]
    public void UnexpectedScanFailure_ShowsOneRedactedNoticeAndRetryWorks() => Run(() =>
    {
        var clock = new ThrowingClock();
        var store = new InMemoryActivityStore();
        var localization = Localization("en-GB");
        using var home = new HomeViewModel(localization,
            new DashboardService(clock, new FakeDriveInfoProvider(), new FakeMemoryInfoProvider()),
            new MaintenanceActionService(new FakePlatformLauncher(), store, new FakeClock()), () => { });
        var notices = 0;
        home.PropertyChanged += (_, e) => notices += e.PropertyName == nameof(home.HasUnexpectedFailure) ? 1 : 0;

        clock.Failure = new InvalidOperationException(Secret);
        Wait(home.ScanOnLaunchAsync());
        Assert.True(home.HasUnexpectedFailure);
        clock.Failure = null;
        Execute(home.QuickScanCommand);
        Assert.False(home.HasUnexpectedFailure);
        Assert.NotEmpty(home.Drives);

        notices = 0;
        clock.Failure = new InvalidOperationException(Secret);
        Execute(home.QuickScanCommand);
        Assert.Equal(1, notices);
        Assert.False(home.IsScanning);
        Assert.True(home.QuickScanCommand.CanExecute(null));
        foreach (var language in new[] { "en-GB", "fr" })
        {
            localization.SetLanguagePreference(language);
            Assert.Equal(localization.Current.CommonUnexpectedFailure, home.UnexpectedFailureMessage);
            Assert.DoesNotContain("secret", home.UnexpectedFailureMessage, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(nameof(InvalidOperationException), home.UnexpectedFailureMessage);
        }

        Assert.Empty(store.Records);
        clock.Failure = new OperationCanceledException();
        Execute(home.QuickScanCommand);
        Assert.False(home.HasUnexpectedFailure);
    });

    [Fact]
    public void FolderPickerFailure_IsReportedOnItsPage_ButNotAfterDisposal() => Run(() =>
    {
        var picker = new ThrowingPicker { Failure = new IOException(Secret) };
        var fixture = new FakeStorageFileSystem();
        var scan = new StorageAnalysisService(fixture, new FakeClock());
        var storage = new StorageViewModel(Localization("en-GB"),
            new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), new FakeClock()),
            () => { }, new FolderScopeService(fixture), scan,
            new DuplicateDiscoveryService(fixture, scan, fixture, new FakeFileHashProvider(), new FakeClock()),
            new DuplicateProposalRevalidationService(fixture, scan, fixture, new FakeClock()),
            picker, new FakeFolderPresenter());

        Execute(storage.PickFolderCommand);
        Assert.True(storage.HasUnexpectedFailure);
        Assert.True(storage.PickFolderCommand.CanExecute(null));

        picker.Failure = new OperationCanceledException();
        Execute(storage.PickFolderCommand);
        Assert.False(storage.HasUnexpectedFailure);

        picker.Failure = new IOException(Secret);
        picker.BeforeThrow = storage.Dispose;
        Execute(storage.PickFolderCommand);
        Assert.False(storage.HasUnexpectedFailure);
        Assert.Empty(storage.UnexpectedFailureMessage);
    });

    [Fact]
    public void CallbackFailureAfterASuccessfulLaunch_LeavesTheLaunchSuccessful() => Run(() =>
    {
        var localization = Localization("en-GB");
        var failed = false;
        using var item = new ActionItemViewModel(MaintenanceActionId.OpenTaskManager,
            new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), new FakeClock()),
            localization, _ => throw new InvalidOperationException(Secret), value => failed = value);
        Execute(item.ExecuteCommand);
        Assert.True(failed);
        Assert.False(item.IsFailure);
        Assert.False(item.IsBusy);
        Assert.Equal(localization.Current.OutcomeText(ActivityOutcome.OpenedTool), item.ResultMessage);
    });

    [Fact]
    public void ClearHistoryFailure_KeepsEntries_RetrySucceeds_AndClearedDoesNotOutliveNewEntries() => Run(() =>
    {
        var store = new ClearableStore { Failure = new IOException(Secret) };
        var record = new ActivityRecord(Guid.NewGuid(), new FakeClock().UtcNow,
            MaintenanceActionId.OpenTaskManager, ActivityOutcome.OpenedTool, ErrorCategory.None);
        store.Inner.Records.Add(record);
        var localization = Localization("en-GB");
        var report = new FakeDiagnosticReportSaveBoundary { NextStatus = DiagnosticReportSaveStatus.AccessDenied };
        using var main = CreateMain(localization, store, report);
        var activity = main.Activity;
        Wait(activity.LoadAsync());

        Execute(activity.ClearHistoryCommand);
        Assert.Single(activity.Entries);
        Assert.False(activity.HasUnexpectedFailure);
        foreach (var language in new[] { "fr", "en-GB" })
        {
            localization.SetLanguagePreference(language);
            Assert.Equal(localization.Current.Get("Activity.HistoryClearFailed"), activity.StatusMessage);
            Assert.NotEqual(localization.Current.ActivityHistoryCleared, activity.StatusMessage);
        }

        store.Failure = null;
        Execute(activity.ClearHistoryCommand);
        Assert.Empty(activity.Entries);
        Assert.Equal(localization.Current.ActivityHistoryCleared, activity.StatusMessage);

        store.Inner.Records.Add(record);
        Wait(activity.LoadAsync());
        Assert.Single(activity.Entries);
        Assert.Empty(activity.StatusMessage);

        // A denied save keeps its own message only.
        Execute(activity.SaveDiagnosticReportCommand);
        Assert.Equal(localization.Current.Get("Activity.ReportAccessDenied"), activity.DiagnosticReportStatus);
        Assert.False(activity.HasUnexpectedFailure);
    });

    [Fact]
    public void ProcessFailure_KeepsItsCategoryAcrossLanguagesAndClearsOnRetry() => Run(() =>
    {
        var processes = new FakeProcessUsageProvider
        {
            Handler = (_, _) => throw new ProviderException(ErrorCategory.AccessDenied, "test"),
        };
        var localization = Localization("en-GB");
        var clock = new FakeClock();
        using var apps = new AppsMemoryViewModel(localization, new FakeMemoryInfoProvider(), processes,
            new InstalledSoftwareService(new FakeInstalledSoftwareReader(), clock),
            new MaintenanceActionService(new FakePlatformLauncher(), new InMemoryActivityStore(), clock), () => { });
        Execute(apps.RefreshProcessesCommand);

        foreach (var language in new[] { "en-GB", "fr", "en-GB" })
        {
            localization.SetLanguagePreference(language);
            Assert.Equal(
                localization.Current.Format("AppsMemory.ProcessesErrorFormat",
                    localization.Current.ErrorText(ErrorCategory.AccessDenied)),
                apps.ProcessesErrorMessage);
            Assert.Contains(language == "fr" ? "ne s’additionnent pas" : "not additive",
                apps.T.AppsMemoryTopProcessesNote, StringComparison.Ordinal);
        }

        processes.Handler = (_, _) => Task.FromResult<IReadOnlyList<ProcessUsage>>([new("fresh", 2, 200)]);
        Execute(apps.RefreshProcessesCommand);
        Assert.False(apps.HasProcessesError);
        Assert.Empty(apps.ProcessesErrorMessage);
        Assert.False(apps.HasUnexpectedFailure);
    });

    [Fact]
    public void BrowserAddress_CanBeReachedAndSelectedByKeyboardWhenCopyFails() => Run(() =>
    {
        var localization = Localization("fr");
        var clipboard = new FakeClipboard { Failure = new InvalidOperationException(Secret) };
        using var viewModel = new BrowsersViewModel(localization, clipboard);
        var view = new BrowsersView { DataContext = viewModel };
        var window = new Window { Content = new ScrollViewer { Content = view }, Width = 640, Height = 480 };
        try
        {
            window.Show();
            Pump();
            viewModel.Cards[0].CopyCommand.Execute(null);
            Assert.Contains("Ctrl+A", viewModel.CopyStatus, StringComparison.Ordinal);
            Assert.Contains("menu", viewModel.CopyStatus, StringComparison.OrdinalIgnoreCase);

            // From each Copy button, the address it copies is one step back, as the message says.
            var addresses = viewModel.Cards.SelectMany(card => new[]
            {
                (card, card.CopyCommand, card.InternalAddress),
                (card, card.CacheCopyCommand, card.CacheInternalAddress),
            });
            foreach (var (card, command, address) in addresses)
            {
                var button = Descendants<Button>(view).Single(item => ReferenceEquals(item.Command, command));
                Assert.True(button.Focus());
                command.Execute(null);
                Pump();
                Assert.True(button.IsKeyboardFocused);
                Assert.Equal(localization.Current.CommonCopyFailed, card.CopyStatus);
                Assert.All(viewModel.Cards.Where(item => item != card), item => Assert.Empty(item.CopyStatus));

                Assert.True(button.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
                var box = Assert.IsType<TextBox>(Keyboard.FocusedElement);
                Assert.True(box.IsReadOnly);
                ApplicationCommands.SelectAll.Execute(null, box);
                Assert.Equal(address, box.SelectedText);
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void OutcomesAreAnnouncedOnce_AndFrenchNoticesFitANarrowWindowWithoutTakingFocus() => Run(() =>
    {
        var localization = Localization("fr");
        var store = new ClearableStore();
        store.Inner.OnAppend = _ => throw new IOException(Secret);
        var picker = new ThrowingPicker { Failure = new IOException(Secret) };
        var clipboard = new FakeClipboard();
        using var main = CreateMain(localization, store, new FakeDiagnosticReportSaveBoundary(), picker, clipboard);
        var announced = new List<TextBlock>();
        EventHandler record = (sender, _) => announced.Add((TextBlock)sender!);
        var window = new MainWindow { DataContext = main, Width = 640, Height = 320 };
        LiveAnnouncement.Announced += record;
        try
        {
            window.Show();
            Pump();

            main.SelectedPage = main.AppsMemory;
            Pump();
            var action = main.AppsMemory.Actions[0];
            announced.Clear();
            Execute(action.ExecuteCommand);
            Pump();
            Assert.Equal(
                new[] { action.ResultMessage, action.RecordingWarning }.Order(),
                announced.Select(text => text.Text).Order());
            Assert.All(announced, text => Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(text)));
            AssertFits(window, announced.Single(text => text.Name == "RecordingWarningText"));

            // The same outcome again is still news.
            announced.Clear();
            Execute(action.ExecuteCommand);
            Pump();
            Assert.Equal(2, announced.Count);

            main.SelectedPage = main.Browsers;
            Pump();
            announced.Clear();
            main.Browsers.Cards[0].CopyCommand.Execute(null);
            Pump();
            main.Browsers.Cards[0].CopyCommand.Execute(null);
            Pump();
            Assert.Equal([localization.Current.CommonCopied, localization.Current.CommonCopied],
                announced.Select(text => text.Text));

            main.SelectedPage = main.Storage;
            Pump();
            announced.Clear();
            Execute(main.Storage.Actions[0].ExecuteCommand);
            Pump();
            Assert.Contains(announced, text => text.Name == "RecordingWarningText" && text.Text == localization.Current.ActionNotRecorded);
            var button = Descendants<Button>(window).First(item => ReferenceEquals(item.Command, main.Storage.PickFolderCommand));
            Assert.True(button.Focus());
            announced.Clear();
            Execute(main.Storage.PickFolderCommand);
            Pump();
            var notice = Assert.Single(announced);
            Assert.Equal("UnexpectedFailureText", notice.Name);
            Assert.Equal(localization.Current.CommonUnexpectedFailure, notice.Text);
            Assert.False(notice.Focusable);
            Assert.True(button.IsKeyboardFocused);
            AssertFits(window, notice);

            announced.Clear();
            localization.SetLanguagePreference("en-GB");
            Pump();
            // Each visible status is read once in the new language, not once per notification.
            Assert.Equal(3, announced.Count);
            Assert.Equal(announced.Count, announced.Distinct().Count());
            Assert.Contains(announced, text => text.Text == localization.Current.CommonUnexpectedFailure);
        }
        finally
        {
            LiveAnnouncement.Announced -= record;
            window.Close();
        }
    });

    private static void AssertFits(Window window, TextBlock text)
    {
        text.BringIntoView();
        Pump();
        Assert.True(text.IsVisible);
        Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
        Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text));
        var right = text.TransformToAncestor(window).Transform(new Point(text.ActualWidth, 0)).X;
        Assert.InRange(right, 0, window.ActualWidth);
    }

    private static MainViewModel CreateMain(
        LocalizationService localization,
        IActivityStore store,
        FakeDiagnosticReportSaveBoundary report,
        IFolderPicker? picker = null,
        FakeClipboard? clipboard = null)
    {
        var clock = new FakeClock();
        var files = new FakeStorageFileSystem();
        var scan = new StorageAnalysisService(files, clock);
        var memory = new FakeMemoryInfoProvider();
        return new MainViewModel(localization, new InMemorySettingsStore { Settings = AppSettings.Default }, store,
            new DashboardService(clock, new FakeDriveInfoProvider(), memory),
            new MaintenanceActionService(new FakePlatformLauncher(), store, clock),
            memory, new FakeProcessUsageProvider(),
            new InstalledSoftwareService(new FakeInstalledSoftwareReader(), clock),
            new FolderScopeService(files), scan,
            new DuplicateDiscoveryService(files, scan, files, new FakeFileHashProvider(), clock),
            new DuplicateProposalRevalidationService(files, scan, files, clock),
            picker ?? new FakeFolderPicker(), new FakeFolderPresenter(), clipboard ?? new FakeClipboard(), report, clock);
    }

    private static LocalizationService Localization(string language)
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference(language);
        return localization;
    }

    private static void Run(Action action) => WpfUiTestHost.Run(action, TimeSpan.FromSeconds(60));

    private static void Execute(ICommand command)
    {
        Assert.True(command.CanExecute(null));
        command.Execute(null);
        PumpUntil(() => !((AsyncRelayCommand)command).IsRunning);
    }

    private static void Wait(Task task)
    {
        PumpUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void PumpUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for dispatcher work.");
            Pump();
            Thread.Sleep(2);
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private sealed class ThrowingClock : IClock
    {
        public Exception? Failure { get; set; }

        public DateTimeOffset UtcNow => Failure is null ? new FakeClock().UtcNow : throw Failure;
    }

    private sealed class ThrowingPicker : IFolderPicker
    {
        public Exception? Failure { get; set; }

        public Action? BeforeThrow { get; set; }

        public string? PickFolder(string title)
        {
            BeforeThrow?.Invoke();
            return Failure is null ? null : throw Failure;
        }
    }

    private sealed class ClearableStore : IActivityStore
    {
        public InMemoryActivityStore Inner { get; } = new();

        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<ActivityRecord>> LoadAsync(CancellationToken cancellationToken) =>
            Inner.LoadAsync(cancellationToken);

        public Task AppendAsync(ActivityRecord record, CancellationToken cancellationToken) =>
            Inner.AppendAsync(record, cancellationToken);

        public Task<IReadOnlyList<ActivityRecord>> ApplyRetentionAsync(int? retentionDays, CancellationToken cancellationToken) =>
            Inner.ApplyRetentionAsync(retentionDays, cancellationToken);

        public Task ClearAsync(CancellationToken cancellationToken) =>
            Failure is null ? Inner.ClearAsync(cancellationToken) : Task.FromException(Failure);
    }
}
