# Status

**Last updated:** 2026-12-17
**Branch:** `freebuff/fix-storage-scope-validation` (base `main` @ `f2040c4`; PR #2 is merged)
**Current increment:** Phases 0 and 1 complete; PR #2 merged the first read-only increment of Phase 2 (folder storage analysis) at `f2040c4`. This branch fixes scope validation against ancestor junctions and filesystem changes during a scan. Duplicate hashing, byte comparison and the rest of Phase 2 are not implemented yet.

## Completed

### Phase 0 — buildable repository

- `LaptopCare.sln` with `src/LaptopCare.Core`, `src/LaptopCare.Application`, `src/LaptopCare.Windows`, `src/LaptopCare.Desktop`, `tests/LaptopCare.UnitTests`, `tests/LaptopCare.WindowsTests`.
- `global.json` (SDK 10.0.100, `rollForward: latestFeature`), `Directory.Build.props` (nullable, warnings as errors, deterministic builds, Linux `EnableWindowsTargeting`), `.editorconfig`, `.gitignore`.
- Windows CI in `.github/workflows/ci.yml`: read-only permissions; Linux portable job (restore, Release build, portable tests); Windows job (restore, Release build, portable + Windows tests, self-contained win-x64 publish, ZIP artefact upload). Signing and releases are not part of CI.
- README with prerequisites, build/run/test/publish commands, safety boundaries, limitations and gaps.

### Phase 1 — guided maintenance dashboard

- **Home**: fixed-drive capacity/free/used and physical memory (available/used = total − available) with binary units and unknown handling; last-refresh time; Quick Scan with progress, cancellation, per-provider errors, retry and summary; primary actions.
- **Storage and cleanup**: Storage Sense, Storage Sense schedule, Disk Cleanup (trusted system folder), Recycle Bin; offline manual steps and safety notes.
- **Apps, startup and memory**: Installed apps, Startup apps, Task Manager; bounded available-memory trend while the page is open; top processes by working set labelled as not additive.
- **Browsers**: Edge/Chrome/Firefox guides, profile/Ctrl+Shift+Delete instructions, copy buttons for internal extension addresses.
- **Activity and settings**: redacted bounded JSON history, clear history, English/French switch persisted locally, system-language detection with English fallback.
- **Launch safety**: fixed enum catalog, rejection of undefined actions/targets, trusted system-directory executable resolution, fixed Recycle Bin shell argument, no command interpreter, asInvoker manifest (now also `longPathAware`).
- **Localisation**: British English neutral resources and French satellite resources for all visible strings; key parity and catalogue coverage tested.
- **Persistence**: versioned JSON settings and activity under `%LOCALAPPDATA%\LaptopCare`, atomic writes, corrupt-file recovery.

### Phase 2, first increment — safe read-only folder storage analysis (PR #2, merged)

PR #2 was merged into `main` at `f2040c4`.

- **Scope workflow**: the Storage page keeps the Windows Cleanup action cards at the top and adds folder analysis below. The user explicitly chooses one folder on a local fixed drive, sees the selected scope and exclusions, and starts the scan only by pressing **Start scan**. Nothing scans automatically.
- **Scope rules**: reject empty/relative paths, UNC/network and device paths, non-fixed/removable drives, missing paths, files, protected system locations (`Windows`, `Program Files`, `Program Files (x86)`, `ProgramData`, per-drive system folders such as `$Recycle.Bin`, `System Volume Information`, `Recovery`, `Windows.old`), reparse-point roots and offline/cloud placeholder roots. The same protected/reparse/placeholder rules apply to descendants; skipped directories are not entered.
- **Safe streaming enumeration**: `StorageAnalysisService` uses a bounded pool of dedicated workers (default 4, clamped 2–8, split between directory enumeration and metadata reading) and a bounded file channel. Blocking filesystem work stays off the UI thread; progress snapshots are throttled to at most one per 150 ms.
- **Skipping and errors**: reparse points (junctions/symlinks and other reparse points) and offline/cloud placeholders are classified from cached attributes without opening or hydrating them. Permission and file-access failures are isolated per directory/file, other files continue, and skipped items and reasons are reported. Files disappearing or changing between enumeration and metadata reading are skipped with distinct reasons. Handles/enumerators are disposed; cancellation stops workers and releases resources.
- **Overlap and stale results**: the service rejects a second scan while one is running. The view model disables scope edits during a scan, clears old results on a new scan, cancels on window close, and ignores stale results/progress from an older generation.
- **Results and totals**: sortable DataGrid of files (name, folder, extension, logical size, allocated size, modified) with filters for minimum/maximum size (MiB), extensions and modification date range. Folder totals show files, folders, logical bytes and allocated bytes separately; allocated total is shown as Unknown when any included file's allocation is unknown. Files are identified by volume serial + file ID where supported and duplicate identities (hard links) are skipped and counted; files without identity are counted and reported. Totals are explained in the UI as unique files within the single scan and are not guaranteed reclaimable space. Modification time is information only. Filters do not change totals.
- **Exclusions**: names match anywhere in the scope; relative paths and absolute paths inside the root match that item/subtree. Invalid exclusions are rejected and shown before scanning.
- **Show in Explorer**: narrowly validated Windows adapter (`WindowsFolderPresenter`) rechecks local fixed-drive path, protection, existence, regular-file type and reparse/placeholder attributes, then uses `ILCreateFromPathW` / `SHOpenFolderAndSelectItems`. No shell command line or command interpreter is used. Scanned paths are not written to activity history or ordinary logs.
- **Read-only boundary**: no deletion, recycling, uninstall, registry change, automatic selection, maintenance queue or duplicate hashing/byte comparison. Duplicate hashing and byte comparison remain outstanding.
- **Tests**: portable tests use `FakeStorageFileSystem`; Windows tests use disposable fixtures for junctions (including a loop and cleanup), hard links, Unicode names, long paths, sparse files, file identity/change detection, protected-root rejection and shell-path validation. Placeholder classification is tested with attribute flags and fake entries only; no real user cloud files are accessed or hydrated. The WPF smoke test exercises the new Storage screen with fake services, starts a scan explicitly, filters results, calls Show in Explorer through a fake, switches language and checks column-heading localisation.

### Phase 2 scope safety fix (current branch)

**Root cause:** `WindowsStorageFileSystem.InspectRoot` checked attributes only on the final selected path. Selecting an ordinary child beneath `C:\Allowed\Alias` (where `Alias` was a junction) appeared to be a normal directory, so validation accepted it and enumeration followed the ancestor junction. Reparse checks on the directly selected junction did not cover that case.

**Fix implemented:**

- **Complete path traversal validation**: `InspectRoot` opens the drive root and every path component in turn with `CreateFileW`, `FILE_READ_ATTRIBUTES`, `FILE_FLAG_BACKUP_SEMANTICS`, `FILE_FLAG_OPEN_REPARSE_POINT` and `FILE_FLAG_OPEN_NO_RECALL`, checking handles with `GetFileInformationByHandle`. Any ancestor directory, symbolic link, volume mount point or other reparse point, offline placeholder or non-directory is rejected before the next component is opened. The protected-location, fixed-drive and placeholder rules are preserved.
- **Structured rejection**: the final resolved path from `GetFinalPathNameByHandleW` is compared with the expected path (with 8.3 short-name expansion through `GetLongPathNameW`, which does not resolve links). If safe validation cannot be established, the probe sets `IsTraversalVerified = false` and policy returns the new structured `FolderScopeRejectionReason.TraversalNotVerified` result with English and French text.
- **Race-resistant directory enumeration**: `Enumerate` opens the queued directory once, rechecks attributes and resolved path on that opened handle, then enumerates with `GetFileInformationByHandleEx` (`FileIdBothDirectoryInfo` / restart class) from the same handle. A directory replaced by a junction, placeholder or normal file after discovery is rejected instead of followed. The exception carries structured skip and root rejection reasons; the scanner skips a queued directory as `ReparsePoint` and marks a replaced root `Inaccessible`.
- **Race-resistant file metadata**: `ReadFileMetadata` opens the file handle with the reparse/no-recall flags, rechecks that it is a regular non-reparse, non-placeholder file whose resolved path matches the discovered path, and then reads size, allocation, timestamp and identity from that same handle. A file replaced by a junction or another type is skipped as `ChangedDuringScan`; its target is never read.
- **Consistent Show in Explorer validation**: `WindowsFolderPresenter` uses the same handle-based regular-file and resolved-path validation before calling the Shell API, and keeps the validated handle open during the handoff.
- **Regression tests**: disposable Windows fixtures cover a direct child beneath a junction, a nested ancestor junction, a queued directory replaced by a junction, a root replaced by a junction after validation, a file replaced by a junction and Show in Explorer through an ancestor junction. Fixture cleanup removes a reparse-point root or entry before recursion, so it never follows junctions. Portable tests cover the new policy reason and structured directory-rejection handling; existing normal, cancellation, inaccessible, Unicode and long-path tests remain.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 131, Failed: 0, Skipped: 0** |
| `dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --configuration Release -r win-x64 --self-contained true -o artifacts/portable` | Passed; `LaptopCare.exe` and `fr/LaptopCare.Core.resources.dll` present |

- The local cross-built publish was not launched on Windows; it is not GUI validation.

### Windows CI validation (actual)

- **Run 50169568213** on code commit `43ddc67` (branch push; branch has a temporary push trigger because this environment cannot open a PR): **success**.
  - **Linux job** `154713674569`: restore, Release build, 131 portable tests passed.
  - **Windows job** `154713675114`: all steps succeeded — restore, Release build, portable tests, Windows tests (including the new ancestor-junction and replacement-race fixtures), self-contained win-x64 publish, ZIP creation, artefact upload. Exact test counts are not read from authenticated CI logs; job/check status and artefact metadata were read from the public API.
  - **CI artefact:** `laptopcare-win-x64-portable`, 61,991,060 bytes, uploaded 2026-12-17 (download requires a GitHub login).
- **Earlier run 50168987421** on `4d0b3ec` failed only in two new fixture setup steps because the junction helper needs an existing empty directory; recreating the replacement directory before setting the reparse point fixed it (`43ddc67`). The scan logic was unchanged.
- **Documentation commit follows `43ddc67`**; CI is inspected on the final branch head and reported with the handover.
- **Push trigger note:** `.github/workflows/ci.yml` lists `freebuff/fix-storage-scope-validation` under `push.branches` so CI could be observed without a PR. Remove that branch entry once the maintainer opens the PR (the normal `pull_request` trigger is unchanged).

### Earlier Phase 2 increment CI history

- PR #2 merged `freebuff/phase2-storage-analysis` into `main` at `f2040c4`. Its final CI run `50156643549` on `3568825` succeeded: Linux job `154668202369`, Windows job `154668201913`, artefact `laptopcare-win-x64-portable` 61,988,133 bytes.
- Earlier run `50153764190` failed only in temporary-fixture cleanup after the junction test body passed; cleanup now removes reparse points first (`8eba767`). Run `50154822003` on `8eba767` succeeded.

### Earlier Phase 1 CI history

- PR #1 merged into `main` at `7275609`. Its final CI run on `96aaed1` was green: Linux job `154523011080`, Windows job `154523010447`, artifact `laptopcare-win-x64-portable`; earlier fixes are recorded in the PR history (`003acbf`, `28420de`).

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–27 remain **unrun** in this cloud environment; earlier outstanding Phase 0/1 Windows manual checks are preserved there and are still not claimed as done.
- In particular for folder analysis: no interactive folder picker, Explorer handoff, real OneDrive/cloud-provider placeholder hydration check, high-contrast/200% scaling/1366 × 768 layout, keyboard-only operation or French GUI walkthrough was performed. CI runs automated Windows fixture tests and a WPF STA fake-service smoke test, not an interactive desktop.
- Windows fixture tests cover the new traversal and replacement cases on disposable local filesystems, but not real cloud placeholders, volume mount points on a test volume or interactive timing on a slow network/cloud provider.
- No test opens real Windows Settings, Explorer, Disk Cleanup, Task Manager or personal cloud files. `WindowsFolderPresenter` is tested only with rejected/missing paths so CI does not open Explorer.
- The cross-built local publish was not launched on Windows. No interactive GUI validation is claimed from cross-compilation.

## Known limitations and assumptions

- Duplicate discovery is not implemented: size grouping, incremental SHA-256 hashing, byte-for-byte comparison, collision handling and keeping at least one copy belong to the next increment. All of Phase 2 is not complete.
- Folder analysis is read-only and single-scope. Overlapping scopes are prevented by scanning one selected root and skipping reparse points; hard-link double counting is avoided only when file identity is available. Files without identity are counted normally and reported.
- Path safety relies on Windows handle attributes, reparse/no-recall flags, resolved final-path matching and holding validated handles for the operation. Directory enumeration uses `GetFileInformationByHandleEx` from the opened handle. `Show in Explorer` still hands a path to the Shell API after validation; holding the handle reduces but cannot make the external Shell call atomic, so a same-name replacement between validation and Shell activation remains a residual manual-test concern. No user path component is trusted or passed to a shell command.
- Placeholder detection is tested with attribute flags/fakes and no real cloud files; real provider hydration behaviour still needs manual Windows validation. Checking ancestor components opens them with `FILE_FLAG_OPEN_REPARSE_POINT` and `FILE_FLAG_OPEN_NO_RECALL`, but cloud-provider-specific placeholder semantics are not verified interactively.
- Allocated totals are unknown if any included file lacks allocation data. Sparse/compressed allocation comes from `FILE_STANDARD_INFO`. Logical and allocated sizes are not presented as guaranteed reclaimable space.
- Change detection compares enumeration size/last-write hints with metadata from the opened handle; changes that preserve both may not be detected. Disappearing files are skipped where the failure is observed.
- Protected-location matching is a fixed list of system folders and per-drive markers; it is not a full ACL/policy model. Standard-user access denials are reported as skipped items.
- Skipped item details are capped at 200 stored entries (counts remain complete). Files/rows are held in memory for the selected scope; no scan history or saved reports exist.
- Exclusions are plain names/paths, not wildcard patterns. Filters apply only to displayed rows and are not persisted.
- Interactive GUI checks remain outstanding; the unsigned portable ZIP is a development artefact, not a signed release.
- PR creation for the fix branch was not possible from this environment (git push works, but no authenticated GitHub API/`gh` client is available). The compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/fix-storage-scope-validation?expand=1`.

## Next concrete task

Open the PR for `freebuff/fix-storage-scope-validation` once review is authorised, then implement the next read-only Phase 2 increment: duplicate candidate grouping by size, incremental SHA-256 hashing and byte-for-byte comparison, with fakes for collisions/cancellation and keeping at least one copy; never auto-select originals or add deletion. Keep the remaining Phase 2 and interactive Windows manual checks visible.

## Git and persistence

- Fix branch `freebuff/fix-storage-scope-validation` is based on merged `main` (`f2040c4`); `main` was not changed.
- Code commits: `4d0b3ec` (traversal and race hardening, regression tests) and `43ddc67` (fixture directory creation before junction creation); documentation commit follows.
- CI passed on run 50169568213 for `43ddc67`; the artefact `laptopcare-win-x64-portable` was uploaded for 14 days.
- Local `artifacts/` is ignored by Git and holds the local cross-built publish; it is not uploaded.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, and run the Release build and portable tests (commands in README).
3. Check whether CI has run on the latest head; record the result here. Run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
