namespace LaptopCare.MeasurementTool;

public static class IdleCpuCalculator
{
    public static double CalculateAveragePercent(TimeSpan cpuDelta, TimeSpan elapsed, int logicalProcessorCount)
    {
        if (logicalProcessorCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalProcessorCount));
        }

        if (elapsed <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        }

        if (cpuDelta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(cpuDelta));
        }

        var capacitySeconds = elapsed.TotalSeconds * logicalProcessorCount;
        if (cpuDelta.TotalSeconds > capacitySeconds + 0.000001)
        {
            throw new ArgumentOutOfRangeException(nameof(cpuDelta));
        }

        var percent = cpuDelta.TotalSeconds / elapsed.TotalSeconds / logicalProcessorCount * 100.0;
        if (!double.IsFinite(percent) || percent < 0 || percent > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(cpuDelta));
        }

        return Math.Clamp(percent, 0, 100);
    }
}

public static class MeasurementSummary
{
    public static MeasurementSummaryResult Evaluate(IReadOnlyList<StartupIdleSample> samples, int requestedSampleCount)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var details = new List<string>();
        var validCompleted = new List<StartupIdleSample>();
        string? failureCode = null;

        if (requestedSampleCount <= 0)
        {
            return new MeasurementSummaryResult
            {
                Passed = false,
                FailureCode = "InvalidRequestedSampleCount",
                FailureDetails = ["Requested sample count must be positive."]
            };
        }

        if (samples.Count != requestedSampleCount)
        {
            failureCode = "SampleCountMismatch";
            details.Add($"Requested {requestedSampleCount} samples but received {samples.Count}.");
        }

        foreach (var sample in samples)
        {
            if (sample is null)
            {
                failureCode ??= "InvalidSample";
                details.Add("A sample entry was missing.");
                continue;
            }

            if (sample.Outcome != MeasurementKinds.CompletedOutcome)
            {
                failureCode = "SampleFailed";
                var stage = string.IsNullOrWhiteSpace(sample.FailureStage) ? "Unknown" : sample.FailureStage;
                var kind = string.IsNullOrWhiteSpace(sample.FailureKind) ? "Unknown" : sample.FailureKind;
                details.Add($"Sample {sample.SampleIndex} failed at {stage} ({kind}).");
                continue;
            }

            var invalidReason = FindInvalidReason(sample);
            if (invalidReason is not null)
            {
                if (failureCode is null or "SampleCountMismatch")
                {
                    failureCode = "InvalidSample";
                }

                details.Add($"Sample {sample.SampleIndex} has an invalid measurement ({invalidReason}).");
                continue;
            }

            validCompleted.Add(sample);
        }

        var completed = validCompleted
            .OrderBy(sample => sample.SampleIndex)
            .ToArray();

        var startupSummaries = Summarize(completed.Select(sample => sample.StartupMilliseconds!.Value));
        var firstMeasured = completed
            .Where(sample => sample.LaunchKind == MeasurementKinds.FirstMeasuredLaunch)
            .Select(sample => (double?)sample.StartupMilliseconds!.Value)
            .FirstOrDefault();
        var repeatStartup = Summarize(completed
            .Where(sample => sample.LaunchKind == MeasurementKinds.RepeatLaunch)
            .Select(sample => sample.StartupMilliseconds!.Value));
        var memory = Summarize(completed.Select(sample => (double)sample.SettledPrivateMemoryBytes!.Value));
        var cpu = Summarize(completed.Select(sample => sample.AverageIdleCpuPercent!.Value));

        return new MeasurementSummaryResult
        {
            Passed = failureCode is null,
            FailureCode = failureCode,
            FailureDetails = details,
            StartupMilliseconds = startupSummaries,
            FirstMeasuredStartupMilliseconds = firstMeasured,
            RepeatStartupMilliseconds = repeatStartup,
            SettledPrivateMemoryBytes = memory,
            AverageIdleCpuPercent = cpu
        };
    }

    public static MetricSummary? Summarize(IEnumerable<double> values)
    {
        var array = values.Where(static value => double.IsFinite(value)).OrderBy(static value => value).ToArray();
        if (array.Length == 0)
        {
            return null;
        }

        var mean = array.Average();
        var median = array.Length % 2 == 1
            ? array[array.Length / 2]
            : (array[array.Length / 2 - 1] + array[array.Length / 2]) / 2.0;
        double standardDeviation = 0;
        if (array.Length > 1)
        {
            var sumSquares = array.Sum(value => (value - mean) * (value - mean));
            standardDeviation = Math.Sqrt(sumSquares / (array.Length - 1));
        }

        return new MetricSummary
        {
            Count = array.Length,
            Min = array[0],
            Max = array[^1],
            Mean = mean,
            Median = median,
            StandardDeviation = standardDeviation
        };
    }

    public static bool IsDocumentedTargetConfiguration(long? totalPhysicalMemoryBytes)
    {
        if (totalPhysicalMemoryBytes is null or <= 0)
        {
            return false;
        }

        var gib = totalPhysicalMemoryBytes.Value / (1024.0 * 1024.0 * 1024.0);
        return Math.Abs(gib - 8.0) <= 0.15 || Math.Abs(gib - 32.0) <= 0.3;
    }

    public static PerformanceObservations BuildPerformanceObservations(
        MeasurementSummaryResult summary,
        long? totalPhysicalMemoryBytes)
    {
        var targets = new RoadmapTargets();
        var documentedConfiguration = IsDocumentedTargetConfiguration(totalPhysicalMemoryBytes);
        var startup = CompareAtOrBelow(
            summary.StartupMilliseconds?.Median,
            targets.UsableDashboardMilliseconds);
        var memoryMiB = summary.SettledPrivateMemoryBytes?.Median / (1024.0 * 1024.0);
        var memory = CompareBelow(memoryMiB, targets.IdlePrivateMemoryMiB);
        var cpu = CompareBelow(summary.AverageIdleCpuPercent?.Median, targets.AverageIdleCpuPercent);

        return new PerformanceObservations
        {
            AcceptanceGate = false,
            Note = "Roadmap target comparisons are informational only and do not gate the measurement. " +
                "The roadmap targets document 8 GiB and 32 GiB configurations; a runner that matches neither configuration does not satisfy those targets.",
            RoadmapTargets = targets,
            RunnerIsDocumentedTargetConfiguration = documentedConfiguration,
            Comparisons = new TargetComparisons
            {
                StartupMilliseconds = startup,
                SettledPrivateMemoryMiB = memory,
                AverageIdleCpuPercent = cpu
            }
        };
    }

    private static TargetComparison CompareAtOrBelow(double? observed, double target)
    {
        if (observed is null || !double.IsFinite(observed.Value))
        {
            return new TargetComparison
            {
                RoadmapTarget = target,
                Comparison = "notMeasured",
                WithinTarget = null
            };
        }

        return new TargetComparison
        {
            ObservedMedian = observed,
            RoadmapTarget = target,
            Comparison = observed.Value <= target ? "withinTarget" : "aboveTarget",
            WithinTarget = observed.Value <= target
        };
    }

    private static TargetComparison CompareBelow(double? observed, double target)
    {
        if (observed is null || !double.IsFinite(observed.Value))
        {
            return new TargetComparison
            {
                RoadmapTarget = target,
                Comparison = "notMeasured",
                WithinTarget = null
            };
        }

        return new TargetComparison
        {
            ObservedMedian = observed,
            RoadmapTarget = target,
            Comparison = observed.Value < target ? "withinTarget" : "aboveTarget",
            WithinTarget = observed.Value < target
        };
    }

    private static string? FindInvalidReason(StartupIdleSample sample)
    {
        if (sample.StartupMilliseconds is null ||
            !double.IsFinite(sample.StartupMilliseconds.Value) ||
            sample.StartupMilliseconds.Value <= 0)
        {
            return "startupMilliseconds";
        }

        if (sample.SettledPrivateMemoryBytes is null or <= 0)
        {
            return "settledPrivateMemoryBytes";
        }

        if (sample.EndIdlePrivateMemoryBytes is null or <= 0)
        {
            return "endIdlePrivateMemoryBytes";
        }

        if (sample.AverageIdleCpuPercent is null ||
            !double.IsFinite(sample.AverageIdleCpuPercent.Value) ||
            sample.AverageIdleCpuPercent.Value < 0 ||
            sample.AverageIdleCpuPercent.Value > 100)
        {
            return "averageIdleCpuPercent";
        }

        if (sample.IdleWindowMilliseconds is null or <= 0)
        {
            return "idleWindowMilliseconds";
        }

        if (sample.SampleIndex <= 0)
        {
            return "sampleIndex";
        }

        if (sample.LaunchKind != MeasurementKinds.FirstMeasuredLaunch &&
            sample.LaunchKind != MeasurementKinds.RepeatLaunch)
        {
            return "launchKind";
        }

        if (!DateTimeOffset.TryParse(sample.StartedUtc, out _))
        {
            return "startedUtc";
        }

        return null;
    }
}
