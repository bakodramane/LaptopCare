# Status

**Last updated:** 2026-12-18
**Branch:** `freebuff/duplicate-discovery-partial-read-hardening` (base `main` @ `b3d7085`, PR #10 merge)
**Current increment:** Phases 0 and 1 are complete. The read-only Phase 2 increments (folder storage analysis and duplicate discovery), Phase 3 read-only installed software inventory (PR #5), the first two Phase 4 increments (supervised handoff to Windows Installed apps, PR #6; read-only duplicate review and proposed recycling plan, PR #7) and the third Phase 4 increment (explicit read-only revalidation of the proposed plan, PR #8; concurrency fix in PR #9; partial-read and narrow-window fixes in PR #10) are implemented. This branch hardens the original duplicate-discovery pipeline against the same legal partial-read mismatch confirmed in revalidation: the defect was reproduced with a regression first, fixed through a shared bounded chunk reader, and covered with public-workflow tests. Native Windows interactive checks remain blocked/unrun. There is still no deletion, recycling, direct uninstall execution, registry write, installer or signed release.

## Completed

### Phase 0 — buildable repository

- Solution with `LaptopCare.Core`, `LaptopCare.Application`, `LaptopCare.Windows`, `LaptopCare.Desktop`, portable unit tests and Windows tests; SDK pin, warning-free Release build, Linux portable job and Windows build/test/package job in `.github/workflows/ci.yml`.
- README with prerequisites, commands, safety boundaries, limitations and gaps.

### Phase 1 — guided maintenance dashboard

- Home drives and physical memory measurements, Quick Scan, progress, cancellation, per-provider errors and primary actions.
- Storage and cleanup handoffs (Storage Sense, Disk Cleanup from the trusted system folder, Recycle Bin), offline steps and safety notes.
- Apps, startup and memory page with bounded memory trend, top processes (not additive) and Windows handoff actions.
- Browser guides, clipboard copy for fixed internal addresses, redacted activity history, English/French switch and corrupt-settings recovery.
- Fixed launch catalog, asInvoker manifest and trusted executable resolution; no command interpreter or arbitrary targets.

### Phase 2 — folder analysis and duplicate discovery (merged)

- **Folder storage analysis (PR #2, merged at `f2040c4`)**: explicit local fixed-drive folder scope, exclusions, bounded streaming scan, structured skips, hard-link identity deduplication, logical/allocated sizes labelled separately, filters, Show in Explorer and no deletion.
- **Scope safety fix (PR #3, merged at `83b19b1`)**: handle-based ancestor validation and revalidation, junction/placeholder protection and replacement fixtures.
- **Read-only duplicate discovery (PR #4, merged at `6f5b0ff`)**: explicit **Find duplicates** action, size grouping, incremental SHA-256 only for shared sizes, byte-for-byte confirmation with collision subgroups, hard-link and empty-file rules, validated content handles, cancellation/overlap protection, confirmed groups without original selection or delete/recycle controls, and privacy-preserving results. The duplicate-discovery final head was `3cf88f0`; its CI run `50192833859` passed and the branch was merged by PR #4.

### Phase 3 — read-only installed software inventory (merged through PR #5)

- **PR #5 merged at `d4f82bd`**; inventory final head was `00a050f`.
- **Explicit action and coverage explanation**: the Apps and memory page has a **List installed applications** button in a dedicated card. Text explains the four read-only uninstall registry sources, that Store/MSIX apps without those entries, portable apps, drivers and updates can be missing, and that Windows Settings may show more. Nothing is read automatically.
- **Sources, normalization and missing metadata** (`WindowsInstalledSoftwareReader`, `InstalledSoftwareService`): `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` under HKLM and HKCU in 64-bit and 32-bit views; unnamed entries, system components and update/child entries are skipped; missing/invalid version, publisher, `InstallDate` (`yyyyMMdd` only) and `EstimatedSize` (positive KB only) become unknown and show **Unknown**, never zero.
- **Scopes, views and duplicates**: each row keeps scope and view labels; only identical registrations with the same scope, key name and metadata across views are merged once (preferring 64-bit). Registry sizes are labelled installer estimates, not guaranteed reclaimable space.
- **Threading, cancellation and failures**: synchronous reader runs through `Task.Run`, an exclusive gate rejects overlaps, cancellation returns `Cancelled`, access/read failures become `Partial`, stale results are ignored, and skipped details are capped at 200 with complete counts.
- **Read-only and privacy boundary**: registry access is read-only (`writable: false`); no writes, deletion, uninstall execution, elevation, network or telemetry; inventory details are not written to activity history or saved files.
- **Validation recorded at merge**: portable tests passed; CI run `50277125577` on `00a050f` passed on Linux and Windows.

### Phase 4 — supervised Installed apps handoff (first increment, merged through PR #6)

- **PR #6 merged at `43db715`**; handoff final head was `13ef340`.
- **Reused fixed handoff**: the existing `OpenInstalledApps` action is presented as **Uninstall apps in Windows** and maps only to `LaunchTarget.AppsFeaturesSettings` (`ms-settings:appsfeatures`, `DestinationKind.WindowsSettings`). Nothing opens automatically.
- **Windows ownership and limits (English/French)**: the action, inventory note and Activity history note explain that Windows owns selection, confirmation and uninstall execution; that LaptopCare cannot verify completion or measure recovered space; that registry rows may not match a specific Settings entry; that there is usually no general undo; and that manual Settings steps remain available.
- **Launch-safety restrictions**: no registry `UninstallString`/`QuietUninstallString`, MSI command, arbitrary executable, user-supplied target or command interpreter is used.
- **Structured failures and offline steps**: existing status and error-category handling is preserved; a history write failure does not change the launch result.
- **Privacy**: the handoff records only id, timestamp, action id, outcome and error category; no app names, registry keys, URI or command line.
- **Validation recorded at merge**: portable tests and Windows CI run `50281477881` on `4e41f64` passed.

### Phase 4 — duplicate review and proposed recycling plan (second increment, merged through PR #7)

- **PR #7 merged at `63fc210`**; plan final head was `46f7b54`.
- **In-memory plan** (`DuplicateRecyclingPlan`, `DuplicateRecyclingPlanSession`): bound to one exact discovery result; every copy starts unselected, no original is designated, keep-one invariant, non-member and missing-identity rejection, complete-result-only policy, and invalidation on new/cleared results and stale rows.
- **UI and safety**: proposal-only section, check box column with accessible name, clear command, English/French guidance, no recycle or delete control, no filesystem writes, selections/paths/hashes kept out of activity history and saved files.
- **Validation recorded at merge**: portable tests, Windows CI run `50293600696` on `46f7b54` passed on Linux and Windows.

### Phase 4 — explicit read-only proposal revalidation (third increment, merged through PR #9)

- **Contract documented before implementation**: `docs/DECISIONS.md` records the revalidation contract, acceptance criteria, conservative outcomes, threading/resource rules, invalidation and point-in-time warning before the code was added.
- **Selection version and check binding** (`src/LaptopCare.Core/Storage/DuplicateRecyclingPlan.cs`, `src/LaptopCare.Core/Storage/DuplicatePlanRevalidation.cs`): `DuplicateRecyclingPlan.SelectionVersion` increases on every accepted selection change or clear. `DuplicateRevalidationResult` captures the exact plan, exact discovery result and selection version; `DuplicateRevalidationSession.IsCurrent` rejects detached or stale results. Per-group results and overall outcomes are `Passed`, `Failed` and `Cancelled`, with group states `Passed`, `Failed`, `Cancelled` and `Skipped`, distinct failure reasons (`ChangedOrReplaced`, `Missing`, `Unreadable`, `UnsafeOrScopeRejected`, `ContentMismatch`, `NoComparisonCopy`) and failed role (`ProposedCandidate` or `UnselectedComparisonCopy`, or no role for a content mismatch).
- **Explicit read-only service** (`src/LaptopCare.Application/Services/DuplicateProposalRevalidationService.cs`): requires a complete plan with at least one proposed candidate, reserves the shared scan/discovery operation gate and rejects overlaps with `DuplicateProposalRevalidationInProgressException`. It captures the exact candidate references and one unselected comparison copy per affected group without designating an original, keeper or replacement copy. It runs off the UI thread through `Task.Run`, processes groups and candidates sequentially, opens at most two content handles and two pooled 64 KiB buffers at a time, checks cancellation between reads/groups, disposes streams and buffers in `finally`, and maps changed, missing, unreadable, unsafe/scope, mismatch and missing-comparison cases conservatively. It reuses `IStorageContentReader`, so scope, protected-path, type, reparse/placeholder, identity, size, last-write, resolved-path and unchanged-handle validation are not weakened. It performs fresh byte comparison and never reuses discovery hashes. No filesystem write, recycle/delete adapter, uninstall, registry write, elevation, network call or automatic action exists.
- **View model and UI** (`StorageViewModel`, `StorageView.xaml`): **Check proposal (read-only)** and **Cancel check** run only on explicit request, are unavailable while busy or with no selected candidate, disable plan editing and other operations while running, and cancel on disposal with stale-generation protection. Any selection change, clear, folder/exclusion change or new scan/discovery result clears the stored check result. Overall outcome, summary, per-group lines, failure/role/skip/cancel text, progress and notices are localised in English and French. Guidance explains that the check reopens proposed candidates and one unselected comparison copy, validates metadata and content fresh, does not reuse discovery hashes, is only a point-in-time observation, does not permit recycling, does not guarantee later file changes and does not replace future execution-time validation or replacement-race handling.
- **Privacy**: check results, paths, selections, hashes and content stay in memory. No activity-history record is added and no paths, hashes, selections or check results are saved.
- **Future recycling prerequisites remain unimplemented**: fresh validation at execution time, path-replacement race handling, execution-time keep-one enforcement, partial-failure/cancellation policy and recovery limits are still required before any recycling writer is added. The read-only check is not an execution-time guard and does not eliminate replacement races.
- **Tests added or updated**:
  - portable `DuplicateRevalidationTests`: passing plans with fresh byte comparison and stream disposal, changed candidate and changed comparison copy, equal-size content mismatch, missing/unreadable/unsafe files, protected scope and missing comparison copy, unavailable/empty plan rejection, cancellation with cancelled and skipped groups, overlap rejection and gate release, bounded concurrent handles, and revalidation-session invalidation on selection/plan/result changes;
  - portable `LocalizationTests`: English/French revalidation guidance, point-in-time/no-permission wording, outcomes, failure roles/reasons and no recycling/savings/shell claims;
  - Windows `WindowsStorageTests`: disposable-filesystem fixtures with the real safe reader verify an unchanged plan passes, handles are released so files can be deleted, a missing candidate fails conservatively, and a changed comparison copy fails as changed/replaced with the comparison role;
  - Windows `SmokeTests`: fake-service WPF coverage of the explicit check button, guidance, passed result, fresh content re-read count, unchanged discovery hash call count, selection-change invalidation, content-mismatch failure, language switch preservation, exclusion invalidation and partial-result unavailability; no test recycles, deletes or modifies user files and no activity record is added.

### Phase 4 — revalidation concurrency fix (merged through PR #9)

- **Merged**: PR #9 merged at `47e9eb6`; fix final head `0a64b89`.

- **Review finding verified**: in PR #8, proposal check boxes were bound to the static row `CanPropose` value and stayed enabled during a check; `StorageViewModel.TrySetDuplicateProposal` did not reject edits while busy; and `DuplicateProposalRevalidationService` captured `SelectionVersion` and enumerated mutable plan selections on a worker thread after `Task.Run` started.
- **UI and callback guard**: `DuplicateMemberRow` now exposes `IsProposalEditable`, bound to the actual check box `IsEnabled` value. `StorageViewModel` updates it when revalidation starts and finishes (including cancellation and failure), passes the busy-aware initial state when rebuilding rows, and restores editing after completion. `TrySetDuplicateProposal` rejects edits while `IsBusy` and returns the unchanged plan state so the check box does not change. `ClearProposedCandidates` also rejects calls while busy.
- **Immutable request snapshot**: `DuplicateProposalRevalidationService.RevalidateAsync` captures `DuplicateRevalidationRequest` on the calling thread before `Task.Run`. The request contains the exact plan and discovery result instances, selection version, root path, proposed candidate references and one unselected comparison copy per affected group. The worker reads only that snapshot and never enumerates `DuplicateRecyclingPlan.SelectedCandidates`. Existing stale-result rejection, cancellation, overlap gate, bounded streams/buffers, disposal and keep-one rules are preserved.
- **Regression tests**: portable `DuplicateRevalidationTests` adds a controlled-clock test that blocks the worker before content access, mutates the plan after capture, proves the worker still uses the captured snapshot and proves the old selection version is rejected by the session. Windows `SmokeTests` uses a gated content stream to verify actual proposal check boxes are disabled during a check, attempted row and check box edits are rejected without changing effective state, editing returns after completion, cancellation reports `Cancelled` and restores editing, and check results stay invalidated on later selection changes. No test recycles, deletes or modifies user files.

### Windows validation milestone (PR #10 branch, 2026-12-18)

- **Environment check**: the workspace is Ubuntu Linux (`Linux ... x86_64`). No native Windows desktop or VM tool, PowerShell, Wine, QEMU, VMware/VirtualBox CLI or Docker was available. No interactive Windows check was executed. Linux cross-builds and Windows CI do not establish interactive GUI behaviour, so manual checks are blocked, not passed.
- **Code and test review**: reviewed the proposal check box and keep-one flow, edit lock and rejected edits, cancellation and restored editing, plan/check invalidation, revalidation failures and handle disposal, installed-software normalization/alias/scope/view handling, the fixed Installed apps handoff and activity outcome, and English/French layout and accessibility hooks. Keep-one enforcement, busy rejection, cancellation restoration, invalidation, inventory normalization and the fixed handoff mapping were already correct under automated tests. Two defects were confirmed and fixed:
  - **Partial stream reads caused a false content mismatch in revalidation**: `DuplicateProposalRevalidationService` compared one `ReadAsync` result from each file directly. A legal short read that returned different byte counts from two identical files produced `ContentMismatch`. The comparison now fills each bounded 64 KiB chunk up to 64 KiB or end of stream before comparing. Portable test `Revalidate_HandlesPartialStreamReadsWithoutFalseContentMismatch` uses deterministic 2-byte and 3-byte maximum reads; it failed before the fix and passes after it.
  - **Initial and minimum window size exceeded a 1366 × 768 display at 200% scaling**: the effective screen area is about 683 × 384 DIP (less with the taskbar), but the window required at least 900 × 560 DIP and started at 1100 × 740 DIP. The initial size is now clamped to `SystemParameters.WorkArea`, the minimum is 640 × 320 DIP, the navigation column is 200 DIP, the storage filter form reflows vertically and data-grid text columns keep readable minimum widths with horizontal scrolling when narrow. The WPF smoke test now resizes to 683 × 344 DIP, visits every page and asserts the window fits; it passed in Windows CI, but the layout was not viewed interactively.
- **Test strengthening**: the overlap regression test now reuses the same `StorageAnalysisService` gate after the first check, so a rerun proves the shared operation gate was released rather than only that overlap was rejected.
- **Manual check record**: all checklist items 1–56 remain **blocked/unrun** because no interactive Windows environment is available. The priority groups and their exact steps/expected outcomes are recorded in the validation run record in [MANUAL_CHECKS.md](MANUAL_CHECKS.md). No manual check was marked passed.

### Duplicate discovery partial-read hardening (this branch, 2026-12-18)

- **Finding disposition: confirmed and fixed.** PR #10 fixed legal partial-read handling in proposal revalidation, not in duplicate discovery. `DuplicateDiscoveryService.CompareAsync` still compared one raw `ReadAsync` byte count from each stream and treated different counts as different content, so two identical files whose streams returned uneven short reads produced no confirmed group. The sorted pipeline itself, `Sha256FileHashProvider` (which appends the actual bytes returned by each read), collision subgroup partitioning, hard-link deduplication and empty-file handling were reviewed: only the byte-for-byte comparison had the defect. Reproduced before the fix through `DiscoverAsync` with deterministic 7-byte and 11-byte maximum reads: content lengths 65,536, 65,537 and 131,085 bytes failed with an empty group collection; 0 and 1 byte passed. After the fix all cases pass.
- **Fix**: extracted the bounded chunk fill into internal `BoundedContentReader.ReadChunkAsync` in Application and used it in both `DuplicateDiscoveryService` and `DuplicateProposalRevalidationService` (removing the private duplicate). Each chunk fills up to 64 KiB or end of stream before bytes are compared. Discovery still wraps each side's reads in its own error handler, so failed-file attribution and skip reasons are unchanged; revalidation role attribution is unchanged. Unequal actual lengths, mismatches near boundaries, changed-handle verification failures, read failures, cancellation, stream disposal, bounded concurrency and the shared operation gate keep their existing behaviour. No filesystem write, recycle, deletion or new feature was added.
- **Regression coverage** (portable `DuplicateDiscoveryTests`, public `DiscoverAsync` workflow): uneven partial reads at 0, 1, exact 64 KiB, 64 KiB + 1 and two buffers + 13 bytes; content mismatches one byte before, at and one byte after the 64 KiB boundary with a forced hash collision; unequal actual stream lengths with a forced hash collision; a read failure during byte comparison that skips the failed file and disposes both streams; and cancellation during partial-read comparison that returns `Cancelled` and disposes streams. Existing hash-collision subgroup, hard-link, empty-file, change-during-reading, cancellation, overlap and buffer-bound tests are retained.
- **Limits**: the new regression tests use deterministic synthetic streams. Native Windows interactive checks and real shared-read/provider behaviour remain blocked or unverified as listed below; passing CI does not complete manual checks.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 199, Failed: 0, Skipped: 0** |

- Windows tests, fixtures and the WPF STA smoke test cannot run on Linux; they ran in Windows CI. No local or CI test recycles, deletes or modifies user files.

### Duplicate discovery partial-read hardening CI

- **Run 50350353040** on code head `f4f11c0da3c19c64d67237bc01e62b9c6048d547` (this branch): **success**.
  - **Linux job** `155325699558`: restore, Release build and 199 portable tests passed.
  - **Windows job** `155325698683`: restore, Release build, 199 portable tests, Windows adapter/fixture tests and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable`, 62,071,250 bytes, artefact id `17251435604`, API digest `sha256:c73274eadffbb2ec40af0994bf7dd691d2435c33eec3461081a46069aad3d7bc`.
  - The final documentation commit changes only documentation; CI on the final branch head is checked and reported in the task handover.

### Windows validation milestone CI (PR #10)

- **Run 50343948380** on code head `ce98e6c633effddf42fb1ac08d021d6a1f3846da` (PR #10 branch): **success**.
  - **Linux job** `155303530263`: restore, Release build and 188 portable tests passed.
  - **Windows job** `155303529767`: restore, Release build, 188 portable tests, Windows adapter/fixture tests and the WPF STA smoke test (including the new 683 × 344 DIP effective-work-area check) passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable`, 62,071,198 bytes, artefact id `17247648847`, API digest `sha256:e8320d37ec2dedda9a43966ba7551f152864ddf031d1baa8d632b21c9e100486`.
  - The final documentation commit changes only documentation; CI on the final branch head is checked and reported in the task handover.
- **Run 50312749751** on code head `10db5c83bfe265a946283dbc00e3afd817e59e3b` (branch push): **success**.
  - **Linux job** `155194925422`: restore, Release build and 187 portable tests passed.
  - **Windows job** `155194925826`: restore, Release build, 187 portable tests, Windows adapter/fixture tests and the WPF STA smoke test (including the new active-check editing and snapshot coverage) passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable`, 62,070,643 bytes, artefact id `17234880246`, API digest `sha256:a00f18d6a767ae76ee01965c1b33dbfb3f8810c6f592b7fd1b26adc03b3a2889`.
  - The final documentation commit changes only documentation; CI on the final branch head is checked and reported in the task handover.
- **PR #8 code run 50302388280** on code head `d064ec21c5a8fe5fecae48d2f110f30c9aea03b7` (branch push): **success**.
  - **Linux job** `155159413142`: restore, Release build and 186 portable tests passed.
  - **Windows job** `155159413473`: restore, Release build, 186 portable tests, Windows adapter/fixture tests including the new revalidation fixtures, and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable`, 62,070,350 bytes, artefact id `17229163894`, API digest `sha256:2b9305e1388eb816ead76ac3560fd22f2767bfe52527dec864d57083ca631920`.
- The documentation commit changes only documentation; CI on the final branch head is checked and reported in the task handover.
- Historical: PR #2 final run on `3568825` succeeded; scope-safety fix run `50171369398` on `6330c45` succeeded; PR #3 merged at `83b19b1`; duplicate-discovery final run `50192833859` on `3cf88f0` succeeded; PR #4 merged at `6f5b0ff`; installed-software inventory final run `50276109082`/`50277125577` succeeded; PR #5 merged at `d4f82bd`; handoff run `50282678431` succeeded; PR #6 merged at `43db715`; duplicate plan final run `50293600696` on `46f7b54` succeeded; PR #7 merged at `63fc210`.

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–56 remain **blocked/unrun** because no native Windows desktop or VM is available in this environment. All earlier checks, the revalidation checks 50–56, the duplicate plan checks 45–49, the installed-software checks 34–39, the handoff checks 40–44 and the layout/keyboard/accessibility checks are outstanding. No manual check passed in this milestone.
- Real-machine installed-software inventory coverage, the production `WindowsInstalledSoftwareRegistry` adapter against real registry keys, restricted-key behaviour, stale entries and comparison with Windows Settings remain unverified. Windows fixture tests use an in-memory registry abstraction only.
- Interactive Windows uninstall handoff remains unverified: opening the real Installed apps page from LaptopCare, Windows ownership of selection/confirmation/uninstall, policy-blocked or unavailable Settings failure behaviour, offline manual steps, French/accessibility, and privacy in the real GUI have not been observed here.
- Interactive duplicate plan and revalidation checks remain unverified: real check box operation, keyboard access to check/cancel buttons, accessible names, high contrast/200% scaling, French layout, passing/failing/cancelled/skipped presentation, cancellation responsiveness, disabled editing during a check and handle release in the real GUI have not been observed on Windows. Windows CI runs automated fixtures and the WPF STA smoke test only.
- Windows automated filesystem fixtures use disposable local files only; real OneDrive/cloud-provider placeholder hydration, volume mount points on a test volume and interactive Explorer handoff remain unverified. The Windows fixtures test the real reader on disposable local files but not real cloud placeholders or mid-check replacement races.
- The duplicate-discovery partial-read regression tests use deterministic synthetic streams. Real Windows sharing and short-read behaviour under contention was not exercised interactively; automated Windows fixtures still pass in CI.

## Known limitations and assumptions

- The duplicate recycling plan is a proposal only, and revalidation is an explicit read-only check only. Nothing is recycled, deleted or changed; there is no recycling adapter, permanent deletion, cleanup execution or undo. Logical file sizes are not guaranteed recoverable space and equal content does not prove a copy is unnecessary. Selections and check results live in memory only and are lost when the app closes, the folder/exclusions change, or results are cleared or replaced.
- A passed revalidation is a point-in-time observation. It does not permit recycling, does not guarantee that files stay unchanged afterwards and does not close the path-replacement race between check and any future action. Execution-time validation, race handling, execution-time keep-one enforcement, partial-failure/cancellation policy and recovery limits are not implemented.
- Revalidation checks proposed candidates against one unselected comparison copy per affected group and does not search for or choose another copy on failure. It does not check unrelated unselected copies in the group. Content mismatch does not identify which side changed and blames no role.
- Marking is unavailable for partial, cancelled and inaccessible results by design; only a complete duplicate search permits proposals or revalidation. Hard links, unknown identities, protected paths, excluded paths, reparse points and offline/cloud placeholders cannot enter confirmed groups or be added through the plan.
- The supervised handoff only opens Windows Settings. Windows owns app selection, confirmation and uninstall execution; LaptopCare cannot verify that an uninstall completed, observe what Windows did afterwards or measure space recovered. An uninstall usually has no general undo.
- Inventory rows come from the registry and may not match specific Windows Settings entries by name, scope or version. The handoff is generic and does not preselect, identify or target an app.
- Installed software inventory remains strictly read-only and limited to the supported uninstall registry locations; Store/MSIX apps without those entries, portable apps, drivers and updates can be missing. Unreadable sources/entries make the result partial. Registry estimated sizes are not guaranteed reclaimable space.
- Direct uninstall execution, queued uninstall, leftover cleanup and file recycling are not implemented. A future recycling writer requires fresh content and identity validation, path-replacement race handling, execution-time keep-one enforcement, partial-failure and cancellation policy, and recovery limits; none of these safeguards are implemented by the read-only plan or revalidation.
- Duplicate discovery and folder analysis remain read-only with the earlier limitations: no deletion, recycling, original designation or guaranteed savings.
- The UI remains English/French only; interactive GUI and accessibility checks are outstanding. The portable ZIP is an unsigned development artefact, not a signed release.
- PR creation may not be possible from this environment (branch push through the connected Git integration works, but no `gh` client or GitHub token is available); if so, the compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/duplicate-discovery-partial-read-hardening?expand=1`.
- The 200% scaling layout changes passed an automated WPF sizing smoke test in Windows CI, but no human viewed the pages at 200% scaling, high contrast or in French. Automated sizing is not a substitute for the interactive checks in items 12, 24, 33, 38, 42, 49 and 55.

## Next concrete task

Maintainer reviews and merges the duplicate-discovery partial-read hardening PR when satisfied. Then run the blocked interactive Windows checks on a disposable Windows 11 x64 VM with a standard account, starting with the six priority groups recorded in [MANUAL_CHECKS.md](MANUAL_CHECKS.md): proposal check boxes and edit lock; plan/check invalidation; revalidation against changed, missing, unreadable and replaced disposable files; production installed-software coverage against Windows Settings; the Installed apps handoff and activity outcome; and English/French layout, keyboard, accessible names, high contrast, 200% scaling and 1366 × 768. Record each as passed, failed, blocked or unrun with evidence, and fix only confirmed defects with regression tests. Do not start a recycling writer or direct uninstall execution until the prerequisites in `docs/DECISIONS.md` are designed, implemented and tested with their own safety, recovery and validation work. Passing the current checks would not establish readiness for recycling execution.

## Git and persistence

- Feature branch `freebuff/duplicate-discovery-partial-read-hardening` is based on `main` (`b3d7085`, PR #10 merge); `main` was not changed.
- This branch's code commit is `f4f11c0da3c19c64d67237bc01e62b9c6048d547`; its Windows CI run `50350353040` passed on Linux and Windows. The final documentation commit is recorded in the task handover.
- The previous PR #10 branch `freebuff/windows-validation-milestone` was merged at `b3d7085`; PR #9 `freebuff/phase4-revalidation-concurrency-fix` was merged at `47e9eb6`.
- Local `artifacts/` is ignored by Git; CI uploads the portable ZIP as an artefact.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, then run the Release build and portable tests (commands in README).
3. Check CI on the latest head and record the result; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
