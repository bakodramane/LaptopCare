# LaptopCare continuation prompt — Windows acceptance

Use the [short starter prompt](STARTER_PROMPT.md) to begin a new session. The current assignment ends at the history heading below.

## Assignment

Continue [LaptopCare](https://github.com/bakodramane/LaptopCare) from the [current handover](STATUS.md#current-handover). Milestones A–E and the automated part of F have merged. The remaining work is to verify a single Windows build, record manual evidence and identify release blockers. Work solo and keep the report concise. Preserve existing edits and follow [repository instructions](../instructions/AGENTS.md).

1. Verify the checkout, branch, HEAD and latest main. Read the current sections of [packaging](PACKAGING.md#candidate-record), [manual checks](MANUAL_CHECKS.md) and [signing decisions](SIGNING_PLAN.md#open-decisions-before-implementation). Check for newer evidence before repeating work.
2. Use the maintainer's selected build if available. Otherwise propose a successful main run with an unexpired candidate record. At handover, [run 52292188813](https://github.com/bakodramane/LaptopCare/actions/runs/52292188813) passed on `f0bcfaa234e41803ebb5e61d3754ffd7f381c67e` and listed all three required artefacts. This is a starting point, not a release approval.
3. Download `laptopcare-candidate-record`, `laptopcare-win-x64-portable` and `laptopcare-win-x64-installer` from that same run into a fresh directory outside the checkout. Verify the record's commit and both SHA-256 values against the downloaded files and sidecars. Stop using the files on any mismatch. Never combine builds. If access fails, report the exact missing file or permission.
4. On an authorised disposable Windows 11 x64 VM with an interactive desktop and standard account, follow the worksheet in its documented order. Start with checks 84–88 and 80–83. Record observed outcomes by ID and sanitise evidence. At handover all 97 checks were unrun. Leave unperformed checks unrun or blocked. If limited to Linux, complete the available artefact checks and prepare a VM handoff. Do not claim desktop results from CI or a simulation.
5. Report the exact run, SHA, checksum verification, pass/fail/blocked/unrun counts, outstanding [native performance measurements](PERFORMANCE.md#native-windows-procedure-pending) and the next concrete action. Keep binaries, private logs and personal data out of Git. For confirmed defects, provide reproduction steps and a focused regression plan. Keep results tied to the tested build and retest after fixes.

Preserve offline, standard-user, read-only behaviour. Leave signing choices and release approval to the maintainer. Do not sign, publish, tag, merge or enable destructive features.

---

## History only — completed assignment

### Milestone D

> **Completed.** Milestone D merged in PR #45. This assignment is kept as history. Start from the [current handover](STATUS.md#current-handover).

You are taking over implementation of [bakodramane/LaptopCare](https://github.com/bakodramane/LaptopCare). Work directly in the repository. **Make large storage results responsive while preserving exact filtering, selection safety and accessibility.** Deliver one measured, tested milestone and stop for review. The maintainer has limited credits. Work solo, keep updates brief, reuse valid outputs and avoid unrelated audits, extra agents or paid services.

#### Where to start

PRs #41, #42 and #43 merged milestones A (persistence), B (responsive dashboard) and C (storage filter correctness). The last verified main revision at handover was `01801adb757d91f9698bb040200276103873d6d0`. Both jobs passed on the [PR #43 head](https://github.com/bakodramane/LaptopCare/actions/runs/52184031708), with 450 portable tests locally. Verify the current checkout and CI separately. This prompt may be supplied from a separate documentation branch.

1. Read `instructions/AGENTS.md`, the build section of `README.md`, the latest entries in `docs/STATUS.md`, section D of `docs/APP_REVIEW_AND_IMPROVEMENT_PLAN.md` and the relevant parts of `docs/DECISIONS.md` and `docs/PERFORMANCE.md`. Earlier work orders focus on milestone A. Use this assignment for scope.
2. Check the remote, branch, HEAD and working tree. Fetch current main and inspect any newer changes. Preserve existing edits. Use the existing isolated checkout on a dedicated non-default branch based on current main, such as `codex/storage-results-performance`. Do not create a worktree or reset the checkout. If D has already landed, verify the evidence and report what remains before starting another milestone.
3. Use .NET 10 per `global.json`. From the repository root run `bash tools/check-improvement.sh all` for the baseline and final portable validation. It activates the cloud SDK when present, builds Release and checks a fresh TRX. The `persistence` option targets A. During development use focused storage tests. Linux supports cross-building WPF. Running the desktop app and measuring real dispatcher latency require Windows.

#### Implement and measure

Trace `StorageViewModel.ApplyFilters`, `RebuildFileRows`, `ClearResult` and `OnLanguageChanged` in `src/LaptopCare.Desktop/ViewModels/StorageViewModel.cs`. Inspect `StorageResultRows.cs`, `Views/StorageView.xaml`, the Core `StorageFileFilter` and `StorageDateRange`, and the scan service. At handover, text edits materialised matches and rebuilt observable rows one at a time. The historical 577.640 ms median measured a 6,020-file service scan only. Establish a separate UI baseline.

- Create repeatable synthetic fixtures of 6,020, 50,000 and 100,000 rows. Measure initial display, rapid edits, sorting, language switching, duplicate display and clearing separately from scanning. Record elapsed time, peak working set, dispatcher delay and final counts across repeated Release runs on the same machine. Count row construction and collection notifications where useful. Keep large generated data out of Git.
- Start with the smallest change supported by measurements. Consider coalescing rapid edits, reusing rows or publishing a batch in one UI update. Check that the grid actually virtualises rows. Avoid retaining two full row sets unnecessarily. Avoid paging, arbitrary scan limits, new dependencies or a broad rewrite without evidence.
- If filtering moves off-thread, capture immutable inputs, cancel superseded work and guard publication against a changed filter, scan, folder, exclusions, language, Clear or disposal. Update bound state only on the dispatcher. Disable stale Explorer actions immediately. Preserve sorting, focus and valid selection. Test the order where an older operation finishes last using deterministic gates.
- For 50,000 rows, aim for p95 input delay below 100 ms and final results within 500 ms of the last edit, using at least 30 edits per run. Report baseline, candidate, machine, repetitions and spread. These are provisional targets. Avoid flaky timing assertions in ordinary CI. If Windows is unavailable, complete portable work and supply a reproducible Windows measurement procedure. Label unmeasured outcomes pending.

#### Required regression checks

Compare exact result identities and counts against the reference predicate. Cover empty, partial, cancelled and complete scans, rapid edits, Clear, new scope, disposal and English/French switching. Retain inclusive local dates, daylight-saving boundaries, the open maximum date and size overflow rejection. Invalid input must show all scanned files with the correct explanation, field help and accessible count. Hidden selection must stay cleared after Clear. Filtering must leave full-scan totals and duplicate proposals unchanged and trigger no filesystem reads.

Extend existing storage tests. Inspect `StorageFilterTests.cs`, `SmokeTests.cs`, keyboard and layout tests for synchronous assumptions. If publishing asynchronously, wait for the intended final state with bounded waits and keep the original assertions. **Every test class using WpfUiTestHost must use `[Collection(nameof(WpfUiTestHost))]`** to avoid nested dispatcher interference. Run native Windows tests after a Windows Release build when available.

Preserve offline, standard-user, read-only behaviour. No deletion, recycling execution, automatic scanning, telemetry, personal data in fixtures or changes to signing and release policy.

#### Deliver

Update `docs/PERFORMANCE.md` and `docs/STATUS.md` with actual results and remaining checks. Review the complete diff, run `git diff --check`, stage only intended files and check the staged diff. Follow the repository checkpoint rules. Commit to the task branch and, when authorised, push and verify the full remote SHA with `git ls-remote --heads origin <branch>`. Never force-push, merge, tag or release.

Return a concise handover with base and final SHAs, branch, remote verification, before/after measurements, test counts and pending Windows checks. The maintainer normally opens and merges the PR. CI runs on PRs and main pushes. For a failed job use `gh pr checks <number>` and `gh api repos/bakodramane/LaptopCare/check-runs/<job-id>/annotations` if log downloads are unavailable. Fix demonstrated failures without weakening checks. Stop after D. Milestone E covers user-facing outcomes and F covers Windows release acceptance.
