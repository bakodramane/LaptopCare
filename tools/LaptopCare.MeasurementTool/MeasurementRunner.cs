using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace LaptopCare.MeasurementTool;

public sealed class MeasurementRunOptions
{
    public string ExecutablePath { get; init; } = string.Empty;
    public int Samples { get; init; } = 3;
    public int SettleMilliseconds { get; init; } = 10000;
    public int IdleMilliseconds { get; init; } = 15000;
    public int StartupTimeoutMilliseconds { get; init; } = 30000;
    public int CloseTimeoutMilliseconds { get; init; } = 10000;
    public string PrivilegeContext { get; init; } = string.Empty;
    public bool AdministratorRoleInToken { get; init; }
    public bool TokenElevated { get; init; }
    public bool InteractiveSession { get; init; }
}

public static class MeasurementRunner
{
    public const string ReadinessEnvironmentVariable = "LAPTOPCARE_READINESS_EVENT";
    public const string ReadinessEventPrefix = "LaptopCare.Readiness.";

    public static MeasurementReport Run(MeasurementRunOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var environment = CaptureEnvironment(options);
        var methodology = BuildMethodology(options);
        var application = new ApplicationInfo();
        var samples = new List<StartupIdleSample>();

        if (!OperatingSystem.IsWindows())
        {
            return CreateFailureReport(
                "UnsupportedOperatingSystem",
                ["The measurement runner supports Windows only."],
                application,
                environment,
                methodology,
                samples,
                options);
        }

        if (string.IsNullOrWhiteSpace(options.PrivilegeContext))
        {
            return CreateFailureReport(
                "PrivilegeContextMissing",
                ["Privilege context must be recorded."],
                application,
                environment,
                methodology,
                samples,
                options);
        }

        if (environment.TotalPhysicalMemoryBytes is null or <= 0 ||
            environment.AvailablePhysicalMemoryBytesAtStart is null)
        {
            return CreateFailureReport(
                "EnvironmentProbeFailed",
                ["Physical memory could not be read."],
                application,
                environment,
                methodology,
                samples,
                options);
        }

        if (!File.Exists(options.ExecutablePath))
        {
            return CreateFailureReport(
                "ExecutableMissing",
                ["The packaged executable was not found."],
                application,
                environment,
                methodology,
                samples,
                options);
        }

        try
        {
            var metadata = PackageMetadataReader.ReadFromPackageDirectory(
                Path.GetDirectoryName(options.ExecutablePath) ?? string.Empty);
            application = new ApplicationInfo
            {
                Name = metadata.Application,
                Version = metadata.Version,
                SourceCommit = metadata.SourceCommit,
                TargetRid = metadata.TargetRid,
                Configuration = metadata.Configuration,
                SdkVersion = metadata.SdkVersion,
                SigningStatus = metadata.SigningStatus,
                BuildKind = metadata.BuildKind,
                RuntimeMicrosoftNetCoreApp = metadata.RuntimeMicrosoftNetCoreApp,
                RuntimeMicrosoftWindowsDesktopApp = metadata.RuntimeMicrosoftWindowsDesktopApp
            };
        }
        catch (MeasurementFailureException exception)
        {
            return CreateFailureReport(
                exception.Code,
                ["Package provenance metadata could not be read."],
                application,
                environment,
                methodology,
                samples,
                options);
        }

        for (var index = 1; index <= options.Samples; index++)
        {
            var sample = RunSample(index, options);
            samples.Add(sample);
            if (sample.Outcome != MeasurementKinds.CompletedOutcome)
            {
                break;
            }
        }

        var finalEnvironment = environment with
        {
            AvailablePhysicalMemoryBytesAtEnd = TryReadMemory()?.AvailablePhysicalMemoryBytes
        };
        var summary = MeasurementSummary.Evaluate(samples, options.Samples);
        var observations = MeasurementSummary.BuildPerformanceObservations(
            summary,
            finalEnvironment.TotalPhysicalMemoryBytes);

        return new MeasurementReport
        {
            MeasurementStatus = summary.Passed ? "Passed" : "Failed",
            FailureCode = summary.FailureCode,
            FailureDetails = summary.FailureDetails,
            Application = application,
            Environment = finalEnvironment,
            Methodology = methodology,
            Samples = samples,
            Summary = summary,
            PerformanceObservations = observations
        };
    }

    public static MeasurementReport CreateFailureReport(
        string failureCode,
        IReadOnlyList<string> failureDetails,
        ApplicationInfo application,
        EnvironmentInfo environment,
        MethodologyInfo methodology,
        IReadOnlyList<StartupIdleSample> samples,
        MeasurementRunOptions options)
    {
        var summary = MeasurementSummary.Evaluate(samples, Math.Max(1, options.Samples));
        if (summary.Passed)
        {
            summary = summary with
            {
                Passed = false,
                FailureCode = failureCode,
                FailureDetails = failureDetails
            };
        }
        else
        {
            summary = summary with
            {
                Passed = false,
                FailureCode = failureCode,
                FailureDetails = failureDetails
            };
        }

        return new MeasurementReport
        {
            MeasurementStatus = "Failed",
            FailureCode = failureCode,
            FailureDetails = failureDetails,
            Application = application,
            Environment = environment,
            Methodology = methodology,
            Samples = samples,
            Summary = summary,
            PerformanceObservations = MeasurementSummary.BuildPerformanceObservations(
                summary,
                environment.TotalPhysicalMemoryBytes)
        };
    }

    private static MethodologyInfo BuildMethodology(MeasurementRunOptions options) => new()
    {
        ReadinessDefinition =
            "The application opens the LAPTOPCARE_READINESS_EVENT named event (prefix " +
            ReadinessEventPrefix + ") only when that opt-in environment variable is set by this harness. " +
            "The application signals it after the main window is shown and loaded, the launch Quick Scan has " +
            "completed, activity history has loaded, and the WPF dispatcher has processed queued render and " +
            "binding work at ContextIdle priority. A process ID or window handle alone is not readiness.",
        StartupTimingDefinition =
            "Monotonic stopwatch interval from immediately before Process.Start of the packaged executable " +
            "until the readiness event is signaled. Process launch overhead is included.",
        CacheState =
            "OS file-cache state is not controlled. The first measured launch uses a fresh temporary profile " +
            "(first measured launch), and later samples are repeat launches in the same profile. These are not " +
            "claimed as cold-cache or warm-cache measurements.",
        IdleMemoryDefinition =
            "Process private memory (PrivateMemorySize64) read after the settling interval, with a second " +
            "reading after the idle interval. The page is the Home dashboard; no maintenance tool is opened.",
        IdleCpuDefinition =
            "Process total processor time delta divided by wall-clock idle interval, divided by logical processor " +
            "count and multiplied by 100. This is average process CPU use as a percentage of total logical " +
            "processor capacity over the idle interval.",
        ShutdownDefinition =
            "After measurement the harness requests CloseMainWindow, waits for exit, and requires exit code 0 " +
            "within the close timeout. Otherwise it terminates the process it started and records a failure.",
        FailurePolicy =
            "Any failed launch, readiness timeout, unexpected exit, invalid measurement, close timeout or " +
            "non-zero close exit fails the measurement. Roadmap target comparisons are reported separately and " +
            "do not gate the run.",
        RequestedSampleCount = options.Samples,
        SettlingIntervalMilliseconds = options.SettleMilliseconds,
        IdleIntervalMilliseconds = options.IdleMilliseconds,
        StartupTimeoutMilliseconds = options.StartupTimeoutMilliseconds,
        CloseTimeoutMilliseconds = options.CloseTimeoutMilliseconds
    };

    private static StartupIdleSample RunSample(int sampleIndex, MeasurementRunOptions options)
    {
        var launchKind = sampleIndex == 1
            ? MeasurementKinds.FirstMeasuredLaunch
            : MeasurementKinds.RepeatLaunch;
        var startedUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var eventName = ReadinessEventPrefix + Guid.NewGuid().ToString("N");
        EventWaitHandle? readiness = null;
        Process? process = null;

        string? failureStage = null;
        string? failureKind = null;
        int? exitCode = null;
        double? startupMilliseconds = null;
        long? settledPrivateMemoryBytes = null;
        long? endIdlePrivateMemoryBytes = null;
        double? averageIdleCpuPercent = null;
        long? idleWindowMilliseconds = null;

        void Fail(string stage, string kind, int? processExitCode = null)
        {
            if (failureStage is not null)
            {
                return;
            }

            failureStage = stage;
            failureKind = kind;
            exitCode = processExitCode;
        }

        try
        {
            readiness = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
            var startInfo = new ProcessStartInfo
            {
                FileName = options.ExecutablePath,
                WorkingDirectory = Path.GetDirectoryName(options.ExecutablePath) ?? string.Empty,
                UseShellExecute = false
            };
            startInfo.Environment[ReadinessEnvironmentVariable] = eventName;

            var startupWatch = Stopwatch.StartNew();
            try
            {
                process = Process.Start(startInfo);
            }
            catch (Exception)
            {
                Fail(MeasurementKinds.FailureStageStartup, MeasurementKinds.FailureKindProcessStartFailed);
            }

            if (process is null)
            {
                Fail(MeasurementKinds.FailureStageStartup, MeasurementKinds.FailureKindProcessStartFailed);
            }
            else
            {
                var readinessSeen = false;
                while (startupWatch.ElapsedMilliseconds < options.StartupTimeoutMilliseconds)
                {
                    if (readiness.WaitOne(20))
                    {
                        readinessSeen = true;
                        break;
                    }

                    if (process.HasExited)
                    {
                        Fail(
                            MeasurementKinds.FailureStageStartup,
                            MeasurementKinds.FailureKindProcessExitedBeforeReadiness,
                            process.ExitCode);
                        break;
                    }
                }

                if (failureStage is null && !readinessSeen)
                {
                    startupWatch.Stop();
                    if (process.HasExited)
                    {
                        Fail(
                            MeasurementKinds.FailureStageStartup,
                            MeasurementKinds.FailureKindProcessExitedBeforeReadiness,
                            process.ExitCode);
                    }
                    else
                    {
                        Fail(
                            MeasurementKinds.FailureStageStartup,
                            MeasurementKinds.FailureKindStartupTimeout);
                    }
                }

                if (failureStage is null)
                {
                    startupWatch.Stop();
                    startupMilliseconds = startupWatch.Elapsed.TotalMilliseconds;

                    if (process.HasExited)
                    {
                        Fail(
                            MeasurementKinds.FailureStageStartup,
                            MeasurementKinds.FailureKindProcessExitedAfterReadiness,
                            process.ExitCode);
                    }
                }

                if (failureStage is null &&
                    !WaitWhileAlive(process, options.SettleMilliseconds))
                {
                    Fail(
                        MeasurementKinds.FailureStageSettling,
                        MeasurementKinds.FailureKindProcessExitedDuringSettling,
                        SafeExitCode(process));
                }

                if (failureStage is null)
                {
                    process.Refresh();
                    settledPrivateMemoryBytes = process.PrivateMemorySize64;
                    var cpuStart = process.TotalProcessorTime;
                    var idleWatch = Stopwatch.StartNew();
                    var stayedAlive = WaitWhileAlive(process, options.IdleMilliseconds);
                    idleWatch.Stop();
                    idleWindowMilliseconds = (long)Math.Round(idleWatch.Elapsed.TotalMilliseconds);
                    if (!stayedAlive)
                    {
                        Fail(
                            MeasurementKinds.FailureStageIdle,
                            MeasurementKinds.FailureKindProcessExitedDuringIdle,
                            SafeExitCode(process));
                    }
                    else
                    {
                        process.Refresh();
                        var cpuEnd = process.TotalProcessorTime;
                        endIdlePrivateMemoryBytes = process.PrivateMemorySize64;
                        try
                        {
                            averageIdleCpuPercent = IdleCpuCalculator.CalculateAveragePercent(
                                cpuEnd - cpuStart,
                                idleWatch.Elapsed,
                                System.Environment.ProcessorCount);
                        }
                        catch (Exception)
                        {
                            Fail(
                                MeasurementKinds.FailureStageIdle,
                                MeasurementKinds.FailureKindInvalidMeasurement);
                        }

                        if (failureStage is null &&
                            (settledPrivateMemoryBytes is null or <= 0 ||
                             endIdlePrivateMemoryBytes is null or <= 0 ||
                             averageIdleCpuPercent is null ||
                             !double.IsFinite(averageIdleCpuPercent.Value) ||
                             startupMilliseconds is null or <= 0))
                        {
                            Fail(
                                MeasurementKinds.FailureStageIdle,
                                MeasurementKinds.FailureKindInvalidMeasurement);
                        }
                    }
                }

                if (failureStage is null)
                {
                    var closeRequested = false;
                    try
                    {
                        closeRequested = process.CloseMainWindow();
                    }
                    catch (Exception)
                    {
                        Fail(
                            MeasurementKinds.FailureStageShutdown,
                            MeasurementKinds.FailureKindUnexpectedProcessError);
                    }

                    if (failureStage is null && !closeRequested)
                    {
                        Fail(
                            MeasurementKinds.FailureStageShutdown,
                            MeasurementKinds.FailureKindCloseRequestFailed);
                    }

                    if (failureStage is null && !process.WaitForExit(options.CloseTimeoutMilliseconds))
                    {
                        Fail(
                            MeasurementKinds.FailureStageShutdown,
                            MeasurementKinds.FailureKindCloseTimeout);
                    }

                    if (failureStage is null)
                    {
                        var actualExitCode = process.ExitCode;
                        if (actualExitCode != 0)
                        {
                            Fail(
                                MeasurementKinds.FailureStageShutdown,
                                MeasurementKinds.FailureKindNonZeroExit,
                                actualExitCode);
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            Fail(MeasurementKinds.FailureStageStartup, MeasurementKinds.FailureKindUnexpectedProcessError);
        }
        finally
        {
            if (process is not null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(5000);
                    }
                }
                catch (Exception)
                {
                    // Best-effort cleanup of the process started by this sample.
                }

                process.Dispose();
            }

            readiness?.Dispose();
        }

        var completed = failureStage is null;
        return new StartupIdleSample
        {
            SampleIndex = sampleIndex,
            LaunchKind = launchKind,
            StartedUtc = startedUtc,
            Outcome = completed ? MeasurementKinds.CompletedOutcome : MeasurementKinds.FailedOutcome,
            FailureStage = failureStage,
            FailureKind = failureKind,
            ExitCode = completed ? 0 : exitCode,
            StartupMilliseconds = startupMilliseconds,
            SettledPrivateMemoryBytes = settledPrivateMemoryBytes,
            EndIdlePrivateMemoryBytes = endIdlePrivateMemoryBytes,
            AverageIdleCpuPercent = averageIdleCpuPercent,
            IdleWindowMilliseconds = idleWindowMilliseconds
        };
    }

    private static bool WaitWhileAlive(Process process, int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds)
        {
            if (process.HasExited)
            {
                return false;
            }

            var remaining = milliseconds - (int)watch.ElapsedMilliseconds;
            Thread.Sleep(Math.Clamp(remaining, 1, 50));
        }

        return !process.HasExited;
    }

    private static int? SafeExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static EnvironmentInfo CaptureEnvironment(MeasurementRunOptions options)
    {
        var memory = TryReadMemory();
        return new EnvironmentInfo
        {
            OsVersion = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeVersion = System.Environment.Version.ToString(),
            LogicalProcessorCount = System.Environment.ProcessorCount,
            TotalPhysicalMemoryBytes = memory?.TotalPhysicalMemoryBytes,
            AvailablePhysicalMemoryBytesAtStart = memory?.AvailablePhysicalMemoryBytes,
            AvailablePhysicalMemoryBytesAtEnd = null,
            PrivilegeContext = options.PrivilegeContext,
            AdministratorRoleInToken = options.AdministratorRoleInToken,
            TokenElevated = options.TokenElevated,
            InteractiveSession = options.InteractiveSession
        };
    }

    private static MemoryStatus? TryReadMemory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };
            if (!GlobalMemoryStatusEx(ref status))
            {
                return null;
            }

            if (status.TotalPhys <= 0)
            {
                return null;
            }

            return new MemoryStatus(
                checked((long)Math.Min(status.TotalPhys, (ulong)long.MaxValue)),
                checked((long)Math.Min(status.AvailPhys, (ulong)long.MaxValue)));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private sealed record MemoryStatus(long TotalPhysicalMemoryBytes, long AvailablePhysicalMemoryBytes);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
