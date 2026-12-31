# LaptopCare continuation prompt — after Windows acceptance

Use the [short starter prompt](STARTER_PROMPT.md) to begin a new session. The current assignment ends at the history heading below.

## Where things stand

Verified on 2026-12-31. Check for newer evidence before relying on it.

- Milestones A–F are complete as far as automation and one manual pass can take them.
- The 97 [manual checks](MANUAL_CHECKS.md) have been run once, against `f0bcfaa234e41803ebb5e61d3754ffd7f381c67e` ([run 52292188813](https://github.com/bakodramane/LaptopCare/actions/runs/52292188813)): 95 Pass, 2 Blocked (5 and 17), 0 Fail. The record is in [PR #49](https://github.com/bakodramane/LaptopCare/pull/49). Until it merges, [STATUS](STATUS.md#current-handover), the README and the runbook on `main` still say the checks are unrun. Do not run the pass again for that build.
- The candidate record printed in that run's job log confirms both SHA-256 values in PR #49, 505 portable tests, and 104 Windows tests. The binaries themselves were not downloaded for this comparison.
- `ec64009f5aca5cf5b2d7d8bac4eb01d625661125` differs from the tested commit only in two handoff documents. It passed [run 52874666604](https://github.com/bakodramane/LaptopCare/actions/runs/52874666604) with the same test counts. It is a new build with new checksums, so the manual results do not carry over to it.

## Remaining decisions and work

These need the maintainer or a Windows machine:

1. Review and merge PR #49.
2. Check 5: decide whether automated evidence is enough. The worksheet says the check is covered by automated tests, and `LaunchTests.InvokeAsync_InvalidActionNeverCallsLauncherOrHistory` passed in the tested build: no launch and no history record.
3. Check 17: test a removable drive and a real cloud-only folder, or accept the gap.
4. Check 6 is recorded as Pass, although the French-Windows profile step is unconfirmed. Confirm the step or mark the check Blocked.
5. Also review the other limits in PR #49. For example, Esc was not exercised on two short operations in check 76, and SmartScreen's online check was not observed in check 88.
6. Take the [native performance measurements](PERFORMANCE.md#native-windows-procedure-pending).
7. Settle the open [signing decisions](SIGNING_PLAN.md#open-decisions-before-implementation).

[PR #48](https://github.com/bakodramane/LaptopCare/pull/48) proposes deleting this file, the starter prompt's target. It now conflicts with `main`, so settle it together with the starter prompt.

Work solo, keep reports concise, and follow [repository instructions](../instructions/AGENTS.md). Preserve offline, standard-user, read-only behaviour. Do not sign, publish, tag, merge, or enable destructive features without approval.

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
