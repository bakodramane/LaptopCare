# Status

**Last updated:** 2026-12-18
**Branch:** `freebuff/phase4-duplicate-recycling-plan` (base `main` @ `43db715`, PR #6 merge)
**Current increment:** Phases 0 and 1 are complete. The read-only Phase 2 increments (folder storage analysis and duplicate discovery), Phase 3 read-only installed software inventory (PR #5), the first Phase 4 increment (supervised handoff to Windows Installed apps, PR #6) and the second Phase 4 increment (read-only duplicate review and proposed recycling plan) are implemented. There is still no deletion, recycling, direct uninstall execution, registry write, installer or signed release.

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

### Phase 4 — duplicate review and proposed recycling plan (second increment, this branch)

- **Review model documented before implementation**: `docs/DECISIONS.md` records the review model, acceptance criteria, conservative incomplete-result policy and the prerequisites for a future recycling implementation before the code was added.
- **In-memory plan** (`src/LaptopCare.Core/Storage/DuplicateRecyclingPlan.cs`): `DuplicateRecyclingPlan` is bound to one exact `DuplicateDiscoveryResult`; `DuplicateRecyclingPlanSession` keeps the plan for the same result and clears it for a new or cleared result. Every copy starts unselected, no original is designated, and selection is rejected if it would leave a group with no unselected copy. Non-members, members without a file identity and stale members from another result are rejected.
- **Conservative policy**: proposals are available only for a `Complete` discovery result. `Partial`, `Cancelled` and `Inaccessible` results can be reviewed, but candidate marking is unavailable and the UI explains that a complete duplicate search is required. Results and the plan are cleared when a new scan or duplicate search starts, and plan editing is unavailable while busy.
- **Proposal labelling (English/French)**: the new plan section says it is only a proposal and that nothing has been recycled, deleted or changed. Text explains that identical content does not prove a copy is unnecessary, that logical file sizes are not guaranteed recoverable space, and that every group must keep at least one unselected copy. The summary shows proposed candidate count, group count and proposed logical bytes (not guaranteed recoverable). The table has a check box column with a localised accessible name including the file path, and a **Clear proposed candidates** command.
- **Invalidation and stale rows**: folder, exclusion, scan and result changes clear the result and the plan; old plan selections are cleared. Detached rows from an older result cannot attach to a new result; rebuilding rows for the same result preserves valid selections (for example after a language switch).
- **Safety boundaries**: no recycling, deletion, filesystem write, recycle-bin adapter, uninstall execution, registry write, elevation or automatic action was added. Existing hard-link, unknown-identity, protected-path, reparse-point and placeholder restrictions in discovery are unchanged. Plan selections, paths and hashes stay in memory and are not written to Activity history or saved files.
- **Future recycling prerequisites**: `docs/DECISIONS.md` documents the required fresh content/identity validation, path-replacement race handling, execution-time keep-one enforcement, partial-failure/cancellation policy and recovery limits. These are **not implemented** by this read-only plan.
- **Tests added or updated**:
  - portable `DuplicateRecyclingPlanTests`: empty start state, keep-one invariant for groups of two and more, group independence, non-member/missing-identity/arbitrary-path rejection, partial/cancelled/inaccessible review-only policy, session same-result retention, new/cleared result invalidation and stale-member rejection;
  - portable `LocalizationTests`: English/French plan guidance, proposal/no-recycle wording, logical-size caveat, keep-one and original wording, incomplete-result policy, and no success/savings or shell claims;
  - Windows `SmokeTests`: bound plan text, check box column header, selection and keep-one rejection notice, clear command, language switch preservation, exclusion-change invalidation, stale-row rejection and a partial-result review-only check, using fake services only. No test recycles, deletes or writes files.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 174, Failed: 0, Skipped: 0** |

- Windows tests and the WPF STA smoke test cannot run on Linux; they run in Windows CI. No local test or CI test recycles, deletes or modifies files.

### Windows CI validation

- **Run 50292494907** on code head `e890e6a` (branch push): **success**.
  - **Linux job** `155125886490`: restore, Release build and 174 portable tests passed.
  - **Windows job** `155125887118`: restore, Release build, 174 portable tests, Windows adapter/fixture tests and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable`, 62,053,650 bytes, artefact id `17225495421`, API digest `sha256:9c934c927d84d81dbc54a2b2456cac139a9d09a3dd608f6c74421cbd7d08dd3d`.
- Earlier code runs `50291039115` and `50292047327` failed only in the new Windows smoke assertions (detached-row sync and test language ordering); both were fixed in `3325aa1` and `e890e6a`.
- The documentation commit changes only documentation; CI is checked on the final branch head and reported in the handover.
- Historical: PR #2 final run on `3568825` succeeded; scope-safety fix run `50171369398` on `6330c45` succeeded; PR #3 merged at `83b19b1`; duplicate-discovery final run `50192833859` on `3cf88f0` succeeded; PR #4 merged at `6f5b0ff`; installed-software inventory final run `50276109082`/`50277125577` succeeded; PR #5 merged at `d4f82bd`; handoff run `50282678431` succeeded; PR #6 merged at `43db715`.

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–49 remain **unrun** in this cloud environment; all earlier checks and the new plan checks 45–49 are outstanding.
- Real-machine installed-software inventory coverage, the production `WindowsInstalledSoftwareRegistry` adapter against real registry keys, restricted-key behaviour, stale entries and comparison with Windows Settings remain unverified. Windows fixture tests use an in-memory registry abstraction only.
- Interactive Windows uninstall handoff remains unverified: opening the real Installed apps page from LaptopCare, Windows ownership of selection/confirmation/uninstall, policy-blocked or unavailable Settings failure behaviour, offline manual steps, French/accessibility, and privacy in the real GUI have not been observed here.
- Interactive duplicate plan checks remain unverified: real check box keyboard operation, accessible names, high contrast/200% scaling, French layout, keep-one feedback in the GUI, invalidation when changing folder/exclusions and partial/cancelled result presentation have not been observed on Windows.
- Windows automated filesystem fixtures use disposable local files only; real OneDrive/cloud-provider placeholder hydration, volume mount points on a test volume and interactive Explorer handoff remain unverified.

## Known limitations and assumptions

- The duplicate recycling plan is a proposal only. Nothing is recycled, deleted or changed; there is no recycling adapter, permanent deletion, cleanup execution or undo. Logical file sizes are not guaranteed recoverable space and equal content does not prove a copy is unnecessary. Selections live in memory only and are lost when the app closes, the folder/exclusions change, or results are cleared or replaced.
- Marking is unavailable for partial, cancelled and inaccessible results by design; only a complete duplicate search permits proposals. Hard links, unknown identities, protected paths, excluded paths, reparse points and offline/cloud placeholders cannot enter confirmed groups or be added through the plan.
- The supervised handoff only opens Windows Settings. Windows owns app selection, confirmation and uninstall execution; LaptopCare cannot verify that an uninstall completed, observe what Windows did afterwards or measure space recovered. An uninstall usually has no general undo.
- Inventory rows come from the registry and may not match specific Windows Settings entries by name, scope or version. The handoff is generic and does not preselect, identify or target an app.
- Installed software inventory remains strictly read-only and limited to the supported uninstall registry locations; Store/MSIX apps without those entries, portable apps, drivers and updates can be missing. Unreadable sources/entries make the result partial. Registry estimated sizes are not guaranteed reclaimable space.
- Direct uninstall execution, queued uninstall, leftover cleanup and file recycling are not implemented. A future recycling writer requires fresh content and identity validation, path-replacement race handling, execution-time keep-one enforcement, partial-failure and cancellation policy, and recovery limits; none of these safeguards are implemented by this read-only plan.
- Duplicate discovery and folder analysis remain read-only with the earlier limitations: no deletion, recycling, original designation or guaranteed savings.
- The UI remains English/French only; interactive GUI and accessibility checks are outstanding. The portable ZIP is an unsigned development artefact, not a signed release.
- PR creation may not be possible from this environment (git push works, but no authenticated GitHub API/`gh` client is available); if so, the compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/phase4-duplicate-recycling-plan?expand=1`.

## Next concrete task

Open and review the duplicate recycling plan PR against `main`, then run the outstanding interactive Windows manual checks on a disposable VM, including duplicate plan items 45–49 and the earlier handoff/inventory checks. Do not start a recycling writer or direct uninstall execution until the prerequisites in `docs/DECISIONS.md` are designed, implemented and tested with their own safety, recovery and validation work.

## Git and persistence

- Feature branch `freebuff/phase4-duplicate-recycling-plan` is based on `main` (`43db715`, PR #6 merge); `main` was not changed.
- Code commits `40b5b84`, `3325aa1` and `e890e6a` were pushed and verified on `origin/freebuff/phase4-duplicate-recycling-plan`; final documentation commit and CI result are recorded in the task handover.
- Local `artifacts/` is ignored by Git; CI uploads the portable ZIP as an artefact.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, then run the Release build and portable tests (commands in README).
3. Check CI on the latest head and record the result; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
