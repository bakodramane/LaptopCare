# LaptopCare

A free, lightweight, offline-first Windows maintenance dashboard for ordinary laptop owners and standard (non-administrator) accounts.

LaptopCare answers three questions: what is consuming resources, what can I safely change, and what changed afterwards. It measures fixed-drive capacity and physical memory, opens built-in Windows tools for storage, apps, startup and the Recycle Bin, and analyses a chosen folder in read-only mode. It never deletes files, changes settings or requests elevation.

> **Status: early development build (version 0.1.0).** Phases 0 and 1 are implemented. The read-only increments of Phase 2 (folder storage analysis and explicit duplicate discovery), Phase 3 (installed software inventory) and the first two Phase 4 increments (supervised handoff to Windows Installed apps and read-only duplicate review with a proposed recycling plan) are implemented. There is no deletion, recycling, direct uninstall execution, installer or signed release yet. See [docs/STATUS.md](docs/STATUS.md).

## What works now

- **Home**: real fixed-drive usage and physical memory (binary units, used = total − free/available, unknown values shown as unknown), Quick Scan with progress, cancellation, per-provider errors and retry, and direct primary actions.
- **Storage and cleanup**: opens Storage Sense, Storage Sense settings, Disk Cleanup (from the trusted Windows system folder) and the Recycle Bin, with offline manual steps and safety notes.
- **Folder storage analysis (read-only)**: choose one folder on a local fixed drive, review the scope and exclusions, then start the scan explicitly. The scan streams off the UI thread with bounded concurrency, skips network/removable paths, protected system locations, junctions, symbolic links, other reparse points and offline/cloud placeholders, reports skipped items and reasons, isolates access errors, supports cancellation and exclusions, and shows sortable file results with size, extension and modification filters, folder totals (logical and allocated size separately, with unknown values labelled), and Show in Explorer. It never deletes files and never starts a drive-wide scan automatically.
- **Duplicate discovery (read-only, explicit)**: choose the same validated folder scope and press **Find duplicates**. The UI explains that finding duplicates reads file contents and may take time; nothing is hashed automatically. Distinct files are grouped by logical size; only files sharing a size are hashed with incremental SHA-256 using bounded buffers and concurrency; files with matching hashes are compared byte for byte before a group is confirmed. Hash collisions are separated by content, hard links (same volume and file ID) are not separate copies, empty files are labelled as empty, and files without a file identity are skipped and reported. Confirmed groups show member paths, sizes and comparison status, with skipped files, partial results and cancelled searches shown separately. Show in Explorer uses the existing validated adapter. No original is designated, nothing is preselected, and no delete or recycle action exists. Explanations avoid guaranteed savings claims.
- **Installed software inventory (read-only, explicit)**: on the Apps and memory page, press **List installed applications**. The UI explains that it reads the standard Windows uninstall registry entries for all users and the current user in 64-bit and 32-bit views, and that Store/MSIX apps without those entries, portable apps, drivers and updates can be missing. Missing versions, publishers, install dates and sizes are shown as **Unknown**; the registry size estimate is labelled as an estimate, not guaranteed reclaimable space. Entries without a display name, system components and update entries are skipped and reported; only identical duplicate entries visible in both registry views for the same scope are merged. Listing runs off the UI thread, supports cancellation, reports partial results for access failures, rejects overlapping work and ignores stale results. It never uninstalls or changes anything and writes no application names to activity history.
- **Duplicate recycling plan review (Phase 4, second increment, proposal only)**: after a complete duplicate search, review confirmed groups and explicitly mark individual copies as proposed recycling candidates in the duplicate table. Every copy starts unselected and LaptopCare never designates an original. The plan rejects any selection that would leave a group with no unselected copy, and explains why. The plan is labelled as a proposal: nothing has been recycled, deleted or changed. Text explains that identical content does not prove a copy is unnecessary and that logical file sizes are not guaranteed recoverable space. The plan stays in memory and is cleared when the folder, exclusions, scan or discovery results change; stale rows cannot attach selections to a new result. Proposals are available only for a complete result; partial, cancelled and inaccessible results are review-only and explain the policy. No recycle or delete action exists. No filesystem writes, selections, paths or hashes are written to Activity history or saved files.
- **Supervised uninstall handoff (Phase 4, first increment)**: the existing fixed action **Uninstall apps in Windows** opens Windows Settings (Installed apps) through `ms-settings:appsfeatures`; it is also available from Home. The UI explains before the action and in the inventory card that Windows owns the app list, selection, confirmation and uninstall process, that LaptopCare cannot verify that an uninstall completed or measure the space recovered, that an uninstall usually has no general undo, and that a registry inventory row may not match a specific Windows Settings entry by name or scope. Failure shows the structured outcome and error category with offline manual steps. Only the generic handoff outcome is added to Activity history. There are no per-row uninstall buttons, no uninstall command execution and no automatic action.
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

`dotnet test` on Windows runs both `tests/LaptopCare.UnitTests` (portable) and `tests/LaptopCare.WindowsTests` (Windows adapters, disposable filesystem fixtures, an in-memory uninstall-registry fixture and a WPF STA smoke test). The smoke tests use fake services and never open Settings or touch personal user files. The Windows filesystem fixtures create and remove their own temporary junctions, hard links, sparse files, Unicode names and long paths. The registry fixture is entirely in memory and never reads, creates or modifies real installed-application entries or personal registry keys.

The portable publish produces `artifacts/portable/LaptopCare.exe` (unsigned, self-contained, win-x64). Extract the ZIP to any folder, including a path with spaces, and start `LaptopCare.exe`. No .NET runtime installation is needed.

## Safety boundaries

- Runs as `asInvoker`; never requests elevation, bypasses policy or changes ownership or permissions.
- Scans are read-only. Actions only hand off to fixed, allow-listed Windows destinations: four documented `ms-settings:` URIs, `cleanmgr.exe` and `Taskmgr.exe` from the Windows system directory, and `explorer.exe` with the fixed Recycle Bin shell argument. No user-supplied path, URI, executable or argument is accepted; no command interpreter is invoked.
- Folder analysis rejects network/device paths, non-fixed drives, protected system locations, reparse points and offline/cloud placeholders. Root validation walks every path component with reparse/no-recall handles and verifies the resolved path, so selecting a child beneath a junction or mount point is rejected and an unstructured failure returns a clear rejection. Scan enumeration and metadata reads recheck opened handles, so a directory or file replaced by a link after discovery is skipped or rejected without following the target. Access errors are isolated and reported as skipped items. File identity (volume + file ID) prevents counting hard links twice where supported. Logical and allocated sizes are labelled separately; unknown allocated totals are shown as unknown, and file sizes are not described as guaranteed reclaimable space. Modification dates are information only.
- Show in Explorer validates a single discovered local file path with the same handle-based regular-file and resolved-path checks in a narrow Windows adapter and uses the Shell API (`ILCreateFromPathW` / `SHOpenFolderAndSelectItems`); it never interpolates the path into a shell command or command line. Scanned paths are not written to activity history.
- Duplicate recycling plan review is memory-only and read-only: it accepts only members of confirmed duplicate groups in the current result, rejects selections that would leave a group with no unselected copy, and rejects non-members or members without a file identity. Hard links, unknown identities, protected paths, excluded paths, reparse points and offline/cloud placeholders never enter confirmed groups and cannot be added through the plan. Partial, cancelled and inaccessible results cannot be edited. No recycle API, deletion, filesystem write, elevation or automatic action is called. Planned candidates, paths and hashes are not written to Activity history or saved files.
- Duplicate discovery opens file contents only through a validated read handle: every ancestor folder is checked with reparse/no-recall flags and resolved-path matching, the opened handle is checked for regular-file type, reparse/placeholder attributes, identity, size, last-write time and scope before reading, and the handle is shared for read only (write and delete sharing are denied) and rechecked after reading. Replacements, truncation, modification and access failures exclude the unstable file and report why. File contents and hashes stay in memory and are never written to logs or activity history.
- Installed software inventory reads only the standard uninstall registry keys with read-only access: all-users and current-user scopes in both 64-bit and 32-bit views. The registry boundary has no write or delete operation. It never runs an uninstaller, deletes files, requests elevation, uses the network or writes application names to activity history. Policy entries (no display name, system components, updates) and identical view aliases are skipped or merged as documented; missing metadata is shown as Unknown. Registry sizes are installer estimates in KB, not guaranteed free space.
- Uninstalling is handed off only through the existing fixed **OpenInstalledApps** action to `ms-settings:appsfeatures` using documented shell activation. LaptopCare never reads or executes registry `UninstallString` or `QuietUninstallString` values, MSI product commands, arbitrary executables, user-supplied launch targets or arguments, and invokes no command interpreter. Windows owns application selection, confirmation and uninstall execution. The handoff never verifies completion or measures recovered space. Activity history records only the structured action outcome and error category; it contains no app names, registry keys, inventory metadata, URI or command line.
- No global cleaning, forced uninstalls, RAM flushing, automatic process killing, page-file changes or deletion from Windows servicing directories.
- No network calls, accounts, telemetry, background service or launch at sign-in. Settings and history are stored as small JSON files under `%LOCALAPPDATA%\LaptopCare` with atomic writes and recovery from corrupt files.
- No invented health scores or savings. Opening a tool records that the handoff was attempted or accepted, not that cleanup happened.

## Standard-user limitations

- Actions that Windows protects behind UAC (for example `cleanmgr` “Clean up system files”) still prompt in Windows or are blocked by policy. LaptopCare reports the structured error category and shows manual steps.
- Reading some processes' memory may be denied by Windows; those processes are skipped without elevation.
- Installed software inventory only shows applications that register uninstall entries in the supported registry locations. Store/MSIX apps without those entries, portable apps, drivers and updates may be missing; Windows Settings may list more. Entries can be stale or lack a version, publisher, install date or size, and registry size estimates can be incomplete. Unreadable keys or entries are skipped and reported; restricted keys do not trigger elevation.
- Managed or policy-restricted devices may block some Settings pages or tools. LaptopCare never tries to bypass that.
- Windows may require elevation, restart the app or uninstaller, or show errors during an uninstall. LaptopCare only reports the structured Settings handoff result and shows offline manual steps; it cannot observe or verify what happens inside Windows afterwards and cannot measure recovered disk space.

## Known gaps (next phases)

- Not yet implemented: file recycling or cleanup that executes a duplicate plan (only read-only duplicate discovery and an in-memory proposed recycling plan exist), direct uninstall execution, supervised uninstall queues (remaining Phase 4 work), leftovers and cache controls (Phase 5), refinement, installer and signing (Phase 6). A future recycling writer requires fresh content and identity validation, path-replacement race handling, execution-time keep-one enforcement, partial-failure and cancellation policy, and recovery limits; these are documented in [docs/DECISIONS.md](docs/DECISIONS.md) and are not implemented by the read-only plan.
- Folder analysis, duplicate discovery, the duplicate recycling plan and installed software inventory are strictly read-only: no deletion, recycling, direct uninstall execution, registry change, automatic selection, original marking or maintenance queue exists. The first Phase 4 increment adds only a supervised handoff to Windows Installed apps; Windows performs any uninstall outside LaptopCare. Phase 2 is complete only for the implemented read-only analysis and duplicate-discovery behaviour, Phase 3 only for the read-only inventory, and Phase 4 only for the handoff and this read-only proposal plan.
- Interactive Windows GUI checks in [docs/MANUAL_CHECKS.md](docs/MANUAL_CHECKS.md) still need a Windows desktop/VM. CI runs automated Windows tests, including disposable filesystem fixtures and a WPF STA smoke test, but that is not a substitute for interactive GUI validation. A Linux cross-build is not evidence that the GUI runs.
- The portable ZIP is an unsigned development build produced by CI or locally; it is not a release.

## Repository layout

| Path | Purpose |
|---|---|
| `src/LaptopCare.Core` | Portable domain records, units, launch catalog/policy, folder scope/exclusion/filter rules, duplicate recycling plan rules, installed software models, Windows path normalisation, outcome enums, memory trend, localisation resources |
| `src/LaptopCare.Application` | Use cases (`DashboardService`, `MaintenanceActionService`, `FolderScopeService`, `StorageAnalysisService`, `DuplicateDiscoveryService`, `InstalledSoftwareService`), interfaces, JSON settings and activity stores |
| `src/LaptopCare.Windows` | Windows adapters: drive/memory/process providers, read-only folder filesystem adapter, read-only uninstall-registry reader, shell presenter and the trusted platform launcher |
| `src/LaptopCare.Desktop` | WPF views, view models, folder picker, resources and composition root |
| `tests/LaptopCare.UnitTests` | Portable tests with filesystem fakes and deterministic clocks |
| `tests/LaptopCare.WindowsTests` | Windows adapter and disposable filesystem fixture tests plus STA view smoke test |
| `docs` | Status, decisions, manual checks |
| `.github/workflows/ci.yml` | Linux portable job and Windows build, test, publish and artefact job |

## Documentation

- [docs/STATUS.md](docs/STATUS.md) — progress, validation results, limitations, next task
- [docs/DECISIONS.md](docs/DECISIONS.md) — architecture and safety decisions
- [docs/MANUAL_CHECKS.md](docs/MANUAL_CHECKS.md) — interactive Windows checks that need a desktop or VM
