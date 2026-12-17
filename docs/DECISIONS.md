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

## Network and privacy

- No network access, telemetry, accounts, ads, background service or auto-start. All resources are local; the only clipboard use is a user-initiated copy of a fixed browser internal address.
