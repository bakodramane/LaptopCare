using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using LaptopCare.Desktop;

namespace LaptopCare.WindowsTests;

/// <summary>
/// Runs WPF UI checks on one persistent STA dispatcher thread. WPF allows only one
/// Application per process, so all smoke tests share this host and its resources.
/// Put every caller in [Collection(nameof(WpfUiTestHost))]. A nested DispatcherFrame
/// can otherwise run another class's test while the first is waiting for input.
/// </summary>
internal static class WpfUiTestHost
{
    private static readonly object Gate = new();
    private static Dispatcher? _dispatcher;
    private static Exception? _startupFailure;

    public static void Run(Action action, TimeSpan timeout)
    {
        var dispatcher = EnsureDispatcher();
        Exception? failure = null;
        using var completed = new ManualResetEventSlim(false);

        dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    completed.Set();
                }
            }));

        if (!completed.Wait(timeout))
        {
            throw new TimeoutException($"The WPF UI check timed out after {timeout.TotalSeconds:0} seconds.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static Dispatcher EnsureDispatcher()
    {
        lock (Gate)
        {
            if (_startupFailure is not null)
            {
                throw new InvalidOperationException("The WPF UI test host failed to start.", _startupFailure);
            }

            if (_dispatcher is not null)
            {
                return _dispatcher;
            }

            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(
                        new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                    var app = new App();
                    app.InitializeComponent();
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    _dispatcher = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                }
                catch (Exception ex)
                {
                    _startupFailure = ex;
                    ready.Set();
                }
            })
            {
                IsBackground = true,
                Name = "LaptopCare WPF UI test host",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("The WPF UI test host did not start within 30 seconds.");
            }

            if (_startupFailure is not null)
            {
                throw new InvalidOperationException("The WPF UI test host failed to start.", _startupFailure);
            }

            return _dispatcher ?? throw new InvalidOperationException("The WPF UI test host has no dispatcher.");
        }
    }
}
