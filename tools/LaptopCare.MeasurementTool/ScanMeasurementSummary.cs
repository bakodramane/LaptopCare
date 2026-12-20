namespace LaptopCare.MeasurementTool;

public static class ScanMeasurementSummary
{
    public static ScanSummaryResult Evaluate(
        IReadOnlyList<ScanSample> samples,
        int requestedFullScanSamples,
        int requestedCancellationSamples,
        ScanFixtureInfo fixture,
        bool fixtureCleanupVerified)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(fixture);

        var details = new List<string>();
        if (requestedFullScanSamples <= 0 || requestedCancellationSamples <= 0)
        {
            return new ScanSummaryResult
            {
                Passed = false,
                FailureCode = "InvalidRequestedSampleCount",
                FailureDetails = ["Requested full-scan and cancellation sample counts must be positive."]
            };
        }

        if (fixture.FileCount <= 0 || fixture.DirectoryCount <= 0 || fixture.TotalLogicalBytes <= 0)
        {
            return new ScanSummaryResult
            {
                Passed = false,
                FailureCode = "InvalidFixtureInfo",
                FailureDetails = ["The expected fixture counts and logical bytes must be positive."]
            };
        }

        string? failureCode = null;
        var fullSamples = samples
            .Where(static sample => sample is not null && sample.SampleKind == ScanMeasurementKinds.FullScan)
            .ToArray();
        var cancellationSamples = samples
            .Where(static sample => sample is not null && sample.SampleKind == ScanMeasurementKinds.Cancellation)
            .ToArray();
        var unknownKindCount = samples.Count(static sample =>
            sample is not null &&
            sample.SampleKind != ScanMeasurementKinds.FullScan &&
            sample.SampleKind != ScanMeasurementKinds.Cancellation);

        if (fullSamples.Length != requestedFullScanSamples)
        {
            failureCode = "SampleCountMismatch";
            details.Add($"Requested {requestedFullScanSamples} full-scan samples but received {fullSamples.Length}.");
        }

        if (cancellationSamples.Length != requestedCancellationSamples)
        {
            failureCode = "SampleCountMismatch";
            details.Add($"Requested {requestedCancellationSamples} cancellation samples but received {cancellationSamples.Length}.");
        }

        if (samples.Any(static sample => sample is null))
        {
            failureCode ??= "InvalidSample";
            details.Add("A sample entry was missing.");
        }

        if (unknownKindCount > 0)
        {
            failureCode = "InvalidSample";
            details.Add($"Received {unknownKindCount} sample entries with an unknown sample kind.");
        }

        var validCompletedFull = new List<ScanSample>();
        var validCompletedCancellation = new List<ScanSample>();
        foreach (var sample in samples)
        {
            if (sample is null)
            {
                continue;
            }

            if (sample.SampleKind is not (ScanMeasurementKinds.FullScan or ScanMeasurementKinds.Cancellation))
            {
                continue;
            }

            if (sample.Outcome != ScanMeasurementKinds.CompletedOutcome)
            {
                failureCode = "SampleFailed";
                var stage = string.IsNullOrWhiteSpace(sample.FailureStage) ? "Unknown" : sample.FailureStage;
                var kind = string.IsNullOrWhiteSpace(sample.FailureKind) ? "Unknown" : sample.FailureKind;
                details.Add($"Sample {sample.SampleIndex} ({sample.SampleKind}) failed at {stage} ({kind}).");
                continue;
            }

            var invalidReason = FindInvalidReason(sample, fixture);
            if (invalidReason is not null)
            {
                if (failureCode is null or "SampleCountMismatch")
                {
                    failureCode = "InvalidSample";
                }

                details.Add($"Sample {sample.SampleIndex} ({sample.SampleKind}) has an invalid measurement ({invalidReason}).");
                continue;
            }

            if (sample.SampleKind == ScanMeasurementKinds.FullScan)
            {
                validCompletedFull.Add(sample);
            }
            else
            {
                validCompletedCancellation.Add(sample);
            }
        }

        if (!fixtureCleanupVerified)
        {
            failureCode ??= "FixtureCleanupFailed";
            details.Add("Fixture cleanup was not verified.");
        }

        var orderedFull = validCompletedFull.OrderBy(static sample => sample.SampleIndex).ToArray();
        var orderedCancellation = validCompletedCancellation.OrderBy(static sample => sample.SampleIndex).ToArray();

        return new ScanSummaryResult
        {
            Passed = failureCode is null,
            FailureCode = failureCode,
            FailureDetails = details,
            FullScanMilliseconds = MeasurementSummary.Summarize(
                orderedFull.Select(static sample => sample.ScanMilliseconds!.Value)),
            FullScanPeakPrivateMemoryBytes = MeasurementSummary.Summarize(
                orderedFull.Select(static sample => (double)sample.PeakPrivateMemoryBytes!.Value)),
            CancellationLatencyMilliseconds = MeasurementSummary.Summarize(
                orderedCancellation.Select(static sample => sample.CancellationLatencyMilliseconds!.Value)),
            CancellationPeakPrivateMemoryBytes = MeasurementSummary.Summarize(
                orderedCancellation.Select(static sample => (double)sample.PeakPrivateMemoryBytes!.Value))
        };
    }

    private static string? FindInvalidReason(ScanSample sample, ScanFixtureInfo fixture)
    {
        if (sample.SampleIndex <= 0)
        {
            return "sampleIndex";
        }

        if (!DateTimeOffset.TryParse(
                sample.StartedUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out _))
        {
            return "startedUtc";
        }

        if (sample.ScanMilliseconds is null ||
            !double.IsFinite(sample.ScanMilliseconds.Value) ||
            sample.ScanMilliseconds.Value <= 0)
        {
            return "scanMilliseconds";
        }

        if (sample.BaselinePrivateMemoryBytes is null or <= 0)
        {
            return "baselinePrivateMemoryBytes";
        }

        if (sample.PeakPrivateMemoryBytes is null or <= 0)
        {
            return "peakPrivateMemoryBytes";
        }

        if (sample.PeakPrivateMemoryBytes.Value < sample.BaselinePrivateMemoryBytes.Value)
        {
            return "peakPrivateMemoryBytesBelowBaseline";
        }

        if (sample.MemorySampleCount is null or <= 0)
        {
            return "memorySampleCount";
        }

        if (sample.ScanGateReleased != true)
        {
            return "scanGateReleased";
        }

        if (sample.FilesScanned is null or < 0 ||
            sample.DirectoriesScanned is null or < 0 ||
            sample.LogicalBytes is null or < 0 ||
            sample.SkippedTotalCount is null or < 0)
        {
            return "scanTotals";
        }

        if (sample.SampleKind == ScanMeasurementKinds.FullScan)
        {
            if (sample.FilesScanned != fixture.FileCount)
            {
                return "fileCount";
            }

            if (sample.DirectoriesScanned != fixture.DirectoryCount)
            {
                return "directoryCount";
            }

            if (sample.LogicalBytes != fixture.TotalLogicalBytes)
            {
                return "logicalBytes";
            }

            if (sample.SkippedTotalCount != 0)
            {
                return "skippedItems";
            }

            if (sample.ResultOutcome != "Complete")
            {
                return "resultOutcome";
            }

            return null;
        }

        if (!sample.CancellationRequested)
        {
            return "cancellationNotRequested";
        }

        if (!sample.ProgressObservedBeforeCancel)
        {
            return "cancellationBeforeProgress";
        }

        if (!sample.ScanWasActiveAtCancellation)
        {
            return "cancellationAfterCompletion";
        }

        if (sample.CancellationLatencyMilliseconds is null ||
            !double.IsFinite(sample.CancellationLatencyMilliseconds.Value) ||
            sample.CancellationLatencyMilliseconds.Value <= 0)
        {
            return "cancellationLatencyMilliseconds";
        }

        if (sample.ResultOutcome != "Cancelled")
        {
            return "resultOutcome";
        }

        if (sample.FilesScanned >= fixture.FileCount &&
            sample.DirectoriesScanned >= fixture.DirectoryCount)
        {
            return "cancellationDidNotInterruptWork";
        }

        if (sample.SkippedTotalCount != 0)
        {
            return "skippedItems";
        }

        return null;
    }
}
