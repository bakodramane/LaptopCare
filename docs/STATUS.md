# Status

**Last updated:** 2026-12-17
**Branch:** `freebuff/duplicate-discovery` (base `main` @ `83b19b1`; PR #2 and PR #3 are merged)
**Current increment:** Phases 0 and 1 are complete. PR #2 merged the first read-only Phase 2 increment (folder storage analysis) at `f2040c4`. PR #3 merged the folder scope safety fix at `83b19b1`. This branch implements explicit, read-only duplicate discovery on top of the validated folder scope.

## Completed

### Phase 0 — buildable repository

- Solution with `LaptopCare.Core`, `LaptopCare.Application`, `LaptopCare.Windows`, `LaptopCare.Desktop`, portable unit tests and Windows tests; SDK pin, warning-free Release build, Linux portable job and Windows build/test/package job in `.github/workflows/ci.yml`.
- README with prerequisites, commands, safety boundaries, limitations and gaps.

### Phase 1 — guided maintenance dashboard

- Home drives and physical memory measurements, Quick Scan, progress, cancellation, per-provider errors and primary actions.
- Storage and cleanup handoffs (Storage Sense, Disk Cleanup from the trusted system folder, Recycle Bin), offline steps and safety notes.
- Apps, startup and memory page with bounded memory trend and top processes (not additive).
- Browser guides, clipboard copy for fixed internal addresses, redacted activity history, English/French switch and corrupt-settings recovery.
- Fixed launch catalog, asInvoker manifest and trusted executable resolution; no command interpreter or arbitrary targets.

### Phase 2, first increment — folder storage analysis (PR #2, merged at `f2040c4`)

- Explicitly chosen local fixed-drive folder; scope and exclusions reviewed before an explicit **Start scan**; nothing scans automatically.
- Bounded streaming enumeration and metadata reads off the UI thread; protected locations, network/removable paths, reparse points and offline/cloud placeholders rejected or skipped without hydrating; structured access/change skips; cancellation and stale-result protection.
- File identity by volume + file ID with hard-link deduplication; logical and allocated sizes shown separately; unknown allocated totals labelled; size/extension/date filters; folder totals; Show in Explorer through the validated Shell adapter; no deletion or recycling.

### Phase 2 scope safety fix (PR #3, merged at `83b19b1`)

- Full path traversal validation opens the drive root and every component with reparse/no-recall flags and resolved-path matching, so selecting a child beneath a junction or a nested ancestor junction is rejected.
- Handle-based directory enumeration and file metadata reads revalidate type, attributes and resolved path on the opened handle; replacements after discovery are skipped or rejected without following targets.
- Show in Explorer uses the same validation and holds the validated handle during the Shell call.
- Regression fixtures cover ancestor junctions, nested junctions, queued-directory replacement, root replacement and file replacement; fixture cleanup never follows junctions.

### Phase 2, read-only duplicate discovery (current branch)

- **Explicit action**: the Storage page has a **Find duplicates** button beside the folder scope controls. Text explains that finding duplicates reads file contents and may take time and never starts automatically. The action revalidates the selected scope, then runs a fresh scan with the same exclusions and protected/reparse/placeholder restrictions before any content is read. Starting a normal scan clears stale duplicate results; changing exclusions or folder clears the duplicate result.
- **Staged pipeline** (`DuplicateDiscoveryService`):
  - distinct files are grouped by logical size;
  - only files that share a size with another file are hashed, using incremental SHA-256 with a 64 KiB buffer and bounded concurrency (clamped 2–8, default 4);
  - matching-hash candidates are compared byte for byte with two pooled bounded buffers before a group is confirmed;
  - same-size hash buckets are partitioned into content-equivalence classes by comparing each candidate against every existing class representative, so a forced collision with both equal and unequal content keeps every valid equal subgroup;
  - hard links (same volume and file ID) are not separate copies; files without an identity are skipped as `IdentityUnknown` and reported, and make the outcome `Partial`;
  - empty files sharing size are hashed as empty content, compared as zero bytes and reported as `ConfirmedEmpty`.
- **Safe content reads**: `WindowsStorageFileSystem.OpenContent` checks the normalized local scope, protected locations and fixed drive, walks every ancestor folder with reparse/no-recall handles and resolved-path matching, then opens the file with read/read-attributes/synchronize access, reparse/no-recall/sequential-scan flags and read-only sharing (write and delete sharing denied). On that same opened handle it rechecks regular-file type, reparse/offline attributes, resolved path, volume + file ID identity, size and last-write time against the scanned file. `VerifyUnchanged` rechecks the same handle after hashing/comparison. Replacement, truncation, modification, sharing conflict, reparse point, placeholder or access failure excludes the file with a structured skip reason; no target bytes are read and handles/streams/buffers are disposed.
- **Isolation, cancellation and overlap**: content failures are isolated per file; cancellation returns `Cancelled` with any groups completed so far and releases all streams; duplicate search and folder scan share one exclusive operation gate so they cannot overlap; view-model generations ignore stale progress/results and cancel on dispose. Hostile/incorrect scoping is rechecked in the service and in the adapter.
- **Read-only results**: confirmed groups show member paths, logical size and comparison status (identical content confirmed by byte comparison, or empty files). Summary distinguishes scanned files, size candidates, hashed files, confirmed groups/members and unmatched hashed candidates; skipped files show paths and reasons; partial and cancelled outcomes are distinct. The UI explains that equal content does not prove a copy is unnecessary, that hard links and sparse/compressed allocation affect reclaimable space, and shows no guaranteed savings. No original is designated, nothing is preselected, and there are no delete/recycle/queue controls. Show in Explorer uses the existing validated adapter. File contents, hashes and scanned paths are not written to activity history or ordinary logs.
- **Localisation**: all new duplicate-discovery labels, statuses, explanations, skip reasons and column headers exist in British English and French; key parity and enum coverage are tested.
- **Tests added**:
  - portable: size grouping and hashing only shared sizes, collision buckets with equal and unequal subgroups, empty files, unavailable identity, hard-link aliases, read failures/change isolation, change during hashing/comparison, cancellation during hashing and comparison, bounded concurrency/content streams, overlap rejection and later run, exclusions/protected locations, rejected/cancelled scan outcomes, localisation coverage;
  - Windows disposable fixtures: end-to-end duplicate discovery with identical, empty, same-size different and hard-link files; content reader identity/scope/type checks; ancestor junction rejection; file replacement and directory-junction replacement; writer sharing conflict; file replaced before content read skipped as `ChangedDuringScan`;
  - WPF smoke test: no hashing before the explicit action, confirmed duplicate rows/groups, Show in Explorer through the fake adapter, no activity records, and English/French duplicate headings/statuses/column headers.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 145, Failed: 0, Skipped: 0** |
| `dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --configuration Release -r win-x64 --self-contained true -o artifacts/portable` | Passed; `LaptopCare.exe` and `fr/LaptopCare.Core.resources.dll` present |

- Windows tests and the WPF STA smoke test cannot run on Linux; they run in Windows CI. The local cross-built publish was not launched on Windows and is not GUI validation.

### Windows CI validation

- **Run 50192366202** on code head `f0e54c9` (branch push): **success**.
  - **Linux job** `154792702558`: restore, Release build and 145 portable tests passed.
  - **Windows job** `154792702053`: restore, Release build, 145 portable tests, Windows adapter/fixture tests and the WPF STA smoke test passed; self-contained win-x64 publish, ZIP creation and artefact upload succeeded.
  - **CI artefact:** `laptopcare-win-x64-portable` (`laptopcare-win-x64-portable.zip`, 62,020,778 bytes, artefact id `17180720845`). Exact Windows test counts are not read from authenticated CI logs; job/check status and artefact metadata were read from the public API.
- **Earlier failed runs on this branch:** run `50191521153` on `8f93ce5` failed only a smoke-test assertion that expected the old scan selection to stay selected after duplicate search; selection is intentionally cleared. Run `50191848569` on `d967e47` failed only because the smoke test found the first visual DataGrid, which is now the earlier duplicate-results grid; it now selects the named `ResultsGrid`. No product code changed for either smoke-test fix except the assertion target.
- The final documentation commit on this branch changes only `docs/STATUS.md`; its CI run is checked on the final branch head and reported in the handover. The push trigger includes `freebuff/duplicate-discovery` temporarily so CI can run without a PR; remove that branch entry once the PR is merged.
- Historical: PR #2 final run on `3568825` succeeded; scope-safety fix final run `50171369398` on `6330c45` succeeded (Linux job `154719997035`, Windows job `154719996397`, artefact `laptopcare-win-x64-portable`); PR #3 merged at `83b19b1`.

## Not verified (needs interactive Windows checks)

- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) items 1–33 remain **unrun** in this cloud environment; outstanding earlier Phase 0/1 checks and items 26–27 from the scope fix are preserved there and still not claimed as done.
- New duplicate-discovery manual checks cover the explicit action and explanation, confirmed groups with no original/delete controls, hard links and empty files, junction/placeholder safety during content reads, read failures and cancellation, Show in Explorer/privacy and French/keyboard/high-contrast/200% scaling. None has been run interactively.
- Windows automated fixtures use disposable local files only; real OneDrive/cloud-provider placeholder hydration, volume mount points on a test volume and interactive Explorer handoff remain unverified. `WindowsFolderPresenter` tests still use rejected/missing paths so CI does not open Explorer.
- No test accesses personal files or real cloud placeholders. Content-change detection Windows fixtures cover replacement before open and sharing conflict while open; in-process synthetic changes during hash/compare are covered by portable fakes.

## Known limitations and assumptions

- Duplicate discovery is read-only. There is no original designation, automatic selection, deletion, recycling or queue, and all of Phase 2 beyond read-only analysis/discovery is not implemented.
- Content reads deny write and delete sharing while a handle is open. An already-open handle with write access makes the content open fail with a sharing/access error and the file is skipped as `FileAccessFailed` rather than read. Changes that avoid share-mode checks or preserve identity, size and last-write time may not be detected; the handle is rechecked after reading.
- The ancestor walk and content-handle validation are sequential; the opened handle's identity, resolved path and metadata recheck is the authoritative guard against a swap between them. Opening a directory on a volume mount point, irregular reparse targets and provider-specific cloud semantics still need manual Windows validation.
- Files without a file identity are skipped from duplicate hashing (they cannot be distinguished from hard links) and make the result partial. Files with the same content but different identity are reported only after full byte comparison; hash-only matches are never reported.
- Equal content does not prove a copy is unnecessary; hard links, sparse/compressed allocation and other references affect reclaimable space. No guaranteed savings are shown.
- Skipped list details are capped at 200 entries (counts remain complete). Results are held in memory for the current scope; no report or history is saved. Context menus/column sorting for duplicate rows are not added; groups and rows are ordered by size and path deterministically.
- The UI remains English/French only; interactive GUI and accessibility checks are outstanding. The portable ZIP is an unsigned development artefact, not a signed release.
- PR creation may not be possible from this environment (git push works, but no authenticated GitHub API/`gh` client was available previously); if so, the compare URL is `https://github.com/bakodramane/LaptopCare/compare/main...freebuff/duplicate-discovery?expand=1`.

## Next concrete task

Open/review the duplicate-discovery PR and run the outstanding interactive Windows manual checks on a disposable VM. After that, the next roadmap work is Phase 3 (read-only installed software inventory), not deletion or recycling; no writing feature should start until its safety model is designed and tested.

## Git and persistence

- Feature branch `freebuff/duplicate-discovery` is based on current `main` (`83b19b1`, PR #3 merge); `main` was not changed.
- Local `artifacts/` is ignored by Git and holds the local cross-built publish; CI uploads the portable ZIP as an artefact.
- Commit SHA, push verification, PR status and CI run IDs are recorded in the task handover.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout and branch, then run the Release build and portable tests (commands in README).
3. Check CI on the latest head and record the result; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
