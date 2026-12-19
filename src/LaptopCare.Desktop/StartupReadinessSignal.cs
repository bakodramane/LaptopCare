using System.IO;
using System.Threading;

namespace LaptopCare.Desktop;

/// <summary>
/// Opt-in startup readiness signal used only by the Windows CI measurement harness.
/// It is active only when LAPTOPCARE_READINESS_EVENT names an existing event with
/// the LaptopCare.Readiness. prefix. It performs no file, network or telemetry work.
/// </summary>
internal sealed class StartupReadinessSignal : IDisposable
{
    public const string EnvironmentVariableName = "LAPTOPCARE_READINESS_EVENT";
    private const string EventNamePrefix = "LaptopCare.Readiness.";

    private readonly EventWaitHandle _handle;
    private int _signaled;

    private StartupReadinessSignal(EventWaitHandle handle)
    {
        _handle = handle;
    }

    public static StartupReadinessSignal? TryCreateFromEnvironment()
    {
        var eventName = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (string.IsNullOrWhiteSpace(eventName) ||
            eventName.Length > 200 ||
            !eventName.StartsWith(EventNamePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return new StartupReadinessSignal(EventWaitHandle.OpenExisting(eventName));
        }
        catch (Exception exception) when (exception is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public void Signal()
    {
        if (Interlocked.Exchange(ref _signaled, 1) == 0)
        {
            try
            {
                _handle.Set();
            }
            catch (ObjectDisposedException)
            {
                // The harness already closed the event or the process is shutting down.
            }
        }
    }

    public void Dispose()
    {
        _handle.Dispose();
    }
}
