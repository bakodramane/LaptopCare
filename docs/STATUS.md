# Status

**Last updated:** 2026-12-17
**Branch:** `freebuff/5d37a382ae4d305f88c95f35` (base `main` @ `221c4c3`)
**Current increment:** Phases 0 and 1 complete in code (version 0.1.0, unsigned development build).

## Completed

### Phase 0 — buildable repository

- `LaptopCare.sln` with `src/LaptopCare.Core`, `src/LaptopCare.Application`, `src/LaptopCare.Windows`, `src/LaptopCare.Desktop`, `tests/LaptopCare.UnitTests`, `tests/LaptopCare.WindowsTests`.
- `global.json` (SDK 10.0.100, `rollForward: latestFeature`), `Directory.Build.props` (nullable, warnings as errors, deterministic builds, Linux `EnableWindowsTargeting`), `.editorconfig`, `.gitignore` (bin/obj/artifacts excluded).
- Windows CI in `.github/workflows/ci.yml`: read-only permissions; Linux portable job (restore, Release build, portable tests); Windows job (restore, Release build, portable + Windows tests, self-contained win-x64 publish, ZIP artefact upload). Signing and releases are not part of CI.
- README with prerequisites, build/run/test/publish commands, safety boundaries, limitations and gaps.

### Phase 1 — guided maintenance dashboard

- **Home**: real fixed-drive capacity/free/used and physical memory (available/used = total − available) with binary units and unknown handling; last-refresh time; Quick Scan with progress, cancellation, per-provider errors, retry and summary; all seven primary actions with short explanations and result banners.
- **Storage and cleanup**: Storage Sense, Storage Sense schedule, Disk Cleanup (trusted system folder), Recycle Bin; offline manual steps and safety notes (rollback, Downloads, cloud files, never delete servicing folders directly).
- **Apps, startup and memory**: Installed apps, Startup apps, Task Manager; bounded available-memory trend sampled every 2 s only while the page is open; top processes by working set labelled as not additive; guidance text.
- **Browsers**: Edge/Chrome/Firefox guides, profile/Ctrl+Shift+Delete instructions, cookie/sync warnings, copy buttons for `edge://extensions`, `chrome://extensions`, `about:addons` with clipboard failure handling.
- **Activity and settings**: redacted bounded JSON history with distinct outcomes (opened settings/tool/folder, failed, unavailable, blocked), clear history, English/French switch persisted locally, system-language detection with English fallback.
- **Launch safety**: fixed enum catalog, rejection of undefined actions/targets before any process call, trusted system-directory executable resolution, fixed Recycle Bin shell argument, no command interpreter, structured error categories mapped from Win32 codes, asInvoker manifest.
- **Localisation**: British English neutral resources and French satellite resources for all visible strings; key parity and catalogue coverage tested.
- **Persistence**: versioned JSON settings and activity under `%LOCALAPPDATA%\LaptopCare`, atomic writes, corrupt-file recovery.

## Validation actually run (Linux, .NET SDK 10.0.405)

| Command | Result |
|---|---|
| `dotnet restore` | Passed (all 6 projects, Windows targeting packs restored on Linux) |
| `dotnet build --configuration Release --no-restore` | Passed: 0 warnings, 0 errors (Core, Application, Windows, Desktop with WPF XAML, UnitTests, WindowsTests) |
| `dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build` | **Passed: 79, Failed: 0, Skipped: 0** |
| `dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj --configuration Release -r win-x64 --self-contained true -o artifacts/portable` | Passed: RID-specific build output; `LaptopCare.exe` and `fr/LaptopCare.Core.resources.dll` present |
| ZIP creation (`zip -qr LaptopCare-win-x64-portable.zip portable`) | Created locally in `artifacts/` (ignored by Git) |

### Windows CI validation (actual)

- **Run:** https://github.com/bakodramane/LaptopCare/actions/runs/50114579917 (head `003acbf`, PR #1) — **success**.
- **Linux job** (`Portable build and tests (Linux)`): https://github.com/bakodramane/LaptopCare/actions/runs/50114579917/job/154520221739 — restore, Release build, 79 portable tests passed.
- **Windows job** (`Windows build, tests and portable package`): https://github.com/bakodramane/LaptopCare/actions/runs/50114579917/job/154520220832 — restore, Release build, portable tests passed, `LaptopCare.WindowsTests` passed (WPF STA smoke test, trusted target and launcher checks, memory and drive providers), self-contained win-x64 publish succeeded with `LaptopCare.exe` and the French satellite resources, ZIP created and uploaded.
- **CI artifact:** `laptopcare-win-x64-portable` (61,929,910 bytes, 14-day retention) from run 50114579917; download requires a GitHub login. The earlier local ZIP in `artifacts/` is an older cross-build.

### CI failures fixed on PR #1

- **WPF smoke test crashed in the test host** (run 50104704348): `Application.ResourceAssembly` cannot be changed after WPF has set it (`InvalidOperationException`). The generated `App.InitializeComponent` already uses the explicit `/LaptopCare;component/app.xaml` pack URI, so the assignment was removed. The test was not skipped or weakened.
- **Windows publish used `--no-build` after a RID-less build**, so the win-x64 build outputs were missing. Publish now runs with its own win-x64 restore/build, and the ZIP step checks `LaptopCare.exe` and `fr/LaptopCare.Core.resources.dll` before compressing.
- CI now writes TRX files and reports failed test details as check-run annotations on failure so failures are inspectable without log access.

## Not verified (needs interactive Windows checks)

- `tests/LaptopCare.WindowsTests` passed on Windows CI, but the cross-built local publish was **not run interactively** on Windows.
- Interactive checks in [MANUAL_CHECKS.md](MANUAL_CHECKS.md): standard-account run, Settings/Disk Cleanup/Recycle Bin/Task Manager handoffs, clipboard, high contrast, 200% scaling, 1366 × 768 layout, French system locale, extracted ZIP with spaces on a clean Windows x64 machine without .NET.
- No test opens real Settings or modifies the test machine; all launch tests use `FakePlatformLauncher`. The smoke test only opens and closes the WPF window with fake services.
- CI emits two warnings that `actions/checkout@v4` and `actions/setup-dotnet@v4` run on Node.js 24; they do not fail the jobs.

## Known limitations and assumptions

- Unsigned development build only; no installer, no update mechanism, no release.
- Only fixed drives are measured; network/removable drives are intentionally ignored. Memory pressure/commit is not shown.
- The memory trend is in-memory only and resets when the page is hidden or the app restarts.
- The top-process list is computed on demand (button), not polled continuously.
- Portable-mode storage and user-configurable history size are not implemented (Phase 6).
- Disk Cleanup may require UAC in Windows itself for “Clean up system files”; LaptopCare reports the outcome and shows manual steps.
- No automated test of the WPF layout/accessibility (only construction, resource lookup, navigation and language switch in the STA smoke test).
- `System.Text.Json` camelCase + string enums define the persisted format; a schema change needs a version bump and migration.
- Display name lives in `ProductInfo.DisplayName` and resources; executable name is set in `LaptopCare.Desktop.csproj`.

## Next concrete task (Phase 2, read-only)

Start Phase 2 with read-only storage analysis: add a scoped folder picker for local fixed drives, streamed enumeration that skips protected roots, reparse points/junctions and offline cloud placeholders without hydrating them, size/extension/age filters, sortable results, folder totals, exclusions and Show in Explorer, with cancellation, bounded I/O and skipped-item reporting. Keep duplicate discovery read-only: identify by volume + file ID, group by size, incremental SHA-256, byte-for-byte compare, keep at least one copy, never auto-select originals. Do not start deletion or uninstall work before Phase 2 tests pass. Update this file and add tests before moving on.

## Git and persistence

- Feature branch `freebuff/5d37a382ae4d305f88c95f35` is pushed to `origin`; `main` was not changed and nothing was merged.
- Pull request: https://github.com/bakodramane/LaptopCare/pull/1 (base `main`), created by the maintainer.
- CI passed on run 50114579917 for commit `003acbf`; the CI artifact `laptopcare-win-x64-portable` was uploaded for 14 days.
- The local `artifacts/` folder is ignored by Git and holds an older cross-built portable folder and ZIP; they were not uploaded.

## How to resume

1. Read this file, `docs/DECISIONS.md` and `README.md`.
2. Verify the checkout, branch and that the Phase 1 tests still pass (commands in README).
3. Check whether Windows CI has run and record the result here; run `docs/MANUAL_CHECKS.md` on a Windows VM when available.
4. Continue with the next concrete task above; keep `docs/STATUS.md` current after each milestone.
