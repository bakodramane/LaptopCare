# Phase 4 supervised recycling execution design

**Status:** design and portable contracts only, validated against a fake execution boundary. No production recycling or deletion exists. The duplicate review now explains the existing single-file Explorer handoff more clearly, but that handoff is not recycling and does not change this design or its guarantees. Native Windows interactive checks remain blocked/unrun.

## Purpose and scope

This document defines the execution-safety contract for a future supervised duplicate recycling writer. It records the supported Windows API investigation, the incompatible guarantee, the execution state model, the execution-time keep-one rule, recovery limits and operation-record privacy rules.

Only the smallest portable contracts and state logic are implemented so that the model can be tested with a fake boundary. No Win32 recycling adapter, UI confirmation, production execution path, persistent operation record, filesystem write or permanent-delete fallback is added.

## Windows API investigation

The investigation used current Microsoft documentation:

- [IFileOperation interface](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-ifileoperation)
- [IFileOperation::DeleteItem](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-deleteitem), [IFileOperation::DeleteItems](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-deleteitems) and [IFileOperation::PerformOperations](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-performoperations)
- [IFileOperation::SetOperationFlags](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags)
- [IFileOperationProgressSink::PostDeleteItem](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem)
- [SHCreateItemFromParsingName](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-shcreateitemfromparsingname)
- [SHFileOperationW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shfileoperationw) and [SHFILEOPSTRUCT](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ns-shellapi-shfileopstructa)

### What the supported Shell APIs provide

- `SHFileOperation` is the older path-based API and is documented as replaced by `IFileOperation` since Windows Vista. Unless `FOF_ALLOWUNDO` is set, it permanently deletes; with `FOF_ALLOWUNDO`, it sends the file to the Recycle Bin. Its input is a path list.
- `IFileOperation::DeleteItem` and `DeleteItems` only declare one or more `IShellItem` objects. `PerformOperations` executes the declared operations.
- `FOFX_RECYCLEONDELETE` (introduced in Windows 8) is documented as: "When a file is deleted, send it to the Recycle Bin rather than permanently deleting it."
- `FOF_WANTNUKEWARNING` warns when a file is being destroyed rather than recycled. `PostDeleteItem` passes `psiNewlyCreated` as the deleted item now in the Recycle Bin, or `NULL` if the item was fully deleted.
- `FOF_NOCONFIRMATION` answers prompts with Yes to All. `FOF_NOERRORUI` suppresses error UI, and `FOFX_EARLYFAILURE` with `FOF_NOERRORUI` stops the batch on the first error.
- `FOFX_ADDUNDORECORD` (preferred over `FOF_ALLOWUNDO` since Windows 8) places a user-invoked operation on the session undo stack. The documentation states that undo state is held by Explorer.exe for the user session, not as durable backup.
- `PerformOperations` can return success even when the operation was cancelled; callers must also check `GetAnyOperationsAborted`. `PostDeleteItem` returns the actual per-item `hrDelete`, not the earlier queued `DeleteItem` result.

### Why this cannot meet LaptopCare's required guarantee

LaptopCare's required guarantee is that execution acts on the exact validated copy, inside the validated scope, without following a reparse point or replaced path, and protects an unselected matching copy. Existing content handles are opened with `FILE_SHARE_READ` only, so write and delete sharing are denied. Keeping such a handle open would make the Shell delete fail or be blocked; releasing it, or reopening with delete sharing, creates a path-replacement window.

The Shell APIs do not close that window:

- `SHCreateItemFromParsingName` creates a Shell item from a display/parsing name. `IFileOperation` operates on `IShellItem` objects, not on an open file handle or a handle-bound volume + file ID token.
- Microsoft documents no supported recycling operation that is atomically bound to an already validated handle and file identity. Between validation and `PerformOperations`, the path can be replaced by a different file, a hard link, a reparse point, a placeholder or a new directory component. The Shell operation resolves the pathname/shell item and can act on that replacement.
- A reparse-point or ancestor component can also change after path validation. The existing safe reader would reject a replacement during validation, but cannot prevent replacement after its handles are closed and before the Shell call.
- `FOFX_RECYCLEONDELETE` expresses the requested destination, not a guarantee that recycling cannot fail over to permanent deletion. The Recycle Bin is per-drive, can be disabled or full, and policy or size limits can result in a file not being retained. The documented callback even reports when an item was fully deleted. `PostDeleteItem` reports that after the operation, which is too late for a guarantee that permanent fallback is prevented.
- Keeping a handle open and using an undocumented direct move into `$Recycle.Bin` metadata, a handle-based rename to a quarantine area followed by a Shell call, or a delete-by-handle API would either be unsupported, change the original path and restore semantics, still end in a path-based Shell action or weaken the guarantee. Permanent-delete APIs are out of scope and are not a fallback.

**Conclusion:** no supported documented Windows recycling API can establish LaptopCare's identity, scope, reparse-point and keep-one guarantees across path replacement between validation and execution. It also cannot guarantee prevention of permanent fallback. A pathname-based `IFileOperation` or `SHFileOperation` adapter must not be presented as race-safe.

### Concrete product decision needed

Production recycling remains blocked until the product owner chooses one of these directions:

1. **Keep execution disabled and use a supervised Explorer handoff (recommended).** LaptopCare continues to identify and propose candidates read-only, and the user performs recycling in Explorer where Windows owns selection, confirmation and error handling. This preserves the safety guarantee but gives up an in-app batch writer.
2. **Explicitly redefine the product guarantee.** The product owner would have to accept documented path-replacement and permanent-fallback risk, define stronger user warnings and consent, and fund a separate safety review and implementation. This is not approved or implemented here, and it would not satisfy the current guarantee.
3. **Wait for a supported API that meets the contract.** No such documented API is currently identified. Do not substitute an undocumented or driver-level mechanism.

The portable boundary therefore exposes `GuaranteesIdentityBoundRecycling`. The engine refuses every candidate when this is false. No production implementation returns true today.

### Implemented duplicate-review Explorer handoff (not recycling)

The duplicate review now makes the existing supervised Show in Explorer handoff clear and useful. It reuses `WindowsFolderPresenter` and its single-file validation, opens only the row selected when the request starts, and never changes proposal selections. Overlapping requests are rejected before shared state changes, and a delayed completion after a folder, exclusion, result or disposal change is ignored as local presentation state. Local status invalidation does not cancel or undo an Explorer request already submitted. Success names the submitted copy in English and French. Guidance explains that proposals and passed checks perform no cleanup, and that any file operation in Explorer is controlled by the user and Windows and is not observed, verified or undone by LaptopCare. Failures show the structured error category and manual guidance with no shell command. This is an inspection aid only: it does not implement `IDuplicateRecyclingExecutionBoundary`, does not satisfy the recycling guarantee and does not relax the product decision above. The fake-boundary execution contracts remain not wired into the app.

## Execution state model

### Explicit confirmation and immutable request

- `DuplicateRecyclingConfirmation.Create` requires an explicit confirmation decision, a complete discovery result, at least one proposed candidate and a timestamp. It binds the exact plan instance, discovery result instance and selection version. There is no automatic confirmation and no persisted confirmation.
- Changing any selection, clearing the plan, replacing the result or using a different plan changes or breaks the binding. The engine refuses a stale confirmation before reading content or calling the boundary.
- The engine captures `DuplicateRecyclingExecutionRequest` on the calling thread before worker execution. The snapshot contains the confirmation, root path, proposed candidates and exactly one unselected comparison copy per affected group.
- The worker reads only that immutable snapshot. It does not enumerate the mutable plan, choose another comparison copy or add candidates outside the user's selection.
- A confirmation is consumed in memory when execution begins. Reusing it is refused. A second concurrent execution on the same service is refused. Cross-process single-writer locking and recovery after restart are not implemented.
- The portable engine does not call the storage operation gate and is not wired into the UI. A real writer would need a single cross-instance writer gate before validation.

### Execution-time keep-one rule

Before each proposed candidate can be acted on:

1. The candidate and the **fixed unselected comparison copy captured for its group** are both reopened through the existing safe content reader.
2. Both are checked for local scope, protected locations, regular-file type, reparse/placeholder rejection, identity, size, last-write time, resolved path and unchanged handles.
3. Fresh content from both files is compared byte for byte in full bounded chunks. Discovery hashes are never reused.
4. Any missing, changed or replaced candidate fails only that candidate. Any missing, changed, replaced, unreadable, unsafe or content-mismatching comparison copy blocks that candidate and all remaining candidates in the group. No other unselected copy is selected as a replacement.
5. After a successful recycle, the next candidate in the same group is validated again against the same comparison copy. If the comparison copy disappeared or changed in between, no later candidate in that group is acted on.

This never substitutes a keeper, never expands the selection and never acts when the fixed unselected copy is not still valid. If a group has no unselected copy in the captured request, or its captured copy fails, every candidate in that group fails without a boundary call. The result does not change the plan's selections.

For an unchanged valid group this rule is conservative: at least one unselected matching copy remains outside the request and is rechecked before every operation. It does not protect against an external process deleting or changing that copy immediately after an operation; that is covered by the same execution-boundary incompatibility above, and recovery is not automatic.

### Per-candidate states and evidence

| State | Meaning |
|---|---|
| `NotAttempted` | No operation was submitted for this candidate. Used for refusal before execution, and for candidates after an unresolved `Submitted` outcome or a stopped run. |
| `Cancelled` | Cancellation was observed before this candidate was submitted. Also used for remaining candidates once cancellation stops scheduling. It is never used for an operation that was already submitted. |
| `Submitted` | The boundary accepted handoff but did not establish the final effect, or threw after handoff. This may have changed the file. It is not a success and stops further scheduling. |
| `Recycled` | The boundary returned positive evidence that the exact validated file identity reached the Recycle Bin. No real Windows adapter can provide this evidence under the current guarantee. |
| `Failed` | Validation refused the candidate or comparison copy, or the boundary established that the candidate was not recycled. Validation failures record a specific reason; a boundary failure uses `BoundaryFailed`. |

Overall outcomes are:

- `Refused`: nothing submitted. Reasons include missing confirmation, stale request, unavailable plan, unsafe boundary, another execution in progress or repeated confirmation. Every candidate is `NotAttempted`.
- `Completed`: every proposed candidate is `Recycled`.
- `CompletedWithFailures`: execution finished with no cancellation or unresolved handoff, and at least one candidate failed. Definite boundary failures and candidate-specific validation failures do not stop other candidates or groups; a comparison-copy failure blocks the rest of its group only.
- `Cancelled`: cancellation stopped scheduling and no candidate remains `Submitted`. The in-flight operation, if any, keeps its actual result. The first unsubmitted candidate and all later unscheduled candidates are `Cancelled`.
- `Stopped`: at least one candidate is `Submitted` with an unknown effect. No further candidates are scheduled and they remain `NotAttempted`.

### Which API can establish which outcome

`Recycled` requires positive evidence for the exact validated identity. A pathname-based Shell operation can report that a path was deleted or that a Shell item is in the Recycle Bin, but it cannot prove that the item was the same volume + file ID validated before the call if the path could be replaced. A production adapter must return `Submitted` or refuse to run; it must not report `Recycled`. `PostDeleteItem` provides a stronger per-item recycle/permanent-delete signal than a bare HRESULT, but only after the effect and without identity binding.

`Cancelled` is restricted to scheduling cancellation before submission. The engine does not pass a cancellation token into the boundary, because interrupting an in-flight recycling operation could leave an unknown effect. A boundary exception is treated as `Submitted` with an unknown effect, not as a safe failure.

## Recovery policy and Recycle Bin limits

- Recycling is not a durable undo operation. `FOFX_ADDUNDORECORD` / `FOF_ALLOWUNDO` undo state is session-scoped and held by Explorer; it is not LaptopCare recovery data and is not promised.
- The Recycle Bin is per-drive and can be emptied by the user, cleared by Storage Sense, changed by policy, resized, disabled or unavailable. Files larger than the drive's bin allowance may not be retained, and removable/network locations have different behaviour. LaptopCare must not promise that a recycled file remains recoverable or is retained permanently.
- There is no automatic undo, no empty-bin action and no permanent-delete fallback. A future UI must tell the user to recover through Explorer's Recycle Bin where Windows retained the item, and that recovery may be impossible.
- `Submitted` or an interrupted run must be reconciled before any retry. Never replay blindly. In this in-memory model the app cannot reconcile after restart because no operation record is saved. A future durable design must first resolve the privacy tradeoffs below.
- Space reporting must distinguish logical bytes proposed, bytes moved, verified free-space change and unknown. Recycling does not immediately free space because retained items still occupy the drive.

## Privacy rules for future operation records

This increment introduces **no path-bearing persistence**. Execution results, paths, identities, confirmation and per-candidate states remain in memory only and are not written to Activity history, settings, logs or reports.

If a future writer needs durable recovery records, the following trade-offs must be resolved explicitly before adding persistence:

- Recovery after restart needs enough information to identify a candidate and its original location, which can reveal personal file names, folder structure and usage. Hashing a path does not make it safely anonymous when the path space is guessable or when a user can enumerate it.
- Ordinary redacted Activity history is not suitable for paths, hashes, selections or recovery details. The product prompt requires sensitive recovery metadata to be stored separately with per-user Windows protection.
- The design must define per-user protection, storage location, retention, expiry, clear/delete behaviour, atomic write and corruption recovery, and whether restoring metadata is safe after a file was externally restored or replaced. It must also explain to the user what is stored locally and for how long.
- Without such records, the safe policy is no automatic resume: report unknown after a crash and require fresh discovery, fresh confirmation and fresh validation. Do not add path persistence just to make retries convenient.

## Implemented portable contracts and fake-boundary tests

Implemented:

- `src/LaptopCare.Core/Storage/DuplicateRecyclingExecution.cs`: confirmation, immutable request capture, boundary target/result types, per-candidate states, failure reasons, overall outcome and in-memory results.
- `src/LaptopCare.Application/Abstractions/RecyclingInterfaces.cs`: `IDuplicateRecyclingExecutionBoundary` with an explicit identity-bound/no-permanent-fallback capability and one-target submission contract.
- `src/LaptopCare.Application/Services/DuplicateRecyclingExecutionService.cs`: portable state machine using the existing `IStorageContentReader`, `BoundedContentReader`, portable path/scope checks, fixed comparison copy capture, fresh content validation, per-candidate outcomes, cancellation between operations, refusal of stale/repeated/unsafe attempts and reliable handle/buffer disposal.
- `tests/LaptopCare.UnitTests/DuplicateRecyclingExecutionTests.cs`: deterministic tests with a fake execution boundary. No test recycles, deletes or modifies a real file.

Coverage includes explicit confirmation, unsafe boundary refusal, valid multi-candidate execution and disposal, stale confirmation and wrong plan, changed/missing/unreadable/unsafe candidate and comparison copies, content mismatch, no substitution of another unselected copy, last-copy protection when the comparison copy disappears between candidates, partial failure continuing with other candidates and groups, cancellation between operations without cancelling a completed operation, repeated attempt refusal, and `Submitted`/exception outcomes stopping scheduling.

Not implemented or verified:

- No production `IDuplicateRecyclingExecutionBoundary` exists because no Windows API meets the contract. Fake tests do not establish Windows execution safety, shell behaviour, reparse-point race safety or permanent-fallback prevention.
- No UI confirmation, progress, localization, activity record, writer lock, crash journal, recovery workflow or Windows integration exists.
- Native Windows interactive checks remain blocked/unrun. Windows CI can run only portable tests and the existing Windows tests; it cannot establish that a nonexistent production writer is safe.

## Required before enabling any real writer

1. Record the product decision on the API incompatibility above. Do not waive the guarantee silently or add a permanent-delete fallback.
2. If a real writer is still required, identify a supported mechanism that meets the identity, scope, reparse, keep-one and no-permanent-fallback contract, or explicitly redesign the product guarantee with owner approval and a new safety review.
3. Implement and prove a real boundary adapter with exact identity binding, no path replacement window, no fallback to permanent deletion, clean cancel/error semantics and evidence strong enough to distinguish `Recycled`, `Failed` and `Submitted`.
4. Add a cross-process single-writer lock, decide whether durable recovery metadata is justified despite the privacy trade-offs above, and define reconciliation after restart.
5. Add explicit review/confirmation UI in English and French, visible recovery limits, per-candidate outcomes and cancellation between operations; keep automatic selection, original designation and guaranteed-savings claims out.
6. Validate with disposable Windows VM fixtures for stale selection, replaced paths/ancestors/reparse points, protected scope, missing comparison copy, last-copy protection, partial failure, cancellation, repeated execution, denied access, Recycle Bin limits/policy, reboot and interrupted queue. Then run the interactive checks on a Windows desktop.
