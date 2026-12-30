# Startup and idle performance measurements (Phase 6)

This document records two opt-in Phase 6 measurement harnesses: the packaged Windows application startup and idle harness, and the service-level folder-scan harness on a synthetic Windows fixture. It also records Milestone D measurements of the storage results page. It records their methodology, observed Windows CI results, variability and limitations. It does not add telemetry, a background service, network calls or a release. The application remains an **unsigned development build**, and manual checks apply only to the build tested (see the [manual results](MANUAL_RESULTS_F0BCFAA.md)).

## What the harness measures

The harness runs only on a disposable GitHub-hosted Windows runner (`GITHUB_ACTIONS=true`, `RUNNER_ENVIRONMENT=github-hosted`) and uses the verified portable package ZIP after checking its `.sha256` sidecar. It records:

- time from process launch to the usable Home dashboard readiness point;
- private process memory after a documented settling interval and once more after the idle interval;
- average process CPU use over a documented idle interval as a percentage of total logical processor capacity;
- several fresh-process launches, with individual samples and summary statistics (count, minimum, maximum, mean, median and sample standard deviation).

It records the application version, source commit, bundled .NET runtime versions, signing status, OS version, logical processor count, total and available physical memory, privilege context, sample count and timing methodology in the machine-readable result.

The harness does **not** launch maintenance tools, scan personal folders, open browsers, disable security software, flush system caches, change power or system settings, or publish anything. It adds no always-on telemetry, network access or production background service.

## Opt-in readiness instrumentation

The only product instrumentation is a narrow environment-variable opt-in in `src/LaptopCare.Desktop/StartupReadinessSignal.cs`. When `LAPTOPCARE_READINESS_EVENT` is set to the name of an existing event with the `LaptopCare.Readiness.` prefix, the application opens that event. It signals it once, after:

1. the main window is shown and its `Loaded` event has run;
2. launch initialisation has completed: activity history has loaded and the Home launch Quick Scan has completed, so drive and memory results (or their explicit error states) have been applied;
3. the WPF dispatcher has processed queued layout, binding and render work at `ContextIdle` priority.

A process ID, a running process or a non-zero window handle alone does not signal readiness. When the environment variable is absent or invalid, no event is opened and no signal is sent. There is no file, registry, network or telemetry output from this instrumentation. It is exercised only by the CI measurement harness through the packaged binary.

## Measurement method

- **Process launches**: each sample starts a fresh `LaptopCare.exe` process from the extracted portable package. The harness creates a unique readiness event name for each sample and passes it through the child environment.
- **Startup timing**: a monotonic `Stopwatch` starts immediately before `Process.Start` and stops when the readiness event is signaled. Process launch overhead is included. The startup timeout is 30 seconds.
- **First measured launch and repeat launches**: sample 1 is labelled `first-measured` and runs in a fresh temporary standard-account profile. Later samples are labelled `repeat` and use the same profile. **OS file-cache state is not controlled**, so these are not called cold-cache or warm-cache measurements.
- **Settling and idle intervals**: after readiness, the harness waits 10 seconds (settling interval), reads process private memory (`PrivateMemorySize64`) and starting process CPU time, then waits 15 seconds (idle interval) while the Home dashboard stays open. At the end it reads private memory and process CPU time again.
- **Idle private memory**: the reported idle private memory is the `PrivateMemorySize64` reading after settling (bytes; MiB shown for readability). The second reading after the idle interval is also stored in the machine-readable result.
- **Average idle CPU**: `(process CPU time delta / idle wall-clock interval) / logical processor count × 100`. This is average process CPU use as a percentage of total logical processor capacity over the idle interval.
- **Graceful close**: the harness requests `CloseMainWindow`, waits up to 10 seconds and requires exit code 0. It terminates only the process it started if the request or exit fails.
- **Failure policy**: any launch failure, crash or exit before readiness, startup timeout, unexpected exit during settling or idle, invalid measurement, close timeout or non-zero close exit fails the run. Incomplete/invalid samples are excluded from summary statistics and reported as failures. CI uploads the failure report when it exists.
- **Targets are observations, not gates**: measurement validity gates CI. The roadmap targets (usable dashboard within two seconds on an SSD, under 120 MiB idle private memory, under 1% average idle CPU after settling) are compared and reported separately. Passing a target comparison does not establish release acceptance.

## Isolation and privacy

`packaging/measure-startup-idle.ps1` creates a temporary local standard user account and a fresh profile for each run, confirms the account is not a member of the Administrators group, gives it Modify access only to a unique temporary directory under `C:\Users\Public`, and starts `packaging/measure-startup-idle-worker.ps1` with `-LoadUserProfile` and a randomly generated password held only in a `SecureString`. The worker proves the child token SID, non-administrator role, absence of the Administrators group SID and non-elevated token before running the portable measurement tool.

Application settings and history created during measurement stay inside the temporary profile. Existing user settings/history are not read, changed or removed. In `finally` the caller stops remaining processes owned by the temporary account, removes the local user, removes its profile (with directory fallback), deletes the shared temporary directory, disposes the password and verifies removal. Cleanup failure fails the CI stage. The generated account name, SID and password are never written to uploaded results or CI annotations. The result files contain no file paths, account names, machine names, credentials or raw exception messages.

## Runner configuration and observed results

Observed Windows CI run `50552522199` (run #135) on commit `a22daab08d4b26407b133296052e35f4ebf89eaa`:

| Item | Observed value |
|---|---|
| Application | LaptopCare `0.1.0`, source commit `a22daab08d4b26407b133296052e35f4ebf89eaa`, unsigned development portable build |
| Bundled runtime | `Microsoft.NETCore.App` `10.0.16`, `Microsoft.WindowsDesktop.App` `10.0.16` |
| OS version reported by the runtime | `Microsoft Windows 10.0.26100` |
| Logical processors | 4 |
| Total physical memory | 17,174,360,064 bytes (15.99 GiB) |
| Available physical memory at start | 11,761,872,896 bytes (10.95 GiB) |
| Privilege context | `temporary-standard-local-account`; Administrator role in token: false; token elevated: false; interactive session: true |
| Samples | 3 requested, 3 completed |
| Settling / idle intervals | 10,000 ms / 15,000 ms |

Individual samples (run #135):

| Sample | Launch kind | Startup (ms) | Settled private memory | Average idle CPU |
|---|---|---|---|---|
| 1 | first-measured | 1,295.625 | 38,084,608 bytes (36.32 MiB) | 0% |
| 2 | repeat | 629.027 | 38,465,536 bytes (36.68 MiB) | 0% |
| 3 | repeat | 659.754 | 38,825,984 bytes (37.03 MiB) | 0% |

Summary statistics (run #135):

| Metric | Min | Max | Mean | Median | Sample std dev |
|---|---|---|---|---|---|
| Startup (ms), all completed | 629.027 | 1,295.625 | 861.469 | 659.754 | 376.304 |
| Startup (ms), repeat launches only | 629.027 | 659.754 | 644.391 | 644.391 | 21.727 |
| Settled private memory (bytes) | 38,084,608 | 38,825,984 | 38,458,709 | 38,465,536 | 370,735 |
| Average idle CPU (% of logical capacity) | 0 | 0 | 0 | 0 | 0 |

First-measured startup was 1,295.625 ms; repeat startup median was 644.391 ms. The idle CPU reading is 0% at the resolution of the sampled process CPU time.

### Comparison with roadmap targets (informational only)

The roadmap targets document **8 GB and 32 GB** test configurations. The runner reported about 16 GiB total physical memory and is therefore **not** a documented target configuration. These measurements **do not satisfy** the roadmap's documented 8 GB or 32 GB target configurations.

| Roadmap target | Observed median | Informational comparison |
|---|---|---|
| Usable dashboard within 2,000 ms on an SSD | 659.754 ms startup | within target |
| Idle private memory under 120 MiB | 36.68 MiB | within target |
| Average idle CPU under 1% after settling | 0% | within target |

The comparisons are reported for observation only and are not acceptance gates. They were observed on a disposable GitHub-hosted CI runner, not a clean Windows 11 VM on documented 8 GB or 32 GB hardware.

### Variability

Two consecutive Windows CI runs on the same runner image and package code gave different results:

| Run | Source commit | First-measured startup | Repeat startup median | Median settled private memory | Median idle CPU |
|---|---|---|---|---|---|
| #134 (`50551896230`) | `fcca2aa8590b83e4e2bcda48685cfdb83f41e39a` | 1,620.849 ms | 569.150 ms | 36.88 MiB | 0% |
| #135 (`50552522199`) | `a22daab08d4b26407b133296052e35f4ebf89eaa` | 1,295.625 ms | 644.391 ms | 36.68 MiB | 0% |

Run #134 recorded startup minimum 551.414 ms and maximum 1,620.849 ms; run #135 recorded minimum 629.027 ms and maximum 1,295.625 ms. The first measured launch is consistently slower than repeat launches in these samples, but the OS file-cache and runner load state are uncontrolled and vary between runs. Memory differs by about 0.2 MiB between the two runs; CPU rounded to 0% in both. These values must not be treated as stable benchmarks or compared across different hardware without a controlled method.

## Uploaded evidence and CI integration

The Windows CI job runs `packaging/measure-startup-idle.ps1` in step 18 after the installer and temporary standard-account validation steps, and `packaging/measure-folder-scan.ps1` in step 19 after that. It uploads artefact `laptopcare-performance-measurements` (retention 14 days) containing:

- `startup-idle-results.json`: machine-readable result with schema version 1, application/runner/methodology metadata, every sample, summary statistics and informational target comparisons;
- `startup-idle-summary.txt`: concise human-readable summary of the same result;
- `folder-scan-results.json`: machine-readable service-level scan result with schema version 1, scope, application/runner/fixture/methodology metadata, every full-scan and cancellation sample, summary statistics and observations;
- `folder-scan-summary.txt`: concise human-readable summary of the same scan result.

The step also emits a concise summary annotation (status, runner resources, sample statistics, individual sample values and informational comparisons) without paths or account/machine names. Run #135 (before the folder-scan increment) artefacts: `laptopcare-performance-measurements` id `17336096187`, 4,618 bytes, API digest `sha256:1b04d93f557bfd2b52d66189c7958a022d0f563b50ecfed6789e98193e00a8a4`, expires 2027-01-02; `laptopcare-win-x64-portable` id `17336155597`, 62,059,657 bytes, digest `sha256:2341d381c124707cabc812437fb10fff5c8c823ea731ad7ed855c36227bcd24e`; `laptopcare-win-x64-installer` id `17335697641`, 45,205,423 bytes, digest `sha256:9ac2879e85abd43533d255e3baf99f3a67fa5c24bb83baf5f067101e5fa17fe1`. API size/digest cover artefact archives, not standalone files.

The measurement tool (`tools/LaptopCare.MeasurementTool`, portable .NET 10 console project) is a build/test tool only. It is not bundled in the portable package or installer, and the packaging allowlist is unchanged. Focused portable tests cover statistic calculations, missing and invalid samples, CPU calculation validation, failure-report handling, package manifest validation, target comparison separation and summary formatting. Build/test validation runs before the measurement stage; performance measurements do not replace build or test checks.

## Folder-scan service measurements (Phase 6)

This separate opt-in harness measures the **production folder-scan service and Windows filesystem adapter** in an isolated Windows console benchmark process on a deterministic synthetic fixture. It is **service-level measurement, not packaged-app GUI performance**. It adds no product instrumentation, always-on telemetry, network call or production background service, and it never scans personal folders or opens maintenance tools.

### Fixture

The deterministic fixture uses seed `20261219`. File and directory names, and file sizes, are derived from the seed without random state. The default layout is 8 groups, each with 15 leaf directories and 50 files per leaf directory, plus 20 root files:

| Item | Value |
|---|---|
| Files | 6,020 |
| Directories including root | 129 |
| Maximum depth below root | 2 |
| File sizes | 64–4,159 bytes (observed range from the deterministic formula) |
| Total logical bytes | 12,707,883 bytes (about 12.12 MiB) |
| Resource limits | at most 20,000 files, 2,000 directories and 64 MiB logical bytes |

The fixture is created in a uniquely named, harness-owned directory under the temporary standard account's temporary directory. The report records the seed, counts, size range and limits, but never the fixture path. The harness removes only that owned directory in cleanup and records whether cleanup was verified. No personal directory or other temporary directory is scanned.

### Method

- **Scope validation and adapter**: the production `StorageAnalysisService` scans only the fixture root through the normal `WindowsStorageFileSystem.InspectRoot` path and `FolderScopePolicy` validation, with the production Windows filesystem adapter and `MaxConcurrency = 4`. The normal progress callback is passed to the service.
- **Full-scan timing**: a monotonic stopwatch starts immediately before the scan call and stops after the scan task completes with its workers joined and its operation gate released. The scan timeout is 60 seconds.
- **Expected result verification**: a full-scan sample is accepted only when the result outcome is `Complete` and the file count (6,020), directory count (129), logical bytes (12,707,883), skipped count (0), identity-deduplication counts (0) and root rejection reason match the expected fixture values. Failed, empty, partial, cancelled or mismatched scans fail the measurement and are excluded from summary statistics.
- **Sampled peak private memory**: `PrivateMemorySize64` is read before the scan as a baseline, sampled on a background thread every 20 ms until the scan completes, and read once more at the end. The reported peak is the maximum sampled value, **not** an OS-maintained true peak; short spikes between samples can be missed. It includes the benchmark process runtime, adapter and tool overhead.
- **Cancellation latency**: the harness sends an explicit cancellation request only after observable progress (at least one reported file or directory and incomplete progress) while the scan task is still active. Latency is measured from immediately before the cancellation request until the scan task completes with workers joined and the operation gate released. A cancellation sample is accepted only when the result is `Cancelled`, the work is incomplete, no skipped items were reported and the scan was active at the request. A scan that finishes before cancellation is requested fails as `CancellationTooLate`; it is not reported as a valid cancellation measurement. The cancellation timeout is 10 seconds.
- **Multiple samples and failure policy**: the default is 3 full-scan samples and 3 cancellation samples. Individual samples and summary statistics (count, minimum, maximum, mean, median and sample standard deviation) are reported. Measurement validity, expected results, bounded execution and cleanup gate CI; there is no numeric roadmap scan target, so measured values are informational only.

### Isolation and privacy

`packaging/measure-folder-scan.ps1` follows the same disposable GitHub-hosted Windows runner model as the startup/idle harness. It creates a temporary standard local account with a fresh profile, proves the account is outside the Administrators group, gives it Modify access only to a unique shared directory under `C:\Users\Public`, and starts `packaging/measure-folder-scan-worker.ps1` with `-LoadUserProfile` and a random password held only in a `SecureString`. The worker proves the child SID, non-administrator role, absence of the Administrators SID and non-elevated token before running `tools/LaptopCare.ScanMeasurementTool` (the portable measurement core is in `tools/LaptopCare.MeasurementTool`). Existing user settings/history are not read, changed or removed. The caller removes only harness-owned processes, the temporary account, its profile and the shared temporary directory in `finally`; cleanup failure fails CI. Account names, SIDs, passwords, machine names and fixture paths are not written to uploaded results or annotations.

### Observed Windows CI result

Observed Windows CI run `50562713444` on commit `ced9bef28135ba93eea899c6c9b6c1156d70f1b7`:

| Item | Observed value |
|---|---|
| Measurement scope | service-level folder scan (`service-level-folder-scan`); not packaged-app GUI performance |
| Application / service | LaptopCare `0.1.0`, source commit `ced9bef28135ba93eea899c6c9b6c1156d70f1b7`, scan service assembly `0.1.0`, unsigned development build |
| Measurement tool runtime | `10.0.16` |
| OS version reported by the runtime | `Microsoft Windows 10.0.26100` |
| Logical processors | 4 |
| Total physical memory | 17,174,360,064 bytes (15.99 GiB) |
| Available physical memory at start | 12,572,119,040 bytes (11.71 GiB) |
| Privilege context | `temporary-standard-local-account`; Administrator role in token: false; token elevated: false |
| Fixture | seed `20261219`; 6,020 files; 129 directories; 12,707,883 logical bytes; file size range 64–4,159 bytes |
| Fixture cleanup verified | yes |
| Memory sampling interval | 20 ms |
| Samples | 3/3 full scans, 3/3 cancellations |

Individual samples (run `50562713444`):

| Sample | Kind | Scan elapsed (ms) | Sampled peak private memory | Files scanned | Directories scanned | Result | Cancellation latency (ms) | Progress before cancel | Active at cancel |
|---|---|---|---|---|---|---|---|---|---|
| 1 | full-scan | 604.422 | 35,360,768 bytes (33.72 MiB) | 6,020 | 129 | Complete | n/a | n/a | n/a |
| 2 | full-scan | 567.390 | 46,333,952 bytes (44.19 MiB) | 6,020 | 129 | Complete | n/a | n/a | n/a |
| 3 | full-scan | 577.640 | 46,264,320 bytes (44.12 MiB) | 6,020 | 129 | Complete | n/a | n/a | n/a |
| 4 | cancellation | 166.693 | 45,559,808 bytes (43.45 MiB) | 1,925 | 48 | Cancelled | 14.711 | yes | yes |
| 5 | cancellation | 168.134 | 45,621,248 bytes (43.51 MiB) | 1,924 | 47 | Cancelled | 17.485 | yes | yes |
| 6 | cancellation | 155.332 | 45,494,272 bytes (43.39 MiB) | 1,970 | 48 | Cancelled | 3.224 | yes | yes |

Summary statistics (run `50562713444`):

| Metric | Count | Min | Max | Mean | Median | Sample std dev |
|---|---|---|---|---|---|---|
| Full scan duration (ms) | 3 | 567.390 | 604.422 | 583.151 | 577.640 | 19.121 |
| Full scan sampled peak private memory (bytes) | 3 | 35,360,768 | 46,333,952 | 42,653,013 | 46,264,320 | 6,315,366 |
| Cancellation latency (ms) | 3 | 3.224 | 17.485 | 11.807 | 14.711 | 7.561 |
| Cancellation sampled peak private memory (bytes) | 3 | 45,494,272 | 45,621,248 | 45,558,443 | 45,559,808 | 63,499 |

Full scans completed all 6,020 files and 129 directories with the expected 12,707,883 logical bytes and zero skipped items. The median full scan took 577.640 ms. Cancellation was requested while the scan was active after observable progress and cancelled the work at 47–48 of 129 directories and 1,924–1,970 of 6,020 files; median cancellation latency was 14.711 ms. The first full scan's sampled peak (33.72 MiB) was lower than the later two (44.12–44.19 MiB); the cancellation samples were about 43.4–43.5 MiB. These peaks include the whole benchmark process runtime and tool/adapter overhead, and the cause of the first-sample difference is not proven (possible warm-up, JIT, allocator or uncontrolled OS cache/runner effects).

### Comparison with roadmap targets (informational only)

The roadmap has **no numeric folder-scan duration, peak-memory or cancellation-latency target**. These scan observations are therefore informational and do not meet or fail any roadmap performance target. The runner reported about 16 GiB total physical memory, so it is **not** the roadmap's documented 8 GB or 32 GB configuration; these results **do not satisfy** those configurations. They are also service-level synthetic-fixture results, **not** packaged-app GUI performance.

### Repeatability limits

Only one Windows CI run of the folder-scan harness is recorded here. The fixture is deterministic and the expected results are verified each time, but OS file-cache state, runner load and JIT/warm-up are uncontrolled. The first full scan was slower than later samples (604.422 ms versus 567.390–577.640 ms) and had a lower sampled memory peak; cancellation latency varied from 3.224 ms to 17.485 ms, reflecting how much work remained and where cancellation interrupted worker operations. These values must not be treated as stable benchmarks or compared across hardware without a controlled method. The startup/idle harness variability is recorded separately above.

### Uploaded scan evidence

Windows CI run `50562713444` uploaded artefact `laptopcare-performance-measurements` id `17340335972`, 10,803 bytes, API digest `sha256:0d5b403300ae2551aaff1ba3e4576db7737c158e5916d2d2ad404e77832500cb`, expires 2027-01-03, containing both startup/idle and folder-scan JSON results and summaries; `laptopcare-win-x64-portable` id `17340251035`, 62,059,688 bytes, digest `sha256:38b975972278082b58628d6772330a794a38eb6d436b2dc05d74ed634c3f75b7`; `laptopcare-win-x64-installer` id `17340082340`, 45,204,295 bytes, digest `sha256:919ae40266afe5d3d6d1931255f477c358c60c33c3b3598688ca1030f73f1fcf`. API size/digest cover artefact archives, not standalone files. The step also emits a concise summary annotation with runner resources, fixture metadata, summary statistics, individual samples and the service-level scope note, without paths, account names or machine names.

The portable measurement core and Windows scan console tool are build/test tools only (`tools/LaptopCare.MeasurementTool`, `tools/LaptopCare.ScanMeasurementTool`). They are not bundled in the portable package or installer, and the packaging allowlist is unchanged. Focused portable tests cover deterministic fixture layout and limits, summary statistics, invalid and incomplete full scans, invalid and too-late cancellation samples, timeouts, cleanup failure, failure reporting, memory sampling and report formatting; a Windows test verifies the physical fixture, production adapter, expected scan result and owned-directory cleanup. Build/test validation runs before the measurement stages; performance measurements do not replace build or test checks.

## Storage results UI measurements (Milestone D)

This opt-in tool measures the **storage results page after a scan has finished**: display, typing in filters, sorting, language switching, duplicate display and clearing. It is separate from the folder-scan service timing above. `tools/LaptopCare.StorageUiMeasurementTool` hosts the real `StorageView` with a deterministic in-memory fixture. It reads no real folders, is a build/test tool only and is not bundled in the packages.

**These numbers come from Wine 9.0 on Linux. They are not native Windows results.** Use them to compare the two versions on one machine. Native figures are pending.

### Method

- Machine: cloud Linux VM, 4 logical CPUs (Intel Xeon 2.10 GHz), 16 GB class memory, Wine 9.0, Xvfb, .NET 10.0.16, self-contained Release win-x64 builds with substitute fonts.
- Baseline: product source at `dc460cf46d302d6f448bc54cc93a79bb1c6938bc`. Candidate: `d216f603c0d1f181f6425f533e5e06ff79d101c3`. Both used the same tool, publish command and machine, one after the other.
- Runs: five at 6,020 and 50,000 rows, three at 100,000 rows. Each run has 40 edits per typing scenario. Each process measures one row count and its first run is cold.
- Typing posts text to the real filter boxes at a fixed 50 ms interval, even when the UI falls behind. Input delay runs from the scheduled moment until the box has accepted the text. Final latency runs from the last edit's scheduled moment until the expected rows are shown and the dispatcher is idle.
- Every scenario compares the ordered result paths with the reference filter and fails on any difference. Sorted scenarios also check the grid order.

### Typing results

Input delay is pooled over all runs. Final latency is median (minimum–maximum).

| Rows | Scenario | Input delay p95, before | Input delay p95, after | Final latency, before | Final latency, after |
|---|---|---|---|---|---|
| 6,020 | Unsorted | 1,332 ms | 11 ms | 111 (102–1,124) ms | 218 (203–537) ms |
| 6,020 | Sorted by name | 3,208 ms | 14 ms | 1,437 (1,248–3,502) ms | 228 (208–295) ms |
| 50,000 | Unsorted | 4,399 ms | 13 ms | 1,157 (985–5,007) ms | 224 (207–414) ms |
| 50,000 | Sorted by name | 24,961 ms | 10 ms | 23,612 (23,133–28,885) ms | 215 (209–241) ms |
| 100,000 | Unsorted | 4,537 ms | 13 ms | 2,698 (2,692–4,783) ms | 233 (225–485) ms |
| 100,000 | Sorted by name | 56,842 ms | 13 ms | 54,534 (53,466–59,135) ms | 266 (247–288) ms |

The 50,000-row targets are p95 input delay below 100 ms and final results within 500 ms of the last edit. Both were met at this cadence in every run. The final latency includes a deliberate 150 ms typing pause. This makes a warm unsorted edit at 6,020 rows slower than before (218 ms against 111 ms).

A 50 ms interval is always merged by the 150 ms pause. A further candidate-only check at 50,000 rows used 200 ms between edits, so most edits refreshed the grid (three runs). Input delay p95 was **103 ms unsorted, just above the target**, and 65 ms sorted. The per-run unsorted values were 119, 45 and 50 ms, so the cold run caused the miss. The slowest final latency was 349 ms.

### Other scenarios

Median milliseconds until settled, before → after.

| Scenario | 6,020 rows | 50,000 rows | 100,000 rows |
|---|---|---|---|
| Initial display after the scan | 81 → 80 | 336 → 78 | 561 → 151 |
| Sort by name | 97 → 79 | 572 → 201 | 1,236 → 374 |
| Switch to French, unsorted | 122 → 84 | 290 → 158 | 460 → 201 |
| Switch to French, sorted | 246 → 88 | 2,435 → 121 | 5,109 → 260 |
| Clear filters | 92 → 56 | 290 → 59 | 400 → 61 |
| Display duplicate results | 432 → 420 | 1,959 → 1,645 | 3,552 → 3,108 |
| Clear results | 37 → 34 | 42 → 44 | 73 → 62 |
| Peak working set, whole process (MiB) | 588 → 547 | 718 → 710 | 841 → 870 |

At 50,000 rows, 40 unsorted edits raised 617,178 collection notifications before and 2 after. The grid realised 18 row containers at every size in both versions, so it was already virtualised and paging was not needed.

Displaying duplicate results remains slow. The fixture has 1,000 groups at 50,000 rows. The group summary list is not virtualised and is the likely cause, but it has not been profiled.

### Native Windows procedure (pending)

Run from the repository root in PowerShell on an otherwise idle Windows 11 x64 machine with the .NET 10 SDK. The window must stay visible. Repeat with 6020 and 100000 rows, and with `--interval-ms 200`.

```powershell
dotnet run --project tools/LaptopCare.StorageUiMeasurementTool -c Release -- --rows 50000 --runs 5 --label candidate --output candidate-50000.json
```

For a baseline, check out `dc460cf` in a separate clone, copy `tools/LaptopCare.StorageUiMeasurementTool` into it and run the same command. The header must say `Windows (Wine not detected)`. Do not turn these timings into CI assertions.

## Limitations

- The runner is a disposable GitHub-hosted Windows runner with a temporary standard local account and fresh profile. It is **not** a clean Windows 11 x64 VM, a normal interactive user session, or a documented 8 GB / 32 GB configuration.
- OS file-cache state is not controlled and caches were not flushed. First measured launches and repeat launches are not cold-cache or warm-cache measurements; repeated scan samples scan the same fixture and are not cold-cache or warm-cache measurements either.
- The startup and idle harness measures only the packaged Home dashboard readiness point, idle private memory and idle CPU. The service-level scan harness measures only the production scan service and Windows adapter on the synthetic fixture. Neither harness measures interactive GUI behaviour, UAC/SmartScreen, accessibility, French layout, real running-app prompts, real user folders, files changing during scan or memory pressure.
- The scan fixture is deterministic and bounded (6,020 files, 129 directories, about 12.12 MiB). It does not cover hard links, sparse files, Unicode or long paths, reparse points, offline placeholders, permission errors, changing files or large trees. Sampled peak memory can miss spikes between 20 ms samples and includes benchmark process runtime/tool overhead. Scan results come from one CI run and are not a repeatability study.
- The idle CPU value is quantised by Windows process CPU accounting and can report 0% over a 15-second window. It is not a high-resolution profiler.
- The measurements use the bundled unsigned portable ZIP and service build. Checksums prove integrity only; no signing or release is added.
- The interactive manual checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) are not performance measurements; see the [manual results](MANUAL_RESULTS_F0BCFAA.md).
