using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Core.Measurements;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

[Collection(nameof(WpfUiTestHost))]
public sealed class DashboardResponsivenessTests
{
    [Fact]
    public void QuickScan_ProcessesInputWhileBlockedAndRetainsLastSnapshotOnCancellation()
    {
        WpfUiTestHost.Run(() =>
        {
            var clock = new FakeClock();
            var drives = new FakeDriveInfoProvider();
            var localization = new LocalizationService();
            using var home = new HomeViewModel(localization,
                new DashboardService(clock, drives, new FakeMemoryInfoProvider()), Actions(clock), () => { });
            var first = home.ScanOnLaunchAsync();
            PumpUntil(() => first.IsCompleted);
            Assert.True(first.IsCompletedSuccessfully);
            var original = Assert.Single(home.Drives);
            using var gate = new BlockingRead();
            drives.Handler = token =>
            {
                gate.Block(token);
                return Task.FromResult<IReadOnlyList<DriveMeasurement>>([]);
            };

            var scan = home.ScanOnLaunchAsync();
            try
            {
                gate.RunInput(home.CancelCommand);
                Assert.True(home.IsScanning);
                Assert.False(home.QuickScanCommand.CanExecute(null));
                Assert.False(home.CancelCommand.CanExecute(null));
                Assert.Equal(localization.Current.CommonCancelling, home.ScanStatusText);
                localization.SetLanguagePreference("fr");
                Assert.Equal(localization.Current.CommonCancelling, home.ScanStatusText);
            }
            finally
            {
                gate.Release();
            }

            PumpUntil(() => scan.IsCompleted);
            Assert.True(scan.IsCompletedSuccessfully);
            Assert.Equal(original.Name, Assert.Single(home.Drives).Name);
            Assert.Equal(localization.Current.HomeScanCancelled, home.SummaryText);
            Assert.True(home.RetryCommand.CanExecute(null));
            home.RetryCommand.Execute(null);
            PumpUntil(() => !home.RetryCommand.IsRunning);
            Assert.True(home.HasNoDrives);
            Assert.False(home.ShowRetry);
        }, TimeSpan.FromSeconds(45));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickScan_DropsQueuedResultsAfterCancelOrShutdown(bool close)
    {
        WpfUiTestHost.Run(() =>
        {
            using var gate = new BlockingRead();
            var clock = new FakeClock();
            var drives = new FakeDriveInfoProvider
            {
                Handler = token =>
                {
                    gate.Block(token);
                    return Task.FromResult<IReadOnlyList<DriveMeasurement>>([]);
                },
            };
            var service = new DashboardService(clock, drives, new FakeMemoryInfoProvider());
            var localization = new LocalizationService();
            using var home = new HomeViewModel(localization, service, Actions(clock), () => { });
            var scan = home.ScanOnLaunchAsync();
            try
            {
                PumpUntil(() => gate.Started);
            }
            finally
            {
                gate.Release();
            }

            // Hold this dispatcher turn until the service has finished, then cancel before delivery.
            Assert.True(SpinWait.SpinUntil(() => !service.IsRefreshing, TimeSpan.FromSeconds(8)));
            Assert.False(scan.IsCompleted);
            if (close)
            {
                home.Dispose();
            }
            else
            {
                home.CancelCommand.Execute(null);
            }

            var notifications = 0;
            home.PropertyChanged += (_, _) => notifications++;
            PumpUntil(() => scan.IsCompleted);
            Assert.True(scan.IsCompletedSuccessfully);
            Assert.Equal(localization.Current.HomeNeverRefreshed, home.LastRefreshText);
            if (close)
            {
                Assert.Equal(0, notifications);
                Assert.False(home.QuickScanCommand.CanExecute(null));
            }
            else
            {
                Assert.True(home.ShowRetry);
                Assert.Equal(localization.Current.HomeScanCancelled, home.SummaryText);
            }
        }, TimeSpan.FromSeconds(45));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("navigate")]
    [InlineData("dispose")]
    public void Processes_RejectLateCompletionAndProtectTheDispatcher(string action)
    {
        WpfUiTestHost.Run(() =>
        {
            var clock = new FakeClock();
            using var gate = new BlockingRead();
            var processes = new FakeProcessUsageProvider
            {
                Handler = (_, token) =>
                {
                    gate.Block(token);
                    return Task.FromResult<IReadOnlyList<ProcessUsage>>([new("stale", 1, 100)]);
                },
            };
            var localization = new LocalizationService();
            using var apps = new AppsMemoryViewModel(localization, new FakeMemoryInfoProvider(), processes,
                new InstalledSoftwareService(new FakeInstalledSoftwareReader(), clock), Actions(clock), () => { });
            apps.OnActivated();
            apps.RefreshProcessesCommand.Execute(null);
            try
            {
                if (action == "cancel")
                {
                    gate.RunInput(apps.ActiveCancellationCommand!);
                }
                else
                {
                    PumpUntil(() => gate.Started);
                    if (action == "navigate")
                    {
                        apps.OnDeactivated();
                        apps.OnActivated();
                    }
                    else
                    {
                        apps.Dispose();
                    }
                }

                Assert.False(gate.TimedOut, "The blocking read timed out before cancellation was checked.");
                Assert.True(gate.Token.IsCancellationRequested);
                Assert.False(apps.RefreshProcessesCommand.CanExecute(null));
                if (action != "dispose")
                {
                    Assert.Equal(localization.Current.CommonCancelling, apps.ProcessProgressText);
                }
            }
            finally
            {
                gate.Release();
            }

            PumpUntil(() => !apps.RefreshProcessesCommand.IsRunning);
            Assert.Empty(apps.ProcessRows);
            Assert.False(apps.HasProcessesError);
            if (action == "dispose")
            {
                Assert.False(apps.RefreshProcessesCommand.CanExecute(null));
                return;
            }

            processes.Handler = (_, _) => Task.FromResult<IReadOnlyList<ProcessUsage>>([new("fresh", 2, 200)]);
            apps.RefreshProcessesCommand.Execute(null);
            PumpUntil(() => !apps.RefreshProcessesCommand.IsRunning);
            Assert.Contains("fresh", Assert.Single(apps.ProcessRows));
        }, TimeSpan.FromSeconds(45));
    }

    private static MaintenanceActionService Actions(FakeClock clock) =>
        new(new FakePlatformLauncher(), new InMemoryActivityStore(), clock);

    private static void PumpUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (!done() && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(2);
        }

        Assert.True(done(), "Timed out waiting for dispatcher work.");
    }

    private sealed class BlockingRead : IDisposable
    {
        private readonly ManualResetEventSlim _started = new();
        private readonly ManualResetEventSlim _release = new();

        public CancellationToken Token { get; private set; }

        public bool Started => _started.IsSet;

        public volatile bool TimedOut;

        public void Block(CancellationToken token)
        {
            Token = token;
            _started.Set();
            // Simulate an OS call that cannot observe cancellation until it returns.
            if (!_release.Wait(TimeSpan.FromSeconds(12)))
            {
                TimedOut = true;
                throw new TimeoutException("The dispatcher could not release the reader.");
            }
        }

        public void RunInput(System.Windows.Input.ICommand cancel)
        {
            PumpUntil(() => Started);
            var input = Dispatcher.CurrentDispatcher.InvokeAsync(() => cancel.Execute(null), DispatcherPriority.Input);
            PumpUntil(() => input.Task.IsCompleted);
            Assert.True(input.Task.IsCompletedSuccessfully);
            Assert.True(Token.IsCancellationRequested);
        }

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Dispose();
            _started.Dispose();
        }
    }
}
