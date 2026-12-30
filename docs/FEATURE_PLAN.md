# Plan: four maintenance features

**Status:** proposal. Nothing here is implemented. All four change or remove things on a user's computer, so none ships until its decisions are settled and its Windows checks pass.

The four features are recycling chosen duplicates, uninstalling apps, reporting leftovers and clearing browser caches. The [master prompt](../instructions/LAPTOPCARE_MASTER_DEVELOPMENT_PROMPT.md) already sets rules for them. This plan follows those rules and says where a feature would need one changed.

## Order

| Step | Feature | Why here |
|---|---|---|
| 1 | Recycle chosen duplicates | Selection, keep-one, revalidation and a portable execution engine already exist |
| 2 | Uninstall apps | Needed before leftovers, which depend on evidence captured before removal |
| 3 | Leftover report | Read-only at first |
| 4 | Browser cache | Conflicts with a current rule, so it needs the most discussion |

## Rules for all four

- Nothing is preselected, automatic or scheduled.
- Plan, review, confirm, revalidate, run, verify. A change to the selection or target cancels the confirmation.
- One operation at a time, with cancellation between operations.
- Unknown results are reported as unknown and never retried automatically.
- Each feature stays disabled until it passes new manual checks on a disposable Windows VM.
- New screens are in English and French, keyboard operable and usable in high contrast at 200% scaling.

## 1. Recycle chosen duplicates

**Exists:** the proposal plan, the read-only check, `DuplicateRecyclingExecutionService` and its fake-boundary tests. **Missing:** a Windows adapter and a confirmation screen.

**Blocker.** The [execution design](PHASE4_RECYCLING_EXECUTION_DESIGN.md) found no supported API that recycles the exact file that was validated, or that guarantees a file is not permanently deleted instead.

- **Permanent deletion.** Microsoft documents that an error from [`IFileOperationProgressSink::PreDeleteItem`](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-predeleteitem) cancels the deletion. The design does not consider this. The pages do not say that the callback can tell whether an item is about to be recycled or permanently deleted. The flag `TSF_DELETE_RECYCLE_IF_POSSIBLE` might show this, but that is **untested and undocumented for this use**. The master prompt allows recycling only if permanent fallback can be prevented.
- **File replacement.** Another process could swap the file between validation and recycling. No known change removes this. Building the feature means accepting it and changing the required guarantee.

**Milestones**

1. Experiment on the Windows CI runner with disposable files: a normal file, one too large for the Recycle Bin, and a drive with the bin turned off. Record what the callback receives. If permanent deletion cannot be vetoed, stop and keep the Explorer handoff. **Run:** see the [results](RECYCLE_EXPERIMENT.md). Cancelling works, but the callback did not identify the permanent deletion of an oversized file.
2. Record the owner's decision on file replacement and have the new guarantee reviewed.
3. Write the adapter, the cross-process single-writer lock and native tests.
4. Add the confirmation screen, results and manual checks.

## 2. Uninstall apps

**Approach:** use WinGet for one exact package at a time, with a verified executable and separate arguments. Never run registry `UninstallString` values, never force, never accept agreements for the user. Apps without one unique match keep the current Windows Settings handoff. Drivers, shared runtimes, system components and security software are excluded.

**Exists:** the registry inventory. **Missing:** WinGet detection and matching, the queue, saved checkpoints and recovery after restart.

**Consequences:** there is no general undo. Windows or the app's installer may ask for elevation. Some devices have no working WinGet.

**Milestones**

1. Read-only matching of inventory rows to WinGet packages, showing which can be handled.
2. A queue with review and a simulated run that uses fixtures only.
3. Real uninstall of one dummy package on a disposable VM, verified by reading the inventory again.
4. Several packages, interruption, restart and pending-reboot handling.

Checkpoints are new persistent data. What they hold, where, and for how long must be decided before milestone 4.

## 3. Leftover report

**Approach:** before an uninstall started by LaptopCare, record what the app demonstrably owns. After verified removal, list what remains for a small set of tested products, with the evidence and the uncertainty. No matching by similar name and no shared publisher folders.

**Exists:** nothing. The inventory does not read install locations.

**Milestones**

1. Capture ownership evidence for two or three chosen test products.
2. Show a read-only report with Show in Explorer.
3. Decide separately whether to offer removal. It would need backups, an explicit restore and its own review.

**Limit:** apps removed outside LaptopCare have no captured evidence and get no report.

## 4. Browser cache

**Conflict.** The master prompt says to use a browser's own cache control where one exists, and Edge, Chrome and Firefox all have one. LaptopCare also promises not to read browser profiles. Clearing caches itself needs both changed.

**Options**

| Option | Effect |
|---|---|
| A. Keep the current guidance (recommended) | No new risk, no new feature |
| B. Show cache folder sizes, read-only | Reads fixed cache folders inside profiles; the user still clears in the browser |
| C. Delete cache folders | Permanent, only with the browser closed, never cookies, history or passwords; a wrong path could destroy profile data |

For B or C: change the rule in writing first, limit access to named cache folders per tested browser version, never close or end a browser, and test with disposable profiles.

## Decisions needed

1. **Recycling:** accept that a file replaced at the last moment could be recycled in place of the checked one? This comes after milestone 1.
2. **Uninstall:** accept that removals cannot be undone, and choose the test products.
3. **Leftovers:** report only, or removal later?
4. **Browser cache:** A, B or C.

## Release effect

Each feature changes the build, so the [manual results](MANUAL_CHECKS.md) for an earlier build do not carry over. Code signing and release remain separate decisions.
