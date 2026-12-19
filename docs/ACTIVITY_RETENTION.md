# Activity history retention (Phase 6)

LaptopCare stores a small, redacted local activity history in `%LOCALAPPDATA%\LaptopCare\activity.json`. The **Activity and settings** page now exposes an explicit **History retention** preference. It changes only LaptopCare's own local history file and settings file. It adds no background service, scheduled task, telemetry or maintenance-target write.

## Options and default

| Preference | Behaviour |
|---|---|
| Keep up to 200 records (default) | No age limit. Keeps the existing newest-200 record-count bound. |
| 7 days | Keeps records whose UTC timestamp is on or after `nowUtc - 7 days`, up to the 200-record bound. |
| 30 days | Keeps records whose UTC timestamp is on or after `nowUtc - 30 days`, up to the 200-record bound. |
| 90 days | Keeps records whose UTC timestamp is on or after `nowUtc - 90 days`, up to the 200-record bound. |

The default preserves the previous behaviour exactly. Older settings files without `activityRetentionDays` load with this default and keep their saved language. Invalid values (including zero, negative numbers, unsupported day counts or non-numeric data) fall back safely to the default; a non-numeric value makes the settings file unreadable and follows the existing corrupt-settings fallback.

## Pruning rules

- **UTC clock:** every cutoff uses the injected `IClock.UtcNow` converted to UTC. The 200-record bound is unchanged.
- **Cutoff boundary:** `cutoffUtc = nowUtc - selectedDays`. A record with `TimestampUtc >= cutoffUtc` is kept. A record strictly older than `cutoffUtc` is removed. A record exactly on the cutoff is kept.
- **Future timestamps:** a well-formed record with a timestamp after `nowUtc` is kept, not removed. A clock correction can make legitimate records appear ahead of the local clock. Future records still count toward the 200-record bound.
- **Malformed timestamps:** records with no timestamp (the default value), a non-zero offset (not UTC) or invalid IDs/enums are discarded on load and before writing. A corrupt JSON file falls back to an empty log using the existing recovery behaviour.
- **Loading and appending:** loading applies the saved preference and the record-count bound before returning entries. Appending reads the existing well-formed entries, adds the new record and writes only entries retained by the current preference and bound. Appends use the same atomic JSON write as before.
- **Explicit preference change:** the new preference is saved to `settings.json` first. Only after that save succeeds does the app apply the new retention to history and rewrite `activity.json` when entries need removal. Shortening retention removes older LaptopCare history records from the local file; it does not undo, repeat or change any maintenance action, Windows setting, file or other application.
- **Raised limits:** increasing the age limit or returning to the default does not recreate records that were already removed. Clear history remains available and clears all displayed and stored entries.

## Failure behaviour

- **Settings save fails:** the selection returns to the previous preference, history is not pruned and no success message is shown. The localized error says the preference could not be saved and history was not changed. Raw exception text and paths are not shown.
- **History prune fails after settings save:** the preference is already persisted, so the selection stays on the new value. The previous displayed entries stay visible and the history file is left intact by the atomic write failure. The localized error says the preference was saved but older history could not be removed and existing history was kept; no success message is shown. Clear history remains available.
- **History append fails:** the existing maintenance action outcome and launch result are unchanged, as before. The action reports that history was not saved; the original history file is preserved by the atomic write. No paths, application names, browser details, report content or raw exceptions are added.
- **Clear history:** clears `activity.json`, displayed entries and the displayed count as before.

## Privacy and persistence

- Activity records stay structured and redacted: ID, UTC timestamp, fixed action ID, outcome and error category only. Retention adds no fields to `activity.json`.
- The preference is stored as `activityRetentionDays` in the existing `settings.json`; it contains no history content. `AppSettings.CurrentSchemaVersion` remains `1` because the new field is optional and older files normalize safely.
- Writes reuse `AtomicJson` temporary-file replacement and corrupt-settings backup conventions. Settings and history remain local under `%LOCALAPPDATA%\LaptopCare`.

## Code locations

- `src/LaptopCare.Core/Activity/ActivityRetentionPolicy.cs`: supported day choices, normalization, UTC cutoff, well-formed timestamp check and bounded filtering.
- `src/LaptopCare.Application/Models/AppSettings.cs`: optional `ActivityRetentionDays` and normalization for old/invalid settings.
- `src/LaptopCare.Application/Persistence/JsonActivityStore.cs`: retention on load, append and explicit apply; atomic persistence and corruption recovery reused.
- `src/LaptopCare.Application/Abstractions/Interfaces.cs`: `IActivityStore.ApplyRetentionAsync` for an explicit preference change.
- `src/LaptopCare.Desktop/ViewModels/ActivityViewModel.cs`: retention options, settings-first save, history prune, localized status, displayed count, language preservation and error handling.
- `src/LaptopCare.Desktop/Views/ActivityView.xaml`: history-retention selector, explanation, status and displayed count on the Activity and settings page.

## Validation and limitations

- Portable `ActivityRetentionTests` cover default and old settings, invalid values, exact cutoff boundaries, count limits with default and age retention, future and malformed timestamps, redacted output and unchanged action outcomes. Windows `ActivityRetentionTests` and `SmokeTests` cover settings-first ordering, displayed counts, language switching, settings/history failures without raw exceptions, Clear history and bound WPF controls.
- Loading filters expired entries in memory; the file is rewritten when an explicit preference change removes entries and when a later append writes history. If no later write occurs, expired records may remain in the local JSON file until the next append, preference change or Clear history, although they are not loaded or displayed. There is no background pruning.
- Real interactive Windows checks for keyboard use, explanations, restart persistence and failure presentation remain in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) and are unrun unless observed on a Windows desktop or VM.
