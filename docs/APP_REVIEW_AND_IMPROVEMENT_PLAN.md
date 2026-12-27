# LaptopCare review and improvement plan

Reviewed revision `1566640d82159090c12f22615f4f0f4796891945` on main, version 0.1.0, unsigned development build. This is a source review with Linux validation. The [implementation prompt](IMPROVEMENT_AGENT_PROMPT.md) starts with the first fix.

## Recommendation

Keep the guided, offline product scope. Protect local data across versions first, then make the dashboard responsive under slow I/O and make storage results predictable under heavy use. Start the existing Windows acceptance pass in parallel with engineering work. Keep public distribution on hold until there is evidence for the actual candidate.

A user should be able to answer three questions after each operation. What did LaptopCare observe? What did Windows open? What remains unknown? The strongest parts of the app already make these distinctions. Apply the same standard to persistence failures, invalid filters and incomplete results.

## Evidence and limits

I ran these commands from the repository root with .NET SDK 10.0.405 on Linux x64.

```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build
```

All ten projects built with zero warnings and errors. The portable suite passed 425 tests with zero failures and skips. VSTest reported a fallback to a private temporary directory. Recheck that message during the next test SDK review. No package changes are needed for this review.

I traced the WPF bindings, view models, application services, Windows adapters, persistence and delivery workflow, and exercised the persistence stores with synthetic files. I did not run the Windows executable, Windows tests, installer, screen reader, live performance harness or a fresh CI audit. The [manual worksheet](MANUAL_CHECKS.md) records all 93 checks as unrun. Historical CI numbers below come from repository documents.

## Priorities

| Order | Work | Evidence | Completion signal |
| --- | --- | --- | --- |
| A · high | Preserve unsupported settings and history | Reproduced with both stores | Original bytes survive routine writes |
| B · high | Keep Quick Scan and process refresh responsive | Synchronous calls on the command path | Dispatcher handles input during controlled slow reads |
| C · high | Handle date limits and explain invalid filters | Boundary exception reproduced in .NET, fallback asserted by WPF tests | No exception and no ambiguous result set |
| D · medium | Scale storage results | Per-edit full rebuild in source, impact unmeasured | Measured improvement with correct final rows |
| E · medium | Explain failures and progress across pages | Source paths and usability hypotheses | Bilingual, keyboard-accessible outcomes |
| F · release gate | Prove clean Windows behaviour and provenance | Manual evidence outstanding | Candidate-specific results and release decision |

A through E are separate reviewable changes. F starts now with baseline evidence and repeats on the proposed candidate. If Windows testing finds data loss, unintended mutation, elevation or privacy leakage, stop release work and address that finding first.

## A. Protect settings and activity across versions

**Observed.** In [AtomicJson](../src/LaptopCare.Application/Persistence/AtomicJson.cs), missing files, malformed JSON and several read failures all produce null. [JsonSettingsStore](../src/LaptopCare.Application/Persistence/JsonSettingsStore.cs) defaults on a schema mismatch but only attempts a corrupt backup for a null read. [JsonActivityStore](../src/LaptopCare.Application/Persistence/JsonActivityStore.cs) maps unknown schemas to an empty list. Append then writes that list plus the new record. Atomic replacement prevents torn writes but cannot recover omitted data.

**Reproduction.** In a disposable directory I used these two files with the actual Application project, in the order settings then activity.

```json
{"schemaVersion":2,"language":"fr","future":true}
```

```json
{"schemaVersion":2,"entries":[],"future":true}
```

I loaded settings, saved `AppSettings.Default` and appended a valid UTC `OpenTaskManager` record through the activity store. Both files became schema 1 and both lost `future`. This simulates a downgrade. There is no evidence of deployed schema 2 files or affected users.

**Change.** Preserve read fallbacks for startup. Under each store's existing gate distinguish absent, supported, malformed, incompatible and unreadable content before writing. Inspect the version independently of the current payload shape. Refuse routine overwrites of incompatible or unreadable files. Keep the existing documented recovery policy for genuinely corrupt files. Review explicit Clear separately so a preservation rule cannot silently defeat a privacy request. Do not retain additional copies of history. Keep best-effort recording independent of launch success.

**Proof.** Extend [PersistenceTests](../tests/LaptopCare.UnitTests/PersistenceTests.cs) beyond wrong-schema loads to subsequent saves, appends, retention and explicit clear. Check original bytes, cancellation, no stray temporary files, normal recovery, and a successful launch with failed history. Exercise settings failure and retention ordering on Windows. Cover a future payload with incompatible field types. No schema migration is required. Roll back by reverting the guard only after preserving affected files and assessing the overwrite risk.

## B. Let users cancel slow work

**Source finding.** [HomeViewModel](../src/LaptopCare.Desktop/ViewModels/HomeViewModel.cs) calls [DashboardService](../src/LaptopCare.Application/Services/DashboardService.cs) from a WPF command. Each provider runs until its first asynchronous suspension. [WindowsDriveInfoProvider](../src/LaptopCare.Windows/WindowsDriveInfoProvider.cs) enumerates and reads drives before returning a completed task. The memory request can therefore start late and the dispatcher may be unable to paint progress or process Escape. [WindowsProcessUsageProvider](../src/LaptopCare.Windows/WindowsProcessUsageProvider.cs) similarly enumerates and sorts before returning. Process refresh passes `CancellationToken.None`. Actual stalls have not been timed.

1. Add a Windows dispatcher test using a controlled blocking reader with a bounded timeout and guaranteed release. Prove an input callback runs while the reader is waiting.
2. Move blocking enumeration to a bounded worker boundary. Keep UI updates on the dispatcher, prevent overlapping refreshes and preserve independent provider errors. Observe cancellation between reads and discard late results after disposal. Release all process handles even on early exit.
3. Exercise repeated refresh, navigation away and back, shutdown, cancellation and retry. A blocked OS call may have to finish. Show cancellation pending until completion. Verify no misleading success or stale values.

## C. Make filter results trustworthy

[StorageViewModel](../src/LaptopCare.Desktop/ViewModels/StorageViewModel.cs) computes an exclusive upper bound with `to.AddDays(1)`. The [date picker](../src/LaptopCare.Desktop/Views/StorageView.xaml) has no explicit upper limit. I verified that adding a day to 31 December 9999 throws `ArgumentOutOfRangeException` in .NET. The end-to-end WPF response remains unverified. Conversion of a skipped local midnight can also fail.

- Extract date-bound calculation into a portable helper with an explicit time zone. Treat the maximum end date as open-ended, define a policy for invalid or ambiguous local boundaries and preserve inclusive local calendar days. Test ordinary dates, reversed dates, both extremes and daylight-saving transitions using deterministic zones.
- Invalid input currently resets the predicate to all files. [SmokeTests](../tests/LaptopCare.WindowsTests/SmokeTests.cs) explicitly expects three rows after an invalid extension replaces a zero-match filter. Preserve that contract initially. State “Invalid filter. Showing all files.” beside the count in English and French, associate the error with its input and verify screen-reader output.
- Verify that Clear restores the full set, a hidden file loses selection, Explorer acts only on a visible selection and filtering leaves full-scan usage totals and duplicate proposals unchanged.

## D. Measure and reduce storage work

The bounded file channel and capped skip details in [StorageAnalysisService](../src/LaptopCare.Application/Services/StorageAnalysisService.cs) help control work in flight. The accumulator still retains each file. Text bindings update on each edit. `ApplyFilters` materialises matches and `RebuildFileRows` clears and adds one row per match on the UI path. The [reported 577.640 ms median](PERFORMANCE.md) covers a 6,020-file service scan, excluding this interaction.

1. Build synthetic 6,020, 50,000 and 100,000-row fixtures. Separate scan time, first usable results, rapid typing, sorting, language switch, duplicate display and clearing. Record peak working set, dispatcher delay and final counts across repeated Release runs on the same VM.
2. Coalesce edits and reuse stable rows or replace the bound view in one update. If background filtering is needed, use immutable snapshots and reject superseded results. Keep stale selections unavailable during refresh. Measure before adding paging or changing scan limits.
3. Proposed acceptance targets for the 50,000-row fixture are a 95th percentile input delay below 100 ms and final results within 500 ms of the last edit. Collect at least 30 edits per run and report the machine and spread. These are engineering targets pending baseline measurement. Require exact agreement with a reference filter and no stale rows after folder changes.
4. Extract filter state from the 1,659-line view model only where tests establish ownership. Keep scan, discovery, proposal and Explorer generation checks intact. Revert the presentation optimisation independently if selection, sorting or accessibility regresses.

## E. Make outcomes understandable

| Journey | Next change or investigation | Acceptance test |
| --- | --- | --- |
| Home and guided tools | `MaintenanceActionService` returns `HistorySaved`. Desktop code does not consume it. Add a separate, localised recording warning when an attempted handoff cannot be logged. | Simulate successful and failed launches with a failing store. Preserve the launch outcome. Never claim cleanup or suggest repeating a successful launch. |
| Apps and memory | `AppsMemoryViewModel.OnLanguageChanged` reformats any process error as `ProviderFailed`. Retain the original category and render from it. | Inject a distinct category, switch languages twice and retry. Preserve meaning, clear the error on success and keep working sets non-additive. |
| Storage and duplicates | Test whether users can distinguish scan, content read, proposal, recheck and Explorer selection on the long storage page. Use existing results to show the current step and next safe action if users hesitate. | With partial, cancelled and complete fixtures, verify no preselection, no proposal on partial results and no mutation after a passed check. |
| Browsers and installed apps | Walk through offline help and failed clipboard or Settings handoffs. Test whether users can explain cache versus cookies and inventory versus uninstall. | A keyboard-only user can find the manual fallback in both languages. No profile reads, dynamic commands or per-app uninstall actions. |
| Activity and diagnostics | Audit unexpected command failures. [AsyncRelayCommand](../src/LaptopCare.Desktop/ViewModels/Commands.cs) silently catches exceptions escaping handlers. Provide a redacted fallback for unhandled failures without duplicating handled messages. | Inject cancellation, denied save and unexpected failure. No raw exception, path, process name or report content in history. A retry works. |

Run these scenarios with keyboard only, Narrator, high contrast, scaling and long French labels. Check tab order and focus after cancellation, validation and dialog dismissal. Treat layout automation as supporting evidence. Record observed confusion before redesigning navigation.

## F. Windows acceptance and delivery

1. Reconcile [STATUS](STATUS.md) before assigning work. Its header records main at `8611747` while the later “Next concrete task” still refers to earlier branches. Use the actual candidate SHA, workflow run, checksums and test environment in one current handover. Preserve historical results separately.
2. Follow [MANUAL_CHECKS](MANUAL_CHECKS.md) on a disposable standard-account Windows 11 x64 VM. First verify installer and portable checks 84–88 and 80–83, then keyboard and summary checks 75–79 and 89–93, then 1–74. Record pass, fail or blocked per ID with sanitised evidence. Retest affected IDs after fixes. Never carry a pass from another binary without qualification.
3. For each implementation PR run the Linux commands above and the Windows command below after a native Release build. Confirm both jobs in [CI](../.github/workflows/ci.yml). A development branch push alone does not trigger this workflow.
4. Verify the [package](PACKAGING.md), [SBOM](SBOM.md), notices, audit results, checksums, standard-account installer and packaged recovery logs for the same revision. Review the [signing plan](SIGNING_PLAN.md) with the maintainer. Record unresolved risks and withhold stable release while required checks are unrun or failing. No signing, tagging or public release is authorised by this plan.

```powershell
dotnet test tests/LaptopCare.WindowsTests/LaptopCare.WindowsTests.csproj --configuration Release --no-build
```

Keep [production recycling disabled](PHASE4_RECYCLING_EXECUTION_DESIGN.md). No milestone requires deletion, elevation, telemetry, registry changes, automatic scans or a new runtime dependency. A failed gate should lead to a focused fix and repeatable test, with the previous development build retained for comparison.
