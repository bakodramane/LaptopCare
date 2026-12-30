# Experiment: can a permanent deletion be stopped during recycling?

**Result: a deletion can be cancelled, but the callback does not reliably show which deletions are permanent. Recommendation: keep the Explorer handoff and build no recycling adapter.**

This is milestone 1 of feature 1 in the [feature plan](FEATURE_PLAN.md).

## Method

[`tools/LaptopCare.RecycleExperiment`](../tools/LaptopCare.RecycleExperiment/Program.cs) creates a file of random bytes, asks `IFileOperation` to recycle it and records what `IFileOperationProgressSink` receives. It then looks on disk to see whether the file is still in place, in the Recycle Bin or gone. The bin settings were changed only on a temporary virtual disk.

[Run 52808795515](https://github.com/bakodramane/LaptopCare/actions/runs/52808795515), commit `e4ca072`, on `Microsoft Windows 10.0.26100 (win25-vs2026 20261213.340.1)`.

All trials used `FOF_SILENT`, `FOF_NOCONFIRMATION`, `FOF_NOERRORUI`, `FOFX_RECYCLEONDELETE` and `FOFX_EARLYFAILURE`.

## Results

"Recycle flag" is `TSF_DELETE_RECYCLE_IF_POSSIBLE` as received by `PreDeleteItem`.

| Scenario | Recycle flag | No intervention | Cancel always | Cancel when flag is absent | Add `FOF_WANTNUKEWARNING` |
|---|---|---|---|---|---|
| Normal file | Present | Recycled | Kept | Recycled | Recycled |
| File larger than the bin | **Present** | **Permanently deleted** | Kept | **Permanently deleted** | Kept; no answer within 60 seconds |
| Bin turned off | Absent | Permanently deleted | Kept | Kept | **Permanently deleted** |
| Network share | Absent | Permanently deleted | Kept | Kept | **Permanently deleted** |

## What this shows

1. Returning an error from `PreDeleteItem` kept the file in all four scenarios.
2. The recycle flag was absent when the bin was off and for the network share. It was present for the oversized file, which was then permanently deleted.
3. `PostDeleteItem` reported the same success code, `0x00270008`, for recycled and permanently deleted files. Only the missing new item told them apart, after the file had gone.
4. With `FOF_WANTNUKEWARNING`, the oversized file was still in place when the trial timed out. Windows was probably waiting on a prompt, which the experiment could not see.

## The combination that remains untested

Cancelling when the flag is absent, together with `FOF_WANTNUKEWARNING`, would in principle cover all four scenarios. This is inferred from the separate trials and was not run. It would rest on a Windows prompt that nobody has seen, and answering Yes to it would delete the file permanently.

## Limits

- Windows Server build in a non-interactive session. Windows 11 with a signed-in user may behave differently.
- One run of each trial with this set of flags (the first three columns matched an earlier run, 52808285255).
- Not covered: removable drives, a full bin, Group Policy settings, cloud folders and folder deletion.
- A file swapped between validation and recycling was outside this experiment and remains unsolved.

## Decision for the owner

| Option | Effect |
|---|---|
| A. Keep the Explorer handoff (recommended) | No new deletion risk. LaptopCare gains no recycle button |
| B. Test the combination on a Windows 11 VM | Shows whether the prompt appears. The file replacement risk still needs a decision afterwards |
