# Startup and idle performance measurements (Phase 6)

This document records the opt-in measurement harness for the packaged Windows application, its methodology, observed Windows CI results, variability and limitations. It does not add telemetry, a background service, network calls or a release. The application remains an **unsigned development build**, and **all 88 manual checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) are still unrun**.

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

The Windows CI job runs `packaging/measure-startup-idle.ps1` in step 18 after the installer and temporary standard-account validation steps. It uploads artefact `laptopcare-performance-measurements` (retention 14 days) containing:

- `startup-idle-results.json`: machine-readable result with schema version 1, application/runner/methodology metadata, every sample, summary statistics and informational target comparisons;
- `startup-idle-summary.txt`: concise human-readable summary of the same result.

The step also emits a concise summary annotation (status, runner resources, sample statistics, individual sample values and informational comparisons) without paths or account/machine names. Run #135 artefacts: `laptopcare-performance-measurements` id `17336096187`, 4,618 bytes, API digest `sha256:1b04d93f557bfd2b52d66189c7958a022d0f563b50ecfed6789e98193e00a8a4`, expires 2027-01-02; `laptopcare-win-x64-portable` id `17336155597`, 62,059,657 bytes, digest `sha256:2341d381c124707cabc812437fb10fff5c8c823ea731ad7ed855c36227bcd24e`; `laptopcare-win-x64-installer` id `17335697641`, 45,205,423 bytes, digest `sha256:9ac2879e85abd43533d255e3baf99f3a67fa5c24bb83baf5f067101e5fa17fe1`. API size/digest cover artefact archives, not standalone files.

The measurement tool (`tools/LaptopCare.MeasurementTool`, portable .NET 10 console project) is a build/test tool only. It is not bundled in the portable package or installer, and the packaging allowlist is unchanged. Focused portable tests cover statistic calculations, missing and invalid samples, CPU calculation validation, failure-report handling, package manifest validation, target comparison separation and summary formatting. Build/test validation runs before the measurement stage; performance measurements do not replace build or test checks.

## Limitations

- The runner is a disposable GitHub-hosted Windows runner with a temporary standard local account and fresh profile. It is **not** a clean Windows 11 x64 VM, a normal interactive user session, or a documented 8 GB / 32 GB configuration.
- OS file-cache state is not controlled and caches were not flushed. First measured launches and repeat launches are not cold-cache or warm-cache measurements.
- Only the packaged Home dashboard readiness point, idle private memory and idle CPU are measured. Scan duration, peak memory, cancellation latency, interactive GUI behaviour, UAC/SmartScreen, accessibility, French layout and real running-app prompts are not measured by this harness.
- The idle CPU value is quantised by Windows process CPU accounting and can report 0% over a 15-second window. It is not a high-resolution profiler.
- The measurement uses the bundled unsigned portable ZIP. Checksums prove integrity only; no signing or release is added.
- All 88 interactive manual checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) remain unrun.
