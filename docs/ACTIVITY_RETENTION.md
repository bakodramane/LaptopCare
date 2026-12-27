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

## Concurrent changes and stale completions

- **Serialized complete records:** `ActivityViewModel` serializes language and retention updates with one gate and builds each complete `AppSettings` record only after earlier saves finish. A queued language save therefore includes the retention value confirmed by an earlier save, and a queued retention save includes the current language. `JsonSettingsStore` still serializes file access, but write serialization alone does not prevent stale snapshots.
- **Rapid changes:** rapid selections are processed in request order. The displayed selection follows the last request, and after all queued work settles the persisted settings, displayed choices and history policy agree. Each successful retention change is persisted before its own prune. A later wider choice does not restore records already removed by an earlier accepted shorter choice. A superseded failure does not revert a newer selection or show a stale error; if the latest retention save fails, the selector returns to the last persisted value.
- **Language switching and persistence:** the language changes immediately for the current session, before its settings save finishes. A failed language save keeps that session language, shows a localized error that says it could not be saved and does not claim success. A later successful settings save persists the current language and retention and clears that error. On restart, the last persisted language is used.
- **Stale load, prune and Clear completions:** version checks prevent an older load from restoring an old retention selection, entries or status after a newer preference change, newer load or Clear history. A prune completion that is overtaken by a newer load or Clear history does not overwrite the newer entries or status. Clear history updates entries and the count, and diagnostic export uses the displayed retained records so its count agrees with the final settled entries.

## Failure behaviour

- **Retention settings save fails:** the selection returns to the last persisted preference, history is not pruned and no success message is shown. The localized error says the preference could not be saved and history was not changed. Raw exception text and paths are not shown.
- **Language settings save fails:** the session keeps the immediately selected language and shows a localized error that says the language changed for the session but was not saved. No success message is shown and raw exception text and paths are not exposed. A later successful settings save persists the current language.
- **History prune fails after settings save:** the preference is already persisted, so the selection stays on the new value. The previous displayed entries stay visible and the history file is left intact by the atomic write failure. The localized error says the preference was saved but older history could not be removed and existing history was kept; no success message is shown. Clear history remains available.
- **History append fails:** the existing maintenance action outcome and launch result are unchanged, as before. The action reports that history was not saved; the original history file is preserved by the atomic write. No paths, application names, browser details, report content or raw exceptions are added.
- **Clear history:** clears `activity.json`, displayed entries and the displayed count as before.

## Opening files from another version

Startup uses default settings or an empty activity view when it cannot read the stored data. An ordinary settings save, history append or retention change checks the file again under the store's gate. An unsupported schema or a failed read blocks that update and preserves the original bytes. This includes a retention change that would otherwise appear to have pruned an empty history. The settings-first ordering and failure messages above apply.

The store checks the top-level `schemaVersion` before decoding the current model. A different version can therefore change the type of `language` or `entries`. Files larger than 4 MiB, nested beyond 64 levels or containing an undecodable top-level key also require a compatible reader. These limits bound work on unexpected data. The usual 200 structured records fit well within them.

A missing file can be created on first use. Saving over malformed settings first copies the original to `settings.json.corrupt`. A failed backup leaves the original in place. Appending to malformed history recovers with a fresh log and creates no history backup.

An explicit store Clear can replace even unsupported history with an empty current log. If replacement fails, Clear reports failure. The Activity page enables Clear only when it displays entries, so a fresh empty fallback view does not offer it. Each store serialises operations on its own instance. Another process or store instance can still change a file between the read and atomic replacement.

## Privacy and persistence

- Activity records stay structured and redacted: ID, UTC timestamp, fixed action ID, outcome and error category only. Retention adds no fields to `activity.json`.
- The preference is stored as `activityRetentionDays` in the existing `settings.json`; it contains no history content. `AppSettings.CurrentSchemaVersion` remains `1` because the new field is optional and older files normalize safely.
- Writes reuse `AtomicJson` temporary-file replacement and corrupt-settings backup conventions. Settings and history remain local under `%LOCALAPPDATA%\LaptopCare`.

## Code locations

- `src/LaptopCare.Core/Activity/ActivityRetentionPolicy.cs`: supported day choices, normalization, UTC cutoff, well-formed timestamp check and bounded filtering.
- `src/LaptopCare.Application/Models/AppSettings.cs`: optional `ActivityRetentionDays` and normalization for old/invalid settings.
- `src/LaptopCare.Application/Persistence/JsonActivityStore.cs`: retention on load, append and explicit apply; atomic persistence and corruption recovery reused.
- `src/LaptopCare.Application/Abstractions/Interfaces.cs`: `IActivityStore.ApplyRetentionAsync` for an explicit preference change.
- `src/LaptopCare.Desktop/ViewModels/ActivityViewModel.cs`: retention options, serialized settings updates, settings-first save, history prune, version guards, localized status, displayed count, language preservation and error handling.
- `src/LaptopCare.Desktop/Views/ActivityView.xaml`: history-retention selector, explanation, status, language failure status and displayed count on the Activity and settings page.

## Validation and limitations

- Portable `ActivityRetentionTests` cover default and old settings, invalid values, exact cutoff boundaries, count limits with default and age retention, future and malformed timestamps, redacted output and unchanged action outcomes. Windows `ActivityRetentionTests` and `SmokeTests` cover settings-first ordering, displayed counts, language switching, settings/history failures without raw exceptions, Clear history and bound WPF controls.
- Windows `ActivityRetentionRaceTests` use gated `TaskCompletionSource` saves, prunes and loads to cover both language/retention update orders, rapid retention and language changes, superseded and latest delayed failures, failed pruning after settings save, Clear during a stale activity load, final persisted records, pruning order, displayed selections, localized errors and diagnostic export counts.
- Loading filters expired entries in memory; the file is rewritten when an explicit preference change removes entries and when a later append writes history. If no later write occurs, expired records may remain in the local JSON file until the next append, preference change or Clear history, although they are not loaded or displayed. There is no background pruning.
- Real interactive Windows checks for keyboard use, explanations, restart persistence, rapid changes and failure presentation remain in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) and are unrun unless observed on a Windows desktop or VM.
- After a language save failure, the session language differs from the last persisted language until a later settings save succeeds or the app restarts. There is no background retry. Rapid retention choices are processed in order; an earlier successful shorter limit can remove records before a later wider choice.
