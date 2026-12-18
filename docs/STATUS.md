# Status

**Last updated:** 2026-12-18
**Branch:** `freebuff/installed-software-inventory` (base `main` @ `6f5b0ff`; PR #2, PR #3 and PR #4 are merged)
**Current increment:** Phases 0 and 1 are complete. Phase 2 read-only increments (folder storage analysis and explicit duplicate discovery) merged through PR #4. This branch implements the Phase 3 read-only increment: installed software inventory. There is still no deletion, recycling, uninstall execution, registry write, installer or signed release.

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

### Phase 3 — read-only installed software inventory (this branch)

- **Explicit action and coverage explanation**: the Apps and memory page has a **List installed applications** button in a dedicated card. Text explains that LaptopCare reads the standard Windows uninstall registry entries for all users and the current user in 64-bit and 32-bit views, that Store/MSIX apps without those entries, portable apps, drivers and updates can be missing, and that Windows Settings may show more. Nothing is read on page open or automatically.
- **Supported Windows sources** (`WindowsInstalledSoftwareReader`): `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall` under all-users (HKLM) and current-user (HKCU), each opened read-only in both `RegistryView.Registry64` and `RegistryView.Registry32`. These locations are available to standard accounts without elevation.
- **Normalization and missing metadata** (`InstalledSoftwareService`):
  - entries without a display name are skipped as `Unnamed`;
  - `SystemComponent` entries are skipped as `SystemComponent`;
  - entries with `ParentKeyName` or `ReleaseType` `Update`, `Hotfix` or `Security Update` (case-insensitive) are skipped as `UpdateEntry`;
  - missing/blank version or publisher, invalid or missing `InstallDate`, and missing, zero, negative, unparsable or overflowing `EstimatedSize` become unknown and are labelled **Unknown** in the UI, never zero;
  - `InstallDate` is accepted only as exact `yyyyMMdd`; `EstimatedSize` is treated as KB only when positive and converted to bytes.
- **Scopes, registry views and duplicates**: every row shows its scope (current user or all users) and view (64-bit or 32-bit). Entries with the same display name in different scopes or under different registry key names stay separate because they can be different installations. Only an identical registration (same scope, key name and metadata) seen in both views is merged once, preferring the 64-bit view; the merged count is shown. Skipped entries or sources are summarized by reason and listed up to 200 entries (counts remain complete).
- **Read-only results and estimates**: rows show Name, Version, Publisher, Installed date, Estimated size, Scope and Registry view, sortable without changing data. Summary shows shown count, missing date count, missing size count, skipped count and merged view-alias count. The UI labels registry sizes as installer estimates in KB, not guaranteed space to free, and never sums them into a savings claim. Partial and cancelled outcomes are distinct. There is no uninstall, selection-for-action, delete or registry-write control.
- **Threading, cancellation, isolation and stale-result protection**: the service runs the synchronous reader on a worker thread through `Task.Run`. A single exclusive gate rejects overlapping requests with `InstalledSoftwareInProgressException`; the view model disables the command while loading, clears previous results when a new listing starts, cancels the request on dispose, ignores stale generations and shows structured errors. Cancellation is checked before each source and entry, returns a distinct `Cancelled` result and releases the gate. Registry source/entry access or read failures are isolated, other entries remain visible, and the outcome becomes `Partial`.
- **Read-only and privacy boundary**: the production registry adapter opens keys with `writable: false` and exposes no write or delete operation. There is no uninstall execution, deletion, elevation request, command interpreter, network access or telemetry. Listing does not add activity-history records and inventory data is not persisted; application names, registry keys, dates and sizes are not written to ordinary logs or activity history.
- **Localisation and accessibility**: all labels, explanations, outcomes, skip reasons, scope/view names and column headers exist in British English and French; key parity and enum coverage are tested. Standard WPF controls and system brushes are used; the DataGrid has an accessible name and localized column headers.
- **Tests added**:
  - portable `InstalledSoftwareTests` (12): metadata normalization and unknown values, all scopes/views, view-alias deduplication versus distinct scopes/versions, policy skips, read-failure isolation and Partial outcome, deterministic ordering, pre-cancellation and cancellation during read, overlap rejection and later run, reader-failure gate release, skipped list cap, and localization enum coverage;
  - Windows `WindowsInstalledSoftwareTests` (4): in-memory disposable registry fixture across all four sources, value parsing, access/read failure isolation with Partial inventory, cancellation during enumeration, pre-cancelled reader, and disposal of opened keys; the fixture never reads, creates or modifies real registry keys or installed-application entries;
  - WPF STA smoke test extended with a fake installed-software reader: no load before the explicit action, rows with known/unknown metadata and scope/view labels, partial outcome and skipped rows, no activity or launcher calls, and English/French column headers plus French row text.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 157, Failed: 0, Skipped: 0** |
| `dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --configuration Release -r win-x64 --self-contained true -o artifacts/portable` | Passed; `LaptopCare.exe` and `fr/LaptopCare.Core.resources.dll` present |

- Windows tests and the WPF STA smoke test cannot run on Linux; they run in Windows CI. The local cross-built publish was not launched on Windows and is not GUI or real-registry validation.

### Windows CI validation

- **Run 50276109082** on code head `5235142` (branch push): **success**.
  - **Linux job** `155070338934`: restore, Release build and 157 portable tests passed.
  - **Windows job** `155070338307`: restore, Release build, 157 portable tests, Windows adapter/fixture tests (including the in-memory registry fixture tests) and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable` (`laptopcare-win-x64-portable.zip`, 62,044,672 bytes, artefact id `17217059341`). Exact Windows test counts are not read from authenticated CI logs; job/check status and artefact metadata were read from the public API.
- **Earlier failed run on this branch:** run `50274873338` on `d16ad02` failed only a Windows fixture assertion that expected a never-opened fake registry key to be disposed; fixed in test-only commit `5235142`, which asserts opened/disposed and not-opened keys explicitly. No product code changed for that fix.
- The documentation commit on this branch changes only documentation; CI is checked on the final branch head and reported in the handover. The push trigger includes `freebuff/installed-software-inventory` temporarily so CI can run without a PR; remove that branch entry and the old `freebuff/duplicate-discovery` entry (already replaced) once this PR is merged.
- Historical: PR #2 final run on `3568825` succeeded; scope-safety fix run `50171369398` on `6330c45` succeeded; PR #3 merged at `83b19b1`; duplicate-discovery code run `50192366202` on `f0e54c9` and final run `50192833859` on `3cf88f0` succeeded (artefact `laptopcare-win-x64-portable`, id `17181195713`); PR #4 merged at `6f5b0ff`.

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–39 remain **unrun** in this cloud environment; earlier Phase 0/1 checks, Phase 2 scope/duplicate checks, and the new installed-software checks 34–39 are all explicitly outstanding.
- New installed-software checks cover the explicit read-only action, source/scope/view coverage and unknown metadata, estimate wording, access-failure/cancellation/overlap/close behaviour, French/keyboard/high-contrast/200% scaling/sorting, and privacy/network checks.
- The Windows fixture tests use an in-memory registry abstraction and never touch the real registry. The production `WindowsInstalledSoftwareRegistry` adapter that opens real `HKLM`/`HKCU` keys is compile-verified only; real-machine inventory coverage, restricted-key behaviour, stale entries and comparison with Windows Settings remain unverified and must be checked on a disposable Windows VM.
- Windows automated filesystem fixtures use disposable local files only; real OneDrive/cloud-provider placeholder hydration, volume mount points on a test volume and interactive Explorer handoff remain unverified. `WindowsFolderPresenter` tests still use rejected/missing paths so CI does not open Explorer.

## Known limitations and assumptions

- Installed software inventory is strictly read-only. It lists only uninstall entries registered in the supported uninstall registry locations; Store/MSIX apps that do not write those entries, portable apps, drivers and updates can be missing. Registry entries can be stale or lack version, publisher, install date or size. Unreadable sources/entries are skipped and make the result partial; LaptopCare does not elevate to read them. There is no uninstall execution, registry write, deletion, queue or decision workflow.
- Per-user and per-machine entries and both registry views are labelled and kept distinct. Only identical registrations with the same scope, key name and metadata are merged as view aliases; different key names are not merged even when names match, because they can represent separate installations. Registry values can change between entries reads; there is no registry snapshot.
- Registry estimated sizes are installer values in KB and are not guaranteed reclaimable space; missing size/date is shown as Unknown. Skipped details are capped at 200 entries while counts remain complete. Results live in memory only; no inventory report or history is saved.
- Duplicate discovery and folder analysis remain read-only with the earlier limitations: content reads deny write/delete sharing and skip files with sharing conflicts; changes preserving identity/size/last-write may evade recheck; files without identity are skipped from duplicate hashing; equal content does not prove a copy is unnecessary; no original designation, deletion, recycling or guaranteed savings.
- The UI remains English/French only; interactive GUI and accessibility checks are outstanding. The portable ZIP is an unsigned development artefact, not a signed release.
- PR creation may not be possible from this environment (git push works, but no authenticated GitHub API/`gh` client was available previously); if so, the compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/installed-software-inventory?expand=1`.

## Next concrete task

Open/review the installed-software inventory PR against `main` and run the outstanding interactive Windows manual checks on a disposable VM, including comparing the inventory with Windows Settings (Installed apps) and checking privacy. After that, the next roadmap work is Phase 4 (supervised uninstall/recycling); do not start any writing feature until its safety model, keep-at-least-one-copy rules (where relevant), validation and recovery/rollback behaviour are designed and tested. Phase 3 is complete only for the implemented read-only inventory; no uninstall or removal workflow has been built or validated.

## Git and persistence

- Feature branch `freebuff/installed-software-inventory` is based on current `main` (`6f5b0ff`, PR #4 merge); `main` was not changed.
- Implementation commit `d16ad02` and test-only fix `5235142` were pushed and verified on `origin/freebuff/installed-software-inventory`; final documentation commit and CI result are recorded in the task handover.
- Local `artifacts/` is ignored by Git and holds the local cross-built publish; CI uploads the portable ZIP as an artefact.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, then run the Release build and portable tests (commands in README).
3. Check CI on the latest head and record the result; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
