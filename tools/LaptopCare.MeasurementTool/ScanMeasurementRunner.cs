using System.Diagnostics;
using System.Globalization;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;

namespace LaptopCare.MeasurementTool;

public sealed record ScanMeasurementOptions
{
    public string SourceCommit { get; init; } = string.Empty;
    public string ApplicationVersion { get; init; } = string.Empty;
    public int FullScanSamples { get; init; } = 3;
    public int CancellationSamples { get; init; } = 3;
    public int MemorySampleIntervalMilliseconds { get; init; } = 20;
    public int ScanTimeoutMilliseconds { get; init; } = 60000;
    public int CancellationTimeoutMilliseconds { get; init; } = 10000;
    public int MaxConcurrency { get; init; } = StorageAnalysisService.DefaultMaxConcurrency;
    public int FixtureSeed { get; init; } = ScanFixturePlan.DefaultSeed;
    public ScanFixturePlan? FixturePlan { get; init; }
    public string PrivilegeContext { get; init; } = string.Empty;
    public bool AdministratorRoleInToken { get; init; }
    public bool TokenElevated { get; init; }
    public bool InteractiveSession { get; init; }
}

public static class ScanMeasurementRunner
{
    public static async Task<ScanMeasurementReport> RunAsync(
        ScanMeasurementOptions options,
        IStorageFileSystem fileSystem,
        IScanFixtureFactory fixtureFactory,
        string temporaryParentDirectory,
        Func<long>? readPrivateMemoryBytes = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(fixtureFactory);

        utcNow ??= static () => DateTimeOffset.UtcNow;
        CurrentProcessMemoryReader? ownedMemoryReader = null;
        if (readPrivateMemoryBytes is null)
        {
            ownedMemoryReader = new CurrentProcessMemoryReader();
            readPrivateMemoryBytes = ownedMemoryReader.Read;
        }

        var plan = options.FixturePlan ?? ScanFixturePlan.Default.WithSeed(options.FixtureSeed);
        var fixtureInfo = plan.Info;
        var application = BuildApplicationInfo(options);
        var methodology = BuildMethodology(options);
        var environment = RunnerEnvironment.Capture(
            options.PrivilegeContext,
            options.AdministratorRoleInToken,
            options.TokenElevated,
            options.InteractiveSession);
        var samples = new List<ScanSample>();
        var cleanupVerified = true;

        try
        {
            var validationFailure = ValidateOptions(options);
            if (validationFailure is not null)
            {
                return CreateFailureReport(
                    "InvalidOptions",
                    [validationFailure],
                    application,
                    environment,
                    fixtureInfo,
                    methodology,
                    samples,
                    cleanupVerified);
            }

            if (OperatingSystem.IsWindows() &&
                (environment.TotalPhysicalMemoryBytes is null or <= 0 ||
                 environment.AvailablePhysicalMemoryBytesAtStart is null))
            {
                return CreateFailureReport(
                    ScanMeasurementKinds.FailureKindEnvironmentProbeFailed,
                    ["Physical memory could not be read."],
                    application,
                    environment,
                    fixtureInfo,
                    methodology,
                    samples,
                    cleanupVerified);
            }

            IScanFixture? fixture;
            try
            {
                fixture = fixtureFactory.Create(plan, temporaryParentDirectory);
            }
            catch (Exception)
            {
                return CreateFailureReport(
                    ScanMeasurementKinds.FailureKindFixtureCreationFailed,
                    ["The synthetic fixture could not be created."],
                    application,
                    environment,
                    fixtureInfo,
                    methodology,
                    samples,
                    cleanupVerified);
            }

            cleanupVerified = false;
            try
            {
                if (string.IsNullOrWhiteSpace(fixture.RootPath))
                {
                    return CreateFailureReport(
                        ScanMeasurementKinds.FailureKindFixtureCreationFailed,
                        ["The synthetic fixture root was not available."],
                        application,
                        environment,
                        fixtureInfo,
                        methodology,
                        samples,
                        cleanupVerified);
                }

                var fixtureForRun = fixture;
                var fixtureRoot = fixture.RootPath;
                var sampleIndex = 0;
                for (var index = 0; index < options.FullScanSamples; index++)
                {
                    var sample = await RunFullScanSampleAsync(
                        ++sampleIndex,
                        options,
                        fileSystem,
                        fixtureRoot,
                        fixtureInfo,
                        readPrivateMemoryBytes,
                        utcNow).ConfigureAwait(false);
                    samples.Add(sample);
                    if (sample.Outcome != ScanMeasurementKinds.CompletedOutcome)
                    {
                        break;
                    }
                }

                if (samples.Count == options.FullScanSamples &&
                    samples.All(static sample => sample.Outcome == ScanMeasurementKinds.CompletedOutcome))
                {
                    for (var index = 0; index < options.CancellationSamples; index++)
                    {
                        var sample = await RunCancellationSampleAsync(
                            ++sampleIndex,
                            options,
                            fileSystem,
                            fixtureRoot,
                            fixtureInfo,
                            readPrivateMemoryBytes,
                            utcNow).ConfigureAwait(false);
                        samples.Add(sample);
                        if (sample.Outcome != ScanMeasurementKinds.CompletedOutcome)
                        {
                            break;
                        }
                    }
                }
            }
            finally
            {
                try
                {
                    fixture.Dispose();
                    cleanupVerified = fixture.CleanupSucceeded;
                }
                catch (Exception)
                {
                    cleanupVerified = false;
                }
            }

            var finalEnvironment = environment with
            {
                AvailablePhysicalMemoryBytesAtEnd = RunnerEnvironment.TryReadPhysicalMemory()?.AvailablePhysicalMemoryBytes
            };
            var summary = ScanMeasurementSummary.Evaluate(
                samples,
                options.FullScanSamples,
                options.CancellationSamples,
                fixtureInfo,
                cleanupVerified);
            return new ScanMeasurementReport
            {
                MeasurementStatus = summary.Passed ? "Passed" : "Failed",
                FailureCode = summary.FailureCode,
                FailureDetails = summary.FailureDetails,
                Application = application,
                Environment = finalEnvironment,
                Fixture = fixtureInfo,
                Methodology = methodology,
                FixtureCleanupVerified = cleanupVerified,
                Samples = samples,
                Summary = summary,
                Observations = BuildObservations(finalEnvironment)
            };
        }
        finally
        {
            ownedMemoryReader?.Dispose();
        }
    }

    public static ScanMeasurementReport CreateFailureReport(
        string failureCode,
        IReadOnlyList<string> failureDetails,
        ScanApplicationInfo application,
        EnvironmentInfo environment,
        ScanFixtureInfo fixture,
        ScanMethodologyInfo methodology,
        IReadOnlyList<ScanSample> samples,
        bool fixtureCleanupVerified)
    {
        var details = failureDetails.ToList();
        if (!fixtureCleanupVerified)
        {
            details.Add("Fixture cleanup was not verified.");
        }

        return new ScanMeasurementReport
        {
            MeasurementStatus = "Failed",
            FailureCode = failureCode,
            FailureDetails = details,
            Application = application,
            Environment = environment,
            Fixture = fixture,
            Methodology = methodology,
            FixtureCleanupVerified = fixtureCleanupVerified,
            Samples = samples,
            Summary = new ScanSummaryResult
            {
                Passed = false,
                FailureCode = failureCode,
                FailureDetails = details
            },
            Observations = BuildObservations(environment)
        };
    }

    public static ScanApplicationInfo BuildApplicationInfo(ScanMeasurementOptions options) => new()
    {
        Name = "LaptopCare",
        Version = options.ApplicationVersion,
        SourceCommit = options.SourceCommit,
        RuntimeVersion = System.Environment.Version.ToString(),
        ScanServiceAssemblyVersion = typeof(StorageAnalysisService).Assembly.GetName().Version?.ToString(3) ?? "Unknown"
    };

    private static string? ValidateOptions(ScanMeasurementOptions options)
    {
        if (options.SourceCommit.Length != 40 ||
            options.SourceCommit.Any(static character => !Uri.IsHexDigit(character)) ||
            options.SourceCommit.Any(char.IsUpper))
        {
            return "Source commit must be a full lowercase 40-character hexadecimal SHA.";
        }

        if (string.IsNullOrWhiteSpace(options.ApplicationVersion) ||
            options.ApplicationVersion.Length > 100 ||
            options.ApplicationVersion.Any(char.IsControl))
        {
            return "Application version is required and must be concise.";
        }

        if (options.FullScanSamples is < 1 or > 10 || options.CancellationSamples is < 1 or > 10)
        {
            return "Full-scan and cancellation sample counts must be between 1 and 10.";
        }

        if (options.MemorySampleIntervalMilliseconds is < 1 or > 1000)
        {
            return "Memory sample interval must be between 1 and 1000 ms.";
        }

        if (options.ScanTimeoutMilliseconds is < 1 or > 300000)
        {
            return "Scan timeout must be between 1 and 300000 ms.";
        }

        if (options.CancellationTimeoutMilliseconds is < 1 or > 60000)
        {
            return "Cancellation timeout must be between 1 and 60000 ms.";
        }

        if (options.MaxConcurrency is < StorageAnalysisService.MinimumMaxConcurrency or > StorageAnalysisService.MaximumMaxConcurrency)
        {
            return "Max concurrency must be between 2 and 8.";
        }

        if (string.IsNullOrWhiteSpace(options.PrivilegeContext) || options.PrivilegeContext.Length > 100)
        {
            return "Privilege context must be recorded.";
        }

        return null;
    }

    private static async Task<ScanSample> RunFullScanSampleAsync(
        int sampleIndex,
        ScanMeasurementOptions options,
        IStorageFileSystem fileSystem,
        string fixtureRoot,
        ScanFixtureInfo fixture,
        Func<long> readPrivateMemoryBytes,
        Func<DateTimeOffset> utcNow)
    {
        var startedUtc = utcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());
        var progress = new ObservingProgress();
        using var sampler = new PeakMemorySampler(readPrivateMemoryBytes, options.MemorySampleIntervalMilliseconds);
        sampler.Start();
        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = new CancellationTokenSource();
        var request = new StorageScanRequest(fixtureRoot, StorageExclusionSet.Empty, options.MaxConcurrency);
        StorageScanResult? result = null;
        var timedOut = false;
        var unexpected = false;
        var taskStillRunning = false;
        try
        {
            var scanTask = service.ScanAsync(request, progress, timeoutCts.Token);
            var timeoutDelay = Task.Delay(options.ScanTimeoutMilliseconds);
            var first = await Task.WhenAny(scanTask, timeoutDelay).ConfigureAwait(false);
            if (first == scanTask)
            {
                result = await scanTask.ConfigureAwait(false);
            }
            else
            {
                timedOut = true;
                timeoutCts.Cancel();
                var cleanup = await Task.WhenAny(
                    scanTask,
                    Task.Delay(options.CancellationTimeoutMilliseconds)).ConfigureAwait(false);
                if (cleanup == scanTask)
                {
                    try
                    {
                        result = await scanTask.ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        unexpected = true;
                    }
                }
                else
                {
                    taskStillRunning = true;
                }
            }
        }
        catch (Exception)
        {
            unexpected = true;
        }

        stopwatch.Stop();
        var sampling = sampler.Stop();
        var gateReleased = !taskStillRunning && !service.IsScanning;
        var failureStage = (string?)null;
        var failureKind = (string?)null;
        void Fail(string kind)
        {
            failureStage ??= ScanMeasurementKinds.FailureStageFullScan;
            failureKind ??= kind;
        }

        if (timedOut)
        {
            Fail(ScanMeasurementKinds.FailureKindScanTimeout);
        }
        else if (unexpected)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanError);
        }
        else if (result is null)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanResult);
        }
        else if (result.Outcome == StorageScanOutcome.Inaccessible)
        {
            Fail(ScanMeasurementKinds.FailureKindScopeRejected);
        }
        else if (result.Outcome == StorageScanOutcome.Cancelled)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedCancellation);
        }
        else if (result.Outcome == StorageScanOutcome.Partial)
        {
            Fail(ScanMeasurementKinds.FailureKindIncompleteScan);
        }
        else if (result.Outcome != StorageScanOutcome.Complete)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanResult);
        }
        else if (result.Totals.FileCount == 0)
        {
            Fail(ScanMeasurementKinds.FailureKindEmptyScan);
        }
        else if (!MatchesExpectedResult(result, fixture))
        {
            Fail(ScanMeasurementKinds.FailureKindExpectedResultMismatch);
        }
        else if (sampling.ReaderFailed ||
                 sampling.SampleCount <= 0 ||
                 sampling.BaselinePrivateMemoryBytes <= 0 ||
                 sampling.PeakPrivateMemoryBytes <= 0 ||
                 sampling.PeakPrivateMemoryBytes < sampling.BaselinePrivateMemoryBytes ||
                 stopwatch.Elapsed.TotalMilliseconds <= 0)
        {
            Fail(ScanMeasurementKinds.FailureKindInvalidMeasurement);
        }
        else if (!gateReleased)
        {
            Fail(ScanMeasurementKinds.FailureKindResourcesNotReleased);
        }

        var completed = failureStage is null;
        return new ScanSample
        {
            SampleIndex = sampleIndex,
            SampleKind = ScanMeasurementKinds.FullScan,
            StartedUtc = startedUtc,
            Outcome = completed ? ScanMeasurementKinds.CompletedOutcome : ScanMeasurementKinds.FailedOutcome,
            FailureStage = failureStage,
            FailureKind = failureKind,
            ScanMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            BaselinePrivateMemoryBytes = sampling.BaselinePrivateMemoryBytes,
            PeakPrivateMemoryBytes = sampling.PeakPrivateMemoryBytes,
            MemorySampleCount = sampling.SampleCount,
            FilesScanned = result?.Totals.FileCount,
            DirectoriesScanned = result?.Totals.DirectoryCount,
            LogicalBytes = result?.Totals.LogicalBytes,
            SkippedTotalCount = result?.SkippedTotalCount,
            ResultOutcome = result?.Outcome.ToString(),
            ScanGateReleased = gateReleased
        };
    }

    private static async Task<ScanSample> RunCancellationSampleAsync(
        int sampleIndex,
        ScanMeasurementOptions options,
        IStorageFileSystem fileSystem,
        string fixtureRoot,
        ScanFixtureInfo fixture,
        Func<long> readPrivateMemoryBytes,
        Func<DateTimeOffset> utcNow)
    {
        var startedUtc = utcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        var service = new StorageAnalysisService(fileSystem, new SystemClock());
        var progress = new ObservingProgress();
        using var sampler = new PeakMemorySampler(readPrivateMemoryBytes, options.MemorySampleIntervalMilliseconds);
        sampler.Start();
        var stopwatch = Stopwatch.StartNew();
        using var cancellationCts = new CancellationTokenSource();
        var request = new StorageScanRequest(fixtureRoot, StorageExclusionSet.Empty, options.MaxConcurrency);
        StorageScanResult? result = null;
        var progressObserved = false;
        var activeAtCancel = false;
        var cancelRequested = false;
        var tooLate = false;
        var timedOut = false;
        var cancellationTimedOut = false;
        var unexpected = false;
        var taskStillRunning = false;
        var gateReleased = true;
        double? cancellationLatency = null;

        try
        {
            var scanTask = service.ScanAsync(request, progress, cancellationCts.Token);
            var timeoutDelay = Task.Delay(options.ScanTimeoutMilliseconds);
            var first = await Task.WhenAny(progress.FirstObserved.Task, scanTask, timeoutDelay).ConfigureAwait(false);
            if (first == scanTask)
            {
                tooLate = true;
                try
                {
                    result = await scanTask.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    unexpected = true;
                }
            }
            else if (first == timeoutDelay)
            {
                timedOut = true;
                cancellationCts.Cancel();
                var cleanup = await Task.WhenAny(
                    scanTask,
                    Task.Delay(options.CancellationTimeoutMilliseconds)).ConfigureAwait(false);
                if (cleanup == scanTask)
                {
                    try
                    {
                        result = await scanTask.ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        unexpected = true;
                    }
                }
                else
                {
                    taskStillRunning = true;
                }
            }
            else
            {
                progressObserved = true;
                if (scanTask.IsCompleted)
                {
                    tooLate = true;
                    try
                    {
                        result = await scanTask.ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        unexpected = true;
                    }
                }
                else
                {
                    var snapshot = progress.Latest;
                    if (snapshot is not null && IsProgressComplete(snapshot, fixture))
                    {
                        tooLate = true;
                        var wait = await Task.WhenAny(
                            scanTask,
                            Task.Delay(options.CancellationTimeoutMilliseconds)).ConfigureAwait(false);
                        if (wait == scanTask)
                        {
                            try
                            {
                                result = await scanTask.ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                unexpected = true;
                            }
                        }
                        else
                        {
                            taskStillRunning = true;
                        }
                    }
                    else
                    {
                        activeAtCancel = !scanTask.IsCompleted;
                        cancelRequested = true;
                        var cancellationWatch = Stopwatch.StartNew();
                        cancellationCts.Cancel();
                        var wait = await Task.WhenAny(
                            scanTask,
                            Task.Delay(options.CancellationTimeoutMilliseconds)).ConfigureAwait(false);
                        if (wait == scanTask)
                        {
                            cancellationWatch.Stop();
                            cancellationLatency = cancellationWatch.Elapsed.TotalMilliseconds;
                            try
                            {
                                result = await scanTask.ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                unexpected = true;
                            }
                        }
                        else
                        {
                            cancellationTimedOut = true;
                            taskStillRunning = true;
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            unexpected = true;
        }

        stopwatch.Stop();
        var sampling = sampler.Stop();
        gateReleased = !taskStillRunning && !service.IsScanning;
        var failureStage = (string?)null;
        var failureKind = (string?)null;
        void Fail(string kind)
        {
            failureStage ??= ScanMeasurementKinds.FailureStageCancellation;
            failureKind ??= kind;
        }

        if (timedOut)
        {
            Fail(ScanMeasurementKinds.FailureKindScanTimeout);
        }
        else if (cancellationTimedOut)
        {
            Fail(ScanMeasurementKinds.FailureKindCancellationTimeout);
        }
        else if (unexpected)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanError);
        }
        else if (tooLate || !progressObserved || !cancelRequested || !activeAtCancel)
        {
            Fail(ScanMeasurementKinds.FailureKindCancellationTooLate);
        }
        else if (result is null)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanResult);
        }
        else if (result.Outcome == StorageScanOutcome.Inaccessible)
        {
            Fail(ScanMeasurementKinds.FailureKindScopeRejected);
        }
        else if (result.Outcome == StorageScanOutcome.Partial)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanResult);
        }
        else if (result.Outcome == StorageScanOutcome.Complete)
        {
            Fail(ScanMeasurementKinds.FailureKindCancellationTooLate);
        }
        else if (result.Outcome != StorageScanOutcome.Cancelled)
        {
            Fail(ScanMeasurementKinds.FailureKindUnexpectedScanResult);
        }
        else if (result.Totals.FileCount >= fixture.FileCount &&
                 result.Totals.DirectoryCount >= fixture.DirectoryCount)
        {
            Fail(ScanMeasurementKinds.FailureKindCancellationDidNotInterruptWork);
        }
        else if (result.SkippedTotalCount != 0)
        {
            Fail(ScanMeasurementKinds.FailureKindExpectedResultMismatch);
        }
        else if (cancellationLatency is null or <= 0 ||
                 sampling.ReaderFailed ||
                 sampling.SampleCount <= 0 ||
                 sampling.BaselinePrivateMemoryBytes <= 0 ||
                 sampling.PeakPrivateMemoryBytes <= 0 ||
                 sampling.PeakPrivateMemoryBytes < sampling.BaselinePrivateMemoryBytes ||
                 stopwatch.Elapsed.TotalMilliseconds <= 0)
        {
            Fail(ScanMeasurementKinds.FailureKindInvalidMeasurement);
        }
        else if (!gateReleased)
        {
            Fail(ScanMeasurementKinds.FailureKindResourcesNotReleased);
        }

        var completed = failureStage is null;
        return new ScanSample
        {
            SampleIndex = sampleIndex,
            SampleKind = ScanMeasurementKinds.Cancellation,
            StartedUtc = startedUtc,
            Outcome = completed ? ScanMeasurementKinds.CompletedOutcome : ScanMeasurementKinds.FailedOutcome,
            FailureStage = failureStage,
            FailureKind = failureKind,
            ScanMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            BaselinePrivateMemoryBytes = sampling.BaselinePrivateMemoryBytes,
            PeakPrivateMemoryBytes = sampling.PeakPrivateMemoryBytes,
            MemorySampleCount = sampling.SampleCount,
            FilesScanned = result?.Totals.FileCount,
            DirectoriesScanned = result?.Totals.DirectoryCount,
            LogicalBytes = result?.Totals.LogicalBytes,
            SkippedTotalCount = result?.SkippedTotalCount,
            ResultOutcome = result?.Outcome.ToString(),
            ScanGateReleased = gateReleased,
            CancellationRequested = cancelRequested,
            ProgressObservedBeforeCancel = progressObserved,
            ScanWasActiveAtCancellation = activeAtCancel,
            CancellationLatencyMilliseconds = cancellationLatency
        };
    }

    private static bool MatchesExpectedResult(StorageScanResult result, ScanFixtureInfo fixture) =>
        result.Outcome == StorageScanOutcome.Complete &&
        result.Files.Count == fixture.FileCount &&
        result.Totals.FileCount == fixture.FileCount &&
        result.Totals.DirectoryCount == fixture.DirectoryCount &&
        result.Totals.LogicalBytes == fixture.TotalLogicalBytes &&
        result.SkippedTotalCount == 0 &&
        result.Totals.DeduplicatedFileCount == 0 &&
        result.Totals.IdentityUnknownFileCount == 0 &&
        result.Totals.AllocatedUnknownFileCount == 0 &&
        result.RejectionReason == FolderScopeRejectionReason.None;

    private static bool IsProgressComplete(StorageScanProgress progress, ScanFixtureInfo fixture) =>
        progress.FilesScanned >= fixture.FileCount &&
        progress.DirectoriesScanned >= fixture.DirectoryCount;

    private static ScanMethodologyInfo BuildMethodology(ScanMeasurementOptions options) => new()
    {
        MeasurementScope =
            "Service-level measurement of the production StorageAnalysisService with the production " +
            "WindowsStorageFileSystem adapter in an isolated console benchmark process. It is not a " +
            "packaged-app GUI measurement and does not measure GUI responsiveness.",
        FixtureGeneration =
            "A deterministic synthetic fixture is generated inside a uniquely named, harness-owned temporary " +
            "directory. File names, directory names and file sizes are derived from the fixed seed without " +
            "random state. The report records counts, sizes, seed and resource limits but no fixture path. " +
            "Only that directory is scanned and only that directory is removed by the fixture cleanup.",
        ScopeValidation =
            "The fixture root is scanned with the production StorageAnalysisService and WindowsStorageFileSystem " +
            "only after the normal FolderScopePolicy validation through InspectRoot. No personal folder, other " +
            "temporary directory or protected location is scanned.",
        ExpectedResultVerification =
            "A full-scan sample is accepted only when the result outcome is Complete and the file count, " +
            "directory count, logical bytes, skipped count, identity deduplication and root rejection reason " +
            "match the expected fixture values. Failed, empty, partial, cancelled or mismatched scans are " +
            "recorded as failures and excluded from summary statistics.",
        ScanTiming =
            "A monotonic stopwatch starts immediately before the production scan call and stops after the scan " +
            "task completes with its workers joined and its operation gate released. A scan timeout bounds " +
            "execution and fails the sample.",
        MemorySampling =
            "Private process memory (PrivateMemorySize64) is read before the scan as a baseline and then sampled " +
            "on a background thread at the recorded interval until the scan completes. The reported peak is the " +
            "maximum sampled value, not an OS-maintained true peak; short spikes between samples can be missed. " +
            "It includes the benchmark process runtime, adapter and tool overhead.",
        CancellationTiming =
            "An explicit cancellation request is sent only after observable scan progress (at least one reported " +
            "file or directory and incomplete progress) while the scan task is still active. Latency is measured " +
            "from immediately before the cancellation request until the scan task completes with workers joined " +
            "and the operation gate released. The sample is accepted only if the result is Cancelled, the scan " +
            "did not finish before cancellation, the work is incomplete and no skipped items were reported. A " +
            "scan that completes before cancellation is requested is an invalid cancellation measurement.",
        CacheState =
            "OS file-cache state is not controlled and caches are not flushed. Repeated samples scan the same " +
            "fixture and are not claimed as cold-cache or warm-cache measurements.",
        FailurePolicy =
            "Fixture creation or cleanup failure, scan or cancellation timeout, cancellation too late, " +
            "unexpected or incomplete scan result, invalid measurement, resource release failure or count " +
            "mismatch fails the measurement. Measurement validity, expected results, bounded execution and " +
            "cleanup gate CI. Measured values are informational; the roadmap has no numeric scan target.",
        RequestedFullScanSamples = options.FullScanSamples,
        RequestedCancellationSamples = options.CancellationSamples,
        MemorySampleIntervalMilliseconds = options.MemorySampleIntervalMilliseconds,
        ScanTimeoutMilliseconds = options.ScanTimeoutMilliseconds,
        CancellationTimeoutMilliseconds = options.CancellationTimeoutMilliseconds,
        MaxConcurrency = options.MaxConcurrency
    };

    private static ScanPerformanceObservations BuildObservations(EnvironmentInfo environment) => new()
    {
        AcceptanceGate = false,
        Note =
            "Folder-scan observations are service-level synthetic-fixture measurements. They are informational " +
            "and do not gate the measurement; no roadmap numeric scan target exists. The roadmap documents " +
            "8 GiB and 32 GiB configurations; a runner that matches neither does not satisfy those targets. " +
            "These results do not measure packaged-app GUI behaviour.",
        RunnerIsDocumentedTargetConfiguration =
            MeasurementSummary.IsDocumentedTargetConfiguration(environment.TotalPhysicalMemoryBytes)
    };

    private sealed class ObservingProgress : IProgress<StorageScanProgress>
    {
        private readonly object _gate = new();
        private StorageScanProgress? _latest;

        public TaskCompletionSource FirstObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public StorageScanProgress? Latest
        {
            get
            {
                lock (_gate)
                {
                    return _latest;
                }
            }
        }

        public void Report(StorageScanProgress value)
        {
            lock (_gate)
            {
                _latest = value;
            }

            if (value.FilesScanned + value.DirectoriesScanned > 0)
            {
                FirstObserved.TrySetResult();
            }
        }
    }
}
