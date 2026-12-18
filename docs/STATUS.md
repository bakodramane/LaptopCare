# Status

**Last updated:** 2026-12-18
**Branch:** `freebuff/phase4-installed-apps-handoff` (base `main` @ `d4f82bd`, PR #5 merge)
**Current increment:** Phases 0 and 1 are complete. The read-only Phase 2 increments (folder storage analysis and duplicate discovery), Phase 3 read-only installed software inventory (PR #5) and the first Phase 4 increment (supervised handoff to Windows Installed apps) are implemented. There is still no deletion, recycling, direct uninstall execution, registry write, installer or signed release.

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

- **PR #5 merged at `d4f82bd`**; inventory final head was `00a050f`. The feature is unchanged by the current increment.
- **Explicit action and coverage explanation**: the Apps and memory page has a **List installed applications** button in a dedicated card. Text explains the four read-only uninstall registry sources, that Store/MSIX apps without those entries, portable apps, drivers and updates can be missing, and that Windows Settings may show more. Nothing is read automatically.
- **Sources, normalization and missing metadata** (`WindowsInstalledSoftwareReader`, `InstalledSoftwareService`): `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` under HKLM and HKCU in 64-bit and 32-bit views; unnamed entries, system components and update/child entries are skipped; missing/invalid version, publisher, `InstallDate` (`yyyyMMdd` only) and `EstimatedSize` (positive KB only) become unknown and show **Unknown**, never zero.
- **Scopes, views and duplicates**: each row keeps scope and view labels; only identical registrations with the same scope, key name and metadata across views are merged once (preferring 64-bit). Registry sizes are labelled installer estimates, not guaranteed reclaimable space.
- **Threading, cancellation and failures**: synchronous reader runs through `Task.Run`, an exclusive gate rejects overlaps, cancellation returns `Cancelled`, access/read failures become `Partial`, stale results are ignored, and skipped details are capped at 200 with complete counts.
- **Read-only and privacy boundary**: registry access is read-only (`writable: false`); no writes, deletion, uninstall execution, elevation, network or telemetry; inventory details are not written to activity history or saved files.
- **Validation recorded at merge**: portable tests passed; CI run `50277125577` on `00a050f` passed on Linux and Windows.

### Phase 4 — supervised Installed apps handoff (first increment, this branch)

- **Reused fixed handoff**: the existing `OpenInstalledApps` action is now presented as **Uninstall apps in Windows** and still maps only to `LaunchTarget.AppsFeaturesSettings` (`ms-settings:appsfeatures`, `DestinationKind.WindowsSettings`). No duplicate launcher, per-row action or arbitrary target was added. Nothing opens automatically.
- **Windows ownership and limits (English/French)**: the action title, description and offline steps, the inventory card note and the Activity history note explain that Windows owns the app list, selection, confirmation and uninstall execution; that LaptopCare cannot verify that an uninstall completed or measure the space recovered; that registry inventory entries may not match a specific Windows Settings entry by name or scope; that there is usually no general undo; and that offline Settings steps remain available.
- **Launch-safety restrictions**: only the existing fixed enum target is used. LaptopCare never reads or executes registry `UninstallString` or `QuietUninstallString` values, MSI product commands, arbitrary executables, user-supplied targets or arguments, and invokes no command interpreter. No deletion, recycling, leftover cleanup, registry writes, elevation or automatic action was added.
- **Structured failures and offline steps**: existing `MaintenanceActionService` and `ActionItemViewModel` preserve `LaunchStatus` and `ErrorCategory` (`Cancelled`, `AccessDenied`, `NotFound`, `LaunchFailed`, `Blocked`, `InvalidRequest`), map them to distinct activity outcomes and show the manual Installed apps steps on failure. A history write failure does not change the launch result.
- **Privacy**: the generic handoff records only `Id`, `TimestampUtc`, action id, outcome and error category. It stores no app names, registry keys, inventory metadata, URI, executable or command line. Inventory listing still adds no history.
- **Tests added or updated**:
  - portable `LaunchTests`: the Installed apps handoff is restricted to the fixed Settings target and the fixed target/action sets contain no uninstall-command route; structured failure categories map to the correct outcomes and only `AppsFeaturesSettings` is called;
  - portable `LocalizationTests`: English/French guidance explains Windows ownership, no completion verification, no recovered-space measurement, no general undo, offline Settings steps and no app names in history, and does not advertise uninstall commands or shells;
  - portable `PersistenceTests`: the Installed apps handoff writes only structured redacted activity JSON with no URI, registry, inventory or uninstall-command fields;
  - Windows `SmokeTests`: checks the bound inventory uninstall note and action guidance in English and French using the fake launcher and fake services; never opens Settings or launches an uninstaller.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 165, Failed: 0, Skipped: 0** |

- Windows tests and the WPF STA smoke test cannot run on Linux; they run in Windows CI. No local test or CI test opens Windows Settings or launches a real uninstaller.

### Windows CI validation

- **Run 50281477881** on code head `4e41f64` (branch push): **success**.
  - **Linux job** `155088600036`: restore, Release build and 165 portable tests passed.
  - **Windows job** `155088599672`: restore, Release build, 165 portable tests, Windows adapter/fixture tests and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable` (`laptopcare-win-x64-portable.zip`, 62,045,670 bytes, artefact id `17219406901`, SHA-256 `0f324b375fbe0d513444f0b18b0a4022a396e518b2fe04a812b538c8af05905d`).
- The documentation commit changes only documentation; CI is checked on the final branch head and reported in the handover.
- Historical: PR #2 final run on `3568825` succeeded; scope-safety fix run `50171369398` on `6330c45` succeeded; PR #3 merged at `83b19b1`; duplicate-discovery final run `50192833859` on `3cf88f0` succeeded; PR #4 merged at `6f5b0ff`; installed-software inventory final run `50276109082`/`50277125577` succeeded; PR #5 merged at `d4f82bd`.

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–44 remain **unrun** in this cloud environment; all earlier checks and the new handoff checks 40–44 are outstanding.
- Real-machine installed-software inventory coverage, the production `WindowsInstalledSoftwareRegistry` adapter against real registry keys, restricted-key behaviour, stale entries and comparison with Windows Settings remain unverified. Windows fixture tests use an in-memory registry abstraction only.
- Interactive Windows uninstall handoff remains unverified: opening the real Installed apps page from LaptopCare, Windows ownership of selection/confirmation/uninstall, policy-blocked or unavailable Settings failure behaviour, offline manual steps, French/accessibility, and privacy in the real GUI have not been observed here.
- Windows automated filesystem fixtures use disposable local files only; real OneDrive/cloud-provider placeholder hydration, volume mount points on a test volume and interactive Explorer handoff remain unverified.

## Known limitations and assumptions

- The supervised handoff only opens Windows Settings. Windows owns app selection, confirmation and uninstall execution; LaptopCare cannot verify that an uninstall completed, observe what Windows did afterwards or measure space recovered. An uninstall usually has no general undo.
- Inventory rows come from the registry and may not match specific Windows Settings entries by name, scope or version. The handoff is generic and does not preselect, identify or target an app.
- Installed software inventory remains strictly read-only and limited to the supported uninstall registry locations; Store/MSIX apps without those entries, portable apps, drivers and updates can be missing. Unreadable sources/entries make the result partial. Registry estimated sizes are not guaranteed reclaimable space.
- Direct uninstall execution, queued uninstall, leftover cleanup and file recycling are not implemented. They require separate safety, recovery and rollback designs before any writing feature is built.
- Duplicate discovery and folder analysis remain read-only with the earlier limitations: no deletion, recycling, original designation or guaranteed savings.
- The UI remains English/French only; interactive GUI and accessibility checks are outstanding. The portable ZIP is an unsigned development artefact, not a signed release.
- PR creation may not be possible from this environment (git push works, but no authenticated GitHub API/`gh` client is available); if so, the compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/phase4-installed-apps-handoff?expand=1`.

## Next concrete task

Open and review the supervised Installed apps handoff PR against `main`, then run the outstanding interactive Windows manual checks on a disposable VM, including items 34–44 (real inventory comparison, Settings handoff, failure/offline steps, French/accessibility and privacy). Remaining Phase 4 work (direct uninstall execution, queued uninstall and file recycling) must not start until its safety model, recovery/rollback behaviour and validation are designed and tested.

## Git and persistence

- Feature branch `freebuff/phase4-installed-apps-handoff` is based on `main` (`d4f82bd`, PR #5 merge); `main` was not changed.
- Implementation commit `4e41f64` was pushed and verified on `origin/freebuff/phase4-installed-apps-handoff`; final documentation commit and CI result are recorded in the task handover.
- Local `artifacts/` is ignored by Git; CI uploads the portable ZIP as an artefact.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, then run the Release build and portable tests (commands in README).
3. Check CI on the latest head and record the result; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
