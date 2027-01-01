# Folder storage usage summary (Phase 6)

The Storage and cleanup page includes a compact visual summary above the detailed file results after a folder scan or duplicate discovery. It is built only from the **current in-memory scan result**. It never starts a scan, enumerates files again, reads file contents or adds a new dependency. The existing detailed result table, filters and skipped-item lists remain available unchanged.

## Grouping rules

- **Immediate child folders**: each included file is grouped by the first segment of its relative parent folder below the selected folder. A file in `Photos\2026\July` belongs to the `Photos` group. A file in `Photos` also belongs to `Photos`. Groups are case-insensitive, as on Windows.
- **Files directly in the selected folder**: included files whose relative folder is empty are shown in a separate **Files directly in this folder** row. This row is always shown separately when it has files and is not part of the top-group limit or the Other folders bucket.
- **No double counting**: the scan already excludes duplicate file identities from `StorageScanResult.Files`. The summary aggregates each included file once and never adds a file from the skipped list or counts duplicate identities again.
- **Largest groups and Other folders**: immediate child folders are ordered by observed logical bytes (largest first), then by folder name using case-insensitive and ordinal ordering for ties. The summary shows at most **8** immediate child folders. Remaining child folders are combined into one row labelled **Other folders (N folders)**. Empty child directories do not create a row because they have no included files. A child folder with only zero-byte files is kept with 0 bytes.
- **Deterministic display order**: top folder rows appear first in the order above, then the Other folders row when needed, then the Files directly in this folder row. The same result always produces the same rows and order.

## Size labels and denominator

Every row is labelled with the **observed logical size** using the existing binary-unit formatter. Logical size is file length. It is **not** allocated disk space, reclaimable space, guaranteed savings or duplicate savings. The summary makes no cleanup or space-recovery claim.

When percentages are shown, the denominator is the sum of logical bytes of **all files included in the current scan result** (the displayed top folders, the Other folders bucket and the root-level files row). It is not total drive capacity and not an estimate of the complete selected folder. The top rows, Other folders and root-level row add up to the represented total. Percentages use one decimal place and the current UI culture. If the represented total is zero, every percentage is shown as 0%.

## Result states

- **Complete with files**: shows the summary, represented total and the grouping, denominator and counting notes.
- **Complete with skipped or excluded items**: shows a note with the skipped/excluded count. Their logical sizes are unknown and are not estimated in the summary. Exclusions and skipped reasons remain in the existing skipped-items list.
- **Empty result**: shows the zero total and an explicit note that no files were included, with no invented groups or percentages.
- **Zero-byte files only**: shows the 0-byte rows and an explicit note that all included files have zero logical bytes, so percentages are 0%.
- **Partial result**: shows only bytes observed in included files and a note that the result is partial, so missing or changed items are not estimated.
- **Cancelled result**: shows only bytes observed in included files before cancellation and a note that unvisited items are not estimated.
- **Inaccessible result**: shows an explicit note that no usage summary is available because the selected folder could not be scanned. No rows or percentages are shown.

The existing detailed results and skipped-item lists stay available for every result that already showed them.

## Invalidation and updates

The summary follows the same result invalidation rules as the detailed file table and other result rows:

- picking a folder, starting a new scan or starting duplicate discovery clears the previous result and summary;
- a completed scan or duplicate discovery rebuilds the summary from its new in-memory scan result and replaces the previous rows;
- filters change only the detailed file rows and do not change the summary, matching the existing rule that filters do not change folder totals;
- switching language rebuilds row labels, readable values, percentages and accessible names in the new language;
- closing the page or application discards the in-memory result and summary.

## Accessibility and localization

- All summary text, notes, row labels and accessible names exist in English and French.
- Each row shows the folder label, readable logical size and percentage as text. A standard WPF `ProgressBar` shows the share visually, using system colours. No meaning relies on colour or on the bar alone.
- Each bar has an accessible name that states the row label, observed logical size and percentage of the logical bytes in the current scan result.
- The layout uses wrapping text and stretching standard controls with no fixed row width, so long folder names can wrap in narrow windows and at 200% scaling. No custom charting library or visualisation framework is used.
- The summary adds no interactive controls or focus stops, so existing keyboard navigation remains unchanged.

## Privacy

The summary exists only in memory and is derived from the current scan result. No file or folder details are added to Activity history, diagnostic reports, exported reports or settings files. Existing activity and diagnostic report behaviour is unchanged.

## Limitations

- Only immediate child folders are grouped. Deeper folders roll into their first child under the selected folder, and the Other folders bucket hides the names and individual sizes of smaller groups.
- Files directly in the selected folder are shown separately and are not ranked against child folder groups.
- The summary cannot recover sizes for skipped, excluded, changed, unreadable, placeholder or unvisited items; it never estimates them.
- The summary reflects one point-in-time scan result held in memory. It does not update when files change afterwards.
- Folder names are shown as untrusted text from the local filesystem. No new file or folder detail is persisted.
- Automated WPF smoke tests run in Windows CI but do not replace interactive checks for keyboard access, screen-reader output, high contrast, French layout and 200% scaling (manual checks 89–93). The [results for build `f0bcfaa`](MANUAL_RESULTS_F0BCFAA.md) apply to that build only.

## Validation

- **Local Linux, .NET SDK 10.0.405**: `dotnet build --configuration Release --no-restore` passed with 0 warnings and 0 errors. Full portable tests passed **363 passed, 0 failed, 0 skipped**, including 8 new `FolderUsageSummaryTests` cases and 1 localization test.
- **Windows CI run `50606771840` on final code/test head `9da0a96fdf2117a372b625bf907f8de91ce459e2`**: passed on Linux and Windows. The Windows job passed the extended WPF STA smoke assertions for summary bindings, language switching, accessible `ProgressBar` names, top-eight and Other folders rows, result replacement, and cancelled/empty and inaccessible states. The existing build, packaging, installer, startup/idle and folder-scan measurement steps also passed. Test-only commit `9da0a96` widened an existing scan measurement fixture delay from 200 ms to 1000 ms to remove an intermittent loaded-runner timing failure; it did not change any validity assertion. Manual checks 89–93 were added and remain **unrun**; all 1–93 manual checks remain unrun.

See also [STATUS.md](STATUS.md) for current CI evidence and the pull-request handover for the final documentation-head CI result.
