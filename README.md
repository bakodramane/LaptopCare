# LaptopCare

A free, lightweight, offline-first Windows maintenance dashboard for ordinary laptop owners and standard (non-administrator) accounts.

LaptopCare answers three questions: what is consuming resources, what can I safely change, and what changed afterwards. In this first increment it measures fixed-drive capacity and physical memory, and opens built-in Windows tools for storage, apps, startup and the Recycle Bin. It never deletes files, changes settings or requests elevation.

> **Status: early development build (version 0.1.0).** Phases 0 and 1 are implemented. There is no installer and no signed release yet. See [docs/STATUS.md](docs/STATUS.md).

## What works now

- **Home**: real fixed-drive usage and physical memory (binary units, used = total − free/available, unknown values shown as unknown), Quick Scan with progress, cancellation, per-provider errors and retry, and direct primary actions.
- **Storage and cleanup**: opens Storage Sense, Storage Sense settings, Disk Cleanup (from the trusted Windows system folder) and the Recycle Bin, with offline manual steps and safety notes.
- **Apps, startup and memory**: opens Installed apps, Startup apps and Task Manager, shows a bounded available-memory trend while the page is open, and lists top processes by working set (clearly labelled as not additive).
- **Browsers**: offline guides for Edge, Chrome and Firefox, plus copy buttons for `edge://extensions`, `chrome://extensions` and `about:addons`.
- **Activity and settings**: redacted local activity history with outcomes such as “Opened Windows Settings” (never “cleanup verified”), clear-history, and an English/French language switch saved to the current user's local app data folder.

## Supported platform and prerequisites

- Run: Windows 11 x64 (Windows 10 1809+ is declared in the manifest but only Windows 11 x64 is targeted and supported initially).
- Build: .NET 10 SDK (10.0.100 or a later 10.0.x feature band; pinned in `global.json` with `rollForward: latestFeature`). The Windows desktop targeting packs are restored automatically on Linux when `EnableWindowsTargeting` is set in `Directory.Build.props`.
- Tests: xUnit (restored from NuGet). No other runtime dependencies; the app uses only .NET and Windows APIs.

## Build, run and test (PowerShell)

Run these from the repository root on Windows:

```powershell
dotnet --info
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
dotnet run --project src/LaptopCare.Desktop/LaptopCare.Desktop.csproj
dotnet publish src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/portable
Compress-Archive -Path artifacts/portable/* -DestinationPath artifacts/LaptopCare-win-x64-portable.zip -Force
```

On Linux, the same restore/build commands work with Windows targeting enabled automatically, but only the portable tests can run:

```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj --configuration Release --no-build
```

`dotnet test` on Windows runs both `tests/LaptopCare.UnitTests` (portable) and `tests/LaptopCare.WindowsTests` (Windows adapters and a WPF STA smoke test). The smoke tests use fake services and never open Settings or touch the host machine.

The portable publish produces `artifacts/portable/LaptopCare.exe` (unsigned, self-contained, win-x64). Extract the ZIP to any folder, including a path with spaces, and start `LaptopCare.exe`. No .NET runtime installation is needed.

## Safety boundaries

- Runs as `asInvoker`; never requests elevation, bypasses policy or changes ownership or permissions.
- Scans are read-only. Actions only hand off to fixed, allow-listed Windows destinations: four documented `ms-settings:` URIs, `cleanmgr.exe` and `Taskmgr.exe` from the Windows system directory, and `explorer.exe` with the fixed Recycle Bin shell argument. No user-supplied path, URI, executable or argument is accepted; no command interpreter is invoked.
- No global cleaning, forced uninstalls, RAM flushing, automatic process killing, page-file changes or deletion from Windows servicing directories.
- No network calls, accounts, telemetry, background service or launch at sign-in. Settings and history are stored as small JSON files under `%LOCALAPPDATA%\LaptopCare` with atomic writes and recovery from corrupt files.
- No invented health scores or savings. Opening a tool records that the handoff was attempted or accepted, not that cleanup happened.

## Standard-user limitations

- Actions that Windows protects behind UAC (for example `cleanmgr` “Clean up system files”) still prompt in Windows or are blocked by policy. LaptopCare reports the structured error category and shows manual steps.
- Reading some processes' memory may be denied by Windows; those processes are skipped without elevation.
- Managed or policy-restricted devices may block some Settings pages or tools. LaptopCare never tries to bypass that.

## Known gaps (next phases)

- Not yet implemented: scoped storage analysis and duplicate discovery (Phase 2), installed software inventory (Phase 3), supervised uninstall/recycling (Phase 4), leftovers and cache controls (Phase 5), refinement, installer and signing (Phase 6).
- The GUI has not been executed on Windows in this environment; only the cross-build, publish and portable tests ran. See [docs/STATUS.md](docs/STATUS.md) and [docs/MANUAL_CHECKS.md](docs/MANUAL_CHECKS.md).
- The portable ZIP is an unsigned development build produced by CI or locally; it is not a release.

## Repository layout

| Path | Purpose |
|---|---|
| `src/LaptopCare.Core` | Portable domain records, units, launch catalog/policy, outcome enums, memory trend, localisation resources |
| `src/LaptopCare.Application` | Use cases (`DashboardService`, `MaintenanceActionService`), interfaces, JSON settings and activity stores |
| `src/LaptopCare.Windows` | Windows adapters: drive/memory/process providers and the trusted platform launcher |
| `src/LaptopCare.Desktop` | WPF views, view models, resources and composition root |
| `tests/LaptopCare.UnitTests` | Portable tests with fakes and deterministic clocks |
| `tests/LaptopCare.WindowsTests` | Windows adapter tests and STA view smoke test |
| `docs` | Status, decisions, manual checks |
| `.github/workflows/ci.yml` | Linux portable job and Windows build, test, publish and artefact job |

## Documentation

- [docs/STATUS.md](docs/STATUS.md) — progress, validation results, limitations, next task
- [docs/DECISIONS.md](docs/DECISIONS.md) — architecture and safety decisions
- [docs/MANUAL_CHECKS.md](docs/MANUAL_CHECKS.md) — interactive Windows checks that need a desktop or VM
