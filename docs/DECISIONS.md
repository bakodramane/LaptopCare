# Decisions

## Architecture

- **Solution layout**: Core (`net10.0`) → Application (`net10.0`) → Windows (`net10.0-windows`) → Desktop (WPF, `net10.0-windows`). Core has no UI, persistence or Windows references. Application defines interfaces and portable JSON stores. Windows implements the platform interfaces. Desktop wires everything manually (no dependency injection framework).
- **Framework**: .NET 10 LTS, WPF, MVVM with plain `INotifyPropertyChanged` view models, nullable reference types, `TreatWarningsAsErrors`, file-scoped namespaces and British English documentation. `global.json` pins SDK `10.0.100` with `rollForward: latestFeature`.
- **No new runtime dependencies**: only the .NET base class library. Test projects use xUnit, `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`.
- **Linux build support**: `Directory.Build.props` sets `EnableWindowsTargeting=true` when `OS` is not `Windows_NT`, so restore/build/publish of Windows targets work on Linux. Only the portable tests run there; a cross-build is not evidence that the GUI runs.

## Display name

`ProductInfo.DisplayName` in `src/LaptopCare.Core/Branding/ProductInfo.cs` is the single display-name constant used by window title and app title resources. The executable is named `LaptopCare.exe` (`AssemblyName` in `LaptopCare.Desktop.csproj`); rename it there as well.

## Measurements

- Binary units: 1 KiB = 1024 bytes; units are B, KiB, MiB, GiB, TiB, PiB, with invariant number formatting (`0.#`).
- Used drive capacity = total − free; used physical memory = total − available (`GlobalMemoryStatusEx`). Values are clamped to `[0, total]` when providers report inconsistent data. Totals ≤ 0 or missing values become `null` (unknown), never zero.
- Unknown, unavailable, failed and cancelled provider results are separate states (`ProviderState`), not empty strings or zeros.
- Fixed drives only (`DriveType.Fixed`); removable and network drives are not listed. A drive whose capacity cannot be read stays listed with unknown capacity.
- Process working sets are shown individually, never summed. The UI states they are not additive and skips unreadable processes.

## Launch safety

- The only action identifiers are `MaintenanceActionId`; the only destinations are `LaunchTarget`. `ActionCatalog` is the single fixed mapping, and `LaunchPolicy` rejects undefined enum values and targets not in the catalog before any process call.
- Fixed mapping:
  - `ReviewTemporaryFiles` → `ms-settings:storagesense`
  - `ScheduleCleanup` → `ms-settings:storagepolicies`
  - `OpenInstalledApps` → `ms-settings:appsfeatures`
  - `OpenStartupApps` → `ms-settings:startupapps`
  - `ReviewObsoleteWindowsUpdates` → `<SystemDirectory>\cleanmgr.exe` (checked with `File.Exists`)
  - `OpenTaskManager` → `<SystemDirectory>\Taskmgr.exe`
  - `ReviewDeletedItems` → `<Windows>\explorer.exe` with the constant argument `shell:RecycleBinFolder`
- Settings pages use `UseShellExecute = true` with the URI as `FileName`. No user, settings, file-system or metadata text reaches `Process.Start`; no `cmd.exe`/PowerShell is invoked. `UseShellExecute` gives documented shell activation and respects organisational policy.
- `Win32Exception` codes are mapped to structured categories: 1223 (cancelled) → `Cancelled`, 5/740 (access denied/UAC) → `AccessDenied`, 2/3 (not found) → `NotFound`, otherwise `LaunchFailed`. Executable presence is not treated as policy permission.
- Offline manual steps are always available and shown when a launch fails, is unavailable or is blocked.

## Activity and outcomes

- Outcomes: `OpenedSettings`, `OpenedTool`, `OpenedFolder`, `Failed`, `Unavailable`, `Blocked`. “Opened” records a Windows handoff attempt/accepted by Windows; it never claims cleanup happened or was verified. There is no “verified” cleanup outcome in this increment because no cleanup operation is performed.
- Activity records store only `Id`, `TimestampUtc`, `Action`, `Outcome`, `ErrorCategory`. No paths, URIs, process names or command lines are written. The log is bounded to 200 entries, dropping the oldest.
- A failed history write does not turn a successful handoff into a failure (`HistorySaved` is reported in the result).

## Persistence

- `%LOCALAPPDATA%\LaptopCare\settings.json` (schema version 1, normalized language preference `auto`/`en-GB`/`fr`) and `activity.json` (schema version 1).
- Writes go to a temporary file in the same folder and are moved over the target. Corrupt, unreadable or wrong-schema files fall back to defaults/empty; saving over a corrupt settings file leaves a `.corrupt` copy. There is no portable-mode storage yet.

## Localisation

- Neutral resources are British English (`NeutralResourcesLanguage("en-GB")`); French is a satellite resource (`Strings.fr.resx`). Keys must match in both files (tested).
- `LocalizationService` resolves `auto` from the system UI language (French → `fr`, anything else → `en-GB`). View models expose the current `StringsCatalog` as `T` and raise property changes on language switch without restarting.
- French uses informal but neutral wording; keyboard shortcuts in French text (Ctrl+Maj+Suppr, Ctrl+Maj+Échap).

## Accessibility and layout

- Standard WPF controls and system brushes (`SystemColors.*`) are used for backgrounds, text and highlights so high-contrast themes apply; risk and errors are communicated by text, not colour. Buttons have visible text labels, navigation is a keyboard-operable `ListBox`, content is in a vertical `ScrollViewer`, and the minimum window size is 900 × 560 with content designed to fit 1366 × 768, including at 200% scaling.
- The memory trend samples with a 2-second `DispatcherTimer` only while the Apps and memory page is selected; it stops and cancels on page change and on window close. The service also rejects overlapping scans.

## Folder storage analysis (Phase 2, first increment)

- **Scope policy**: one explicitly chosen folder on a local fixed drive (`X:\...`). UNC/network paths and device paths (`\\?\`, `\\.\`) are rejected before filesystem probing. The Windows adapter also checks the drive type (`DriveType.Fixed`) and rejects protected system locations (Windows, Program Files, Program Files (x86), ProgramData and per-drive system folders such as `$Recycle.Bin`, `System Volume Information`, `Recovery`, `Windows.old`). Validation opens the drive root and every path component in turn with `FILE_FLAG_OPEN_REPARSE_POINT` and `FILE_FLAG_OPEN_NO_RECALL`; any reparse point, mount point, symbolic link, offline/cloud placeholder or non-directory component is rejected before the next component is opened. The resolved final path from the opened handle must match the expected path (with 8.3 short-name expansion via `GetLongPathNameW`, which does not resolve links). If safe validation cannot be established, policy returns the structured `TraversalNotVerified` rejection. Descendants follow the same protected/reparse/placeholder rules; skipped directories are not descended.
- **Handle-based scan safety**: `Enumerate` opens a queued directory once with `FILE_LIST_DIRECTORY` and reparse/no-recall flags, rechecks attributes and resolved path on that handle, then enumerates with `GetFileInformationByHandleEx` (`FileIdBothDirectoryInfo` / restart) from the same handle. A directory replaced after discovery by a junction, placeholder or file is rejected as a structured `StorageDirectoryRejectedException`; a queued directory is skipped as `ReparsePoint`, while a replaced root makes the scan `Inaccessible`. `ReadFileMetadata` opens the file handle with reparse/no-recall flags, rechecks regular-file type, attributes and resolved path, and reads metadata and identity from that same handle; replacement or type change is skipped as `ChangedDuringScan` without reading the target.
- **Portable Windows paths**: Core uses its own Windows drive-path normaliser instead of `System.IO.Path`, so the same policy runs in Linux portable tests. The application manifest declares `longPathAware`, and the Windows adapter converts paths to `\\?\` form for Win32 enumeration and metadata calls.
- **Safe enumeration**: `WindowsStorageFileSystem` enumerates from a validated directory handle using `GetFileInformationByHandleEx` (`FileIdBothDirectoryInfo`), so reparse points and offline/cloud placeholders are classified without opening or hydrating them, and a replacement cannot redirect enumeration. File identity comes from `FILE_ID_INFO` (volume serial + 128-bit file ID), with a `BY_HANDLE_FILE_INFORMATION` fallback, and allocated size comes from `FILE_STANDARD_INFO`. Entry handles are disposed by the iterator and cancellation is checked between entries.
- **Bounded work**: the scanner uses a bounded pool of dedicated worker threads (default 4, clamped to 2–8, split between directory enumeration and metadata reading) and a bounded file channel. Blocking filesystem calls stay off the UI thread. Progress is throttled to at most one update per 150 ms and posted to the UI thread as a snapshot.
- **Cancellation and overlap**: the service rejects a second scan with `StorageScanInProgressException`. Cancellation stops workers and returns a `Cancelled` result with the files found so far. The view model cancels on window close, ignores results from older generations, and clears old results when a new scan starts.
- **Outcomes and skips**: `Complete`, `Partial`, `Cancelled` and `Inaccessible` are distinct. `Partial` means the traversal finished with read/access/change/unknown errors; policy skips (exclusions, protected locations, reparse points, placeholders) and hard-link duplicates are reported but do not make the result partial. `Inaccessible` means the selected root failed scope validation or could not be enumerated. Skipped counts are complete; the stored skipped-item list is capped at 200 entries with a truncation flag.
- **Totals**: logical bytes are file lengths; allocated bytes are filesystem allocation and may be unknown. The allocated total is shown as unknown when any included file has unknown allocated size. Files are counted once per volume + file ID within a scan; later entries with the same identity are skipped as duplicate identities. Hard links are therefore counted once where identity is available; if identity is unavailable that file is counted normally and reported in the identity-unknown count. There is one selected scope per scan and reparse points are skipped, so overlapping scopes cannot double-count in this increment. Filters only change the displayed rows and never change folder totals. Totals are described as file sizes, not guaranteed reclaimable space; modification time is shown as information only.
- **Exclusions**: bare names match files or folders anywhere in the scope; relative paths (containing a separator) and absolute local paths inside the root match that item and its descendants. Invalid exclusions (outside the root, UNC/device, `..` escape, invalid characters) are rejected before scanning and shown in the UI.
- **Show in Explorer**: `WindowsFolderPresenter` revalidates a single path with the same handle-based regular-file, reparse/placeholder and resolved-path checks as scans (normalised local drive path, fixed drive, not protected), keeps the validated handle open during the Shell call and uses Shell APIs. It does not build a command line, does not invoke a command interpreter, and does not write the path to activity history. The Shell call itself is external, so same-name replacement between validation and Shell activation is a residual manual-check concern rather than an atomic guarantee.
- **Read-only boundary**: no deletion, recycling, uninstall, registry change, automatic selection or maintenance queue is added. Duplicate discovery (size grouping, incremental SHA-256 hashing, byte comparison, keeping at least one copy) is deliberately left for the next increment.
- **Validation limits**: portable tests use `FakeStorageFileSystem`; Windows CI fixture tests use disposable temporary files for junctions (including child/nested ancestor junction rejection and replacement races), hard links, Unicode, long paths and sparse files, and test placeholder attribute classification without touching real user cloud files. Fixture cleanup removes reparse points before recursion so it never follows junctions. Interactive GUI, real cloud-provider and Shell handoff checks remain manual (see `docs/MANUAL_CHECKS.md`).

## Network and privacy

- No network access, telemetry, accounts, ads, background service or auto-start. All resources are local; the only clipboard use is a user-initiated copy of a fixed browser internal address. Folder analysis performs only local fixed-drive I/O; scanned paths stay out of ordinary activity logs.
