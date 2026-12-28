# Manual release checks (interactive Windows 11 x64 VM)

These 97 checks need a Windows 11 x64 VM with an interactive desktop. **None of checks 1–97 has been run.** No manual check is passed. Automated CI is not a substitute for this runbook.

## Windows 11 VM Test-Pass Worksheet (copy-paste ready)

All 97 checks below remain **Unrun / Blocked**. Copy this block into a GitHub issue or PR and fill Pass/Fail/Blocked per check. Do not mark any check as passed until a tester performs it on a disposable Windows 11 x64 VM with a standard account.

### Pass 1 (Release blockers — ~15 min): Installer & portable clean-VM checks

- Checks 84–88 (installer) and 80–83 (portable). Verify artefact SHA-256 first:

```powershell
# From the folder containing the downloaded artefacts:
(Get-FileHash .\LaptopCare-win-x64-portable.zip -Algorithm SHA256).Hash.ToLower()
(Get-FileHash .\LaptopCare-win-x64-setup.exe -Algorithm SHA256).Hash.ToLower()
# Or with certutil:
certutil -hashfile .\LaptopCare-win-x64-portable.zip SHA256
certutil -hashfile .\LaptopCare-win-x64-setup.exe SHA256
```

Compare the result with the sidecar files `LaptopCare-win-x64-portable.zip.sha256` and `LaptopCare-win-x64-setup.exe.sha256`. Then run checks 84–88 and 80–83 from the runbook below.

Status lines:
- 80 Portable clean extraction: Pass / Fail / Blocked
- 81 Portable launch without .NET: Pass / Fail / Blocked
- 82 Portable provenance: Pass / Fail / Blocked
- 83 Portable tamper detection: Pass / Fail / Blocked
- 84 Clean standard-account install: Pass / Fail / Blocked
- 85 Upgrade and reinstallation: Pass / Fail / Blocked
- 86 Running-app prompt: Pass / Fail / Blocked
- 87 Uninstall ownership and data preservation: Pass / Fail / Blocked
- 88 Non-ASCII path, provenance, unsigned build, SmartScreen: Pass / Fail / Blocked

### Pass 2 (Keyboard, French, high contrast & summary — ~15 min)

- Checks 75–79 and 89–97.

Status lines:
- 75 Keyboard shortcuts: Pass / Fail / Blocked
- 76 French AZERTY: Pass / Fail / Blocked
- 77 Focus order: Pass / Fail / Blocked
- 78 High contrast: Pass / Fail / Blocked
- 79 Narrow window: Pass / Fail / Blocked
- 89 Folder usage summary keyboard access: Pass / Fail / Blocked
- 90 Folder usage summary screen-reader text: Pass / Fail / Blocked
- 91 Folder usage summary high contrast: Pass / Fail / Blocked
- 92 Folder usage summary French layout: Pass / Fail / Blocked
- 93 Folder usage summary 200% scaling and narrow window: Pass / Fail / Blocked
- 94–97 Outcome messages: Pass / Fail / Blocked

### Pass 3 (Core workflows & recovery — remaining checks 1–74)

Grouped by page/feature. Record Pass / Fail / Blocked for each.

- Dashboard, settings and general UI: 1–15
- Folder analysis, usage summary and duplicate discovery: 16–33, 89–93 (see Pass 2)
- Installed software inventory and Installed apps handoff: 34–44
- Duplicate review, plan, revalidation and Explorer handoff: 45–61
- Browser cache guidance: 62–65
- Activity, report and retention: 66–74

Blank results template (paste into issue/PR):

```
Pass 1 (80–88): 
Pass 2 (75–79, 89–97): 
Pass 3 (1–74): 
Notes/blockers: 
```

---

## What CI verifies and what it does not

| Area | Verified by automated CI | Not verified (manual) |
|---|---|---|
| Build and tests | Release build, portable tests, Windows adapter/fixture tests, WPF STA smoke tests, `KeyboardAccessibilityTests` using real `SendInput` key input and `LayoutContrastTests` measuring all pages in English and French at minimum, 200%-scaled and desktop window sizes with fake services and synthetic data on GitHub-hosted Linux and Windows runners | Real desktop rendering, real Windows high-contrast theme rendering, actual 200% DPI bitmap/font rendering, physical keyboard/AZERTY, native dialogs, screen reader and human visual sign-off |
| Portable package | Publish, manifest, checksums, payload allowlist, fresh-extraction `verify-zip` on Windows | Clean-VM extraction, launch without .NET, SmartScreen and unsigned prompts (checks 80–83) |
| Installer | Build from the verified payload, checksum, admin-runner test (`installer-validation.txt`), separate temporary standard-account stage (`installer-standard-account-validation.txt`) with token/privilege proof, startup/graceful-exit smoke launch and packaged recovery/single-instance smoke (first run, corrupt-settings startup preservation, French/English settings-file preservation, second-instance exit on an isolated temporary profile) | Clean-VM interactive install, upgrade prompt, running-app prompt, interactive GUI dialogs, error-banner visuals, real user profiles, UAC/SmartScreen, organisation policy and full GUI (checks 84–88) |
| Safety and read-only rules | Portable/Windows tests and static payload checks | Real tool launches, Explorer handoff, registry and browser behaviour in the sections below |

Current CI evidence and limitations are in [STATUS.md](STATUS.md) and [PACKAGING.md](PACKAGING.md). The standard-account stage uses a generated local account on a disposable GitHub-hosted runner with an administrative caller. It is not a clean VM, a normal user logon desktop, a UAC or SmartScreen test, or a full GUI test. The automated Windows keyboard/accessibility checks inject key messages into the real WPF window with isolated fake services and synthetic data; they do not complete manual checks 75–79 or any other item below, and all 97 checks remain unrun. The automated layout and contrast-readiness checks measure window bounds, rendered sizes, viewport fit, vertical/horizontal scroll reachability, French folder-usage-summary rows and newer cards, and system focus/brush resource wiring in the same fake-service WPF host. They do not replace real Windows high-contrast rendering, actual 200% DPI bitmap/font rendering, screen-reader output, interactive desktop checks or human visual sign-off, and all 97 checks remain unrun. The packaged recovery and single-instance smoke runs the real staged `LaptopCare.exe` under the generated temporary standard account against its isolated fresh profile: it checks first-run files, corrupt `settings.json` startup preservation, valid French/English settings files remaining unchanged and second-instance exit through `LaptopCare.AppMutex`. It does not replace interactive GUI dialogs, error-banner visuals, a real user profile, a clean Windows 11 VM, UAC/SmartScreen, screen-reader output, a settings save through the GUI or manual checks 1–93, which all remain unrun.

## VM setup

1. Use a disposable Windows 11 x64 VM with no separate .NET 10 runtime and a local **standard (non-administrator)** account. Do not use a work or personal machine.
2. Disconnect the network (or use a host-only network without internet) unless a check explicitly needs an offline state only.
3. Obtain the CI artefacts from the run under test (`laptopcare-win-x64-portable` and `laptopcare-win-x64-installer`, retained 14 days) or build on Windows with the commands in [PACKAGING.md](PACKAGING.md). Use the `laptopcare-candidate-record` artefact from the same `main` run for the source commit, SHA-256 values and a blank worksheet.
4. Do not bypass Windows warnings, disable security features or change UAC to make a check pass. Record a warning or block as the observed result.
5. Use only disposable test files, test folders and test profiles. Never edit real installed-application registry keys.

## Run order (highest risk first)

Run the sections in this order. Checks keep their original IDs so existing records and code references stay valid.

1. **Installer release blockers:** checks 84–88 (install, upgrade, running-app prompt, uninstall and data preservation, paths and unsigned/SmartScreen).
2. **Portable package:** checks 80–83 (clean extraction, launch, provenance, tamper detection, distribution limits).
3. **Keyboard, focus and accessibility:** checks 75–79 (shortcuts, French AZERTY, focus, high contrast, narrow window).
4. **Activity, report and retention:** checks 66–74.
5. **Browser cache guidance:** checks 62–65.
6. **Duplicate review, plan, revalidation and Explorer handoff:** checks 45–61.
7. **Installed software inventory and Installed apps handoff:** checks 34–44.
8. **Folder analysis, usage summary and duplicate discovery:** checks 16–33 and 89–93.
9. **Dashboard, settings and general UI:** checks 1–15.

Cross-cutting checks 12, 24, 33, 38, 42, 49, 55, 59, 65, 69, 71 and 79 cover French, keyboard, high contrast and 200% scaling. Checks 89–93 cover keyboard access, screen-reader text, high contrast, French layout, 200% scaling and narrow-window use of the folder storage usage summary. Repeat the relevant checks on every screen you change.

## 1. Installer release blockers (checks 84–88)

Build: `LaptopCare-win-x64-setup.exe` and `LaptopCare-win-x64-setup.exe.sha256`. Use a standard account on a disposable clean VM.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 84 | Clean standard-account per-user installation offline | Disconnect network. Verify the installer SHA-256 against the sidecar. Run the installer interactively. Inspect `%LOCALAPPDATA%\Programs\LaptopCare`, the Start-menu folder, Settings > Apps > Installed apps, `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`, Task Scheduler, services and startup apps. Start LaptopCare from the Start-menu shortcut. | No UAC/elevation prompt and no network access. Install is under `%LOCALAPPDATA%\Programs\LaptopCare`. One Start-menu shortcut and one current-user uninstall entry exist. No machine-wide install, startup entry, service, task or file association. The app does not start automatically. It starts offline from the shortcut without a separate .NET install and writes data under `%LOCALAPPDATA%\LaptopCare`. |
| 85 | Upgrade and reinstallation | Create disposable `settings.json`, `activity.json` and an exported report. Change a file such as `PORTABLE-README.txt` in the install directory. Close LaptopCare and run the same installer again. Inspect the directory, Start-menu folder, installed-apps entries, both JSON files and `package-manifest.json` version/source commit. | The installer reuses the previous directory and replaces the changed file. The manifest matches the new build. Still one shortcut and one uninstall entry. Settings, history and exported report are unchanged. No automatic start and no second installation. |
| 86 | Running-app prompt during install and uninstall | Start LaptopCare, keep it open and run the installer interactively. Repeat with the installer in unattended mode. Try uninstall from Settings and `unins000.exe` while the app is open. Close LaptopCare normally and repeat. | The installer and uninstaller ask the user to close LaptopCare and exit without force-closing it. Unattended/suppressed operation exits non-zero without changing installed files. After a normal close the operation succeeds. No success message appears while the app is running and no unsaved work is force-closed. |
| 87 | Uninstall ownership and data preservation | Create synthetic settings/history files under `%LOCALAPPDATA%\LaptopCare` and an exported report outside the install directory. List the install directory and Start-menu folder. Uninstall from Settings > Installed apps > LaptopCare > Uninstall. Inspect the directory, shortcut, uninstall entry, settings, history, report, Documents, Desktop and other folders. | Uninstall removes only installer-owned files, the Start-menu shortcut and the uninstall entry. Settings, history and exported reports remain unchanged. No unrelated user files are touched. No wildcard deletion or machine-wide change occurs. |
| 88 | Non-ASCII path, provenance, unsigned build, SmartScreen and update responsibility | Install with `/DIR` set to a path with spaces and non-ASCII characters, for example `C:\Temp Folder\Laptop Care Tëst Ünïcode`. Verify the payload with `SHA256SUMS.txt`. Inspect `package-manifest.json`, `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt` and `PORTABLE-README.txt`. Inspect the installer and `LaptopCare.exe` signatures. Run the installer interactively without bypassing Windows warnings. Review the docs for signing and runtime-update claims. | Install, upgrade and uninstall work in the non-ASCII path. Packaged files match the build provenance. Both executables are unsigned. Windows may show unknown-publisher or SmartScreen warnings. No text claims publisher authentication, signing, a release or a tag. Checksums are described as integrity only. Docs state that self-contained .NET runtime security updates need a rebuilt package/installer and that no auto-updater exists. |

## 2. Portable package (checks 80–83)

Build: `LaptopCare-win-x64-portable.zip` and `LaptopCare-win-x64-portable.zip.sha256`. Standard account, clean VM, no .NET 10.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 80 | Clean-Windows extraction, checksum and launch without .NET | Compare the sidecar hash with `Get-FileHash`. Extract to a path with spaces. Run the `SHA256SUMS.txt` check from `PORTABLE-README.txt` (or `sha256sum -c`). Launch `LaptopCare.exe` offline. Open pages, Activity and settings. Inspect `%LOCALAPPDATA%\LaptopCare`. | Sidecar and every payload hash match. Extraction succeeds. The window opens without a .NET prompt, works offline and shows English/French content. Closing and reopening works from the extracted folder. No installer or .NET install is needed. Local data is only under `%LOCALAPPDATA%\LaptopCare`. No network, release or auto-update is required. |
| 81 | Package contents, provenance and unsigned labelling | Inspect the ZIP listing and `package-manifest.json`. Compare version, source commit, RID, configuration, SDK and runtime versions with the CI run. Open the licence, notices and portable README. Inspect file signatures with `Get-AuthenticodeSignature`. Check docs and UI for publisher claims. | ZIP has the required payload, French resources, licence, notices, README, manifest and checksums. No `.pdb`, source/project files, test results, logs, caches, settings/history, unexpected JSON/executables or workspace paths. Manifest matches the run. Notices are the supplied runtime texts. The executable is unsigned; Windows may warn about unknown publisher/SmartScreen. No signing, release or tag claim is made. Allowlisting is not a secret scan. |
| 82 | Missing or tampered payload is detected | Extract the ZIP. Change one byte in a runtime DLL or delete a required file. Re-run the checksum verification. Change one character in a checksum line and in the sidecar. Restore a fresh extraction afterwards. | Tampered or missing files fail verification. A tampered sidecar or ZIP fails the ZIP check. A fresh extraction verifies cleanly. No files outside the disposable VM folder are changed. |
| 83 | Distribution limits and runtime-update responsibility | Review `PORTABLE-README.txt`, `README.md` and `docs/PACKAGING.md`. Check that no release page, tag or auto-updater exists. Move the extracted folder to another path and start it again. Note how a .NET runtime security update would be obtained. | Docs state that the build is an unsigned development package, with no signing, release or auto-update, and that runtime security updates need a rebuilt and redistributed package. The app starts after moving the folder. Checksums are described as integrity checks only. |

## 3. Keyboard, focus and accessibility (checks 75–79)

Use a disposable profile, English and French, a keyboard-only pass, a high-contrast theme, 200% scaling and a 1366 × 768 display.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 75 | Keyboard-only page navigation, focus and help | Press Ctrl+Page Down/Up repeatedly, including wrap from last to first and back. Press F6 from the navigation rail and from page content. Read the Keyboard shortcuts card on Activity and settings. Use Tab/Shift+Tab and arrow keys. | Shortcuts move pages with wrap and never start scans. F6 moves focus between navigation and the first enabled page control with visible focus. Normal Tab order is unchanged. Help lists the exact shortcuts and says they do not start scans, change settings, clear history or open tools. |
| 76 | Active-operation cancellation with Esc and idle behaviour | Start Quick Scan, folder scan, duplicate search, proposal check, process refresh and installed-app listing one at a time. Press Esc during each. Press Esc when idle, in browser address boxes and in exclusion/filter boxes. | Esc cancels only the active read-only operation on the selected page and keeps the cancelled/partial result and report counts. Idle Esc does nothing and does not close the app or change text. Another page's hidden operation is not cancelled. No shortcut starts work, changes settings, clears history, opens tools or cleans up. |
| 77 | French keyboard layout and shortcut help | Set the keyboard to French (AZERTY) and display language to French. Test Ctrl+Page Down/Up, F6 and Échap on the AZERTY keyboard. Read the Raccourcis clavier card. Try Accented/AltGr text entry in exclusions and filters. | Shortcuts work without Shift, AltGr or the digit row. Normal AZERTY typing and Ctrl+C/Ctrl+V work. Help lists Ctrl+Page vers le bas/haut, F6 and Échap in French and explains that Échap does nothing when idle and does not close LaptopCare. |
| 78 | Visible focus and high contrast | Enable a Windows high-contrast theme. Move through navigation and content with Tab/Shift+Tab and F6. Activate buttons and copy controls in English and French. | Focus is always visible on navigation, text fields, buttons, check boxes and grids. Help and controls use readable system colours. No status or risk relies on colour alone. |
| 79 | Narrow window, 200% scaling and shortcut preservation | Use a 1366 × 768 display at 200% scaling and shrink the window to its minimum. Open Activity and settings and every page. Check the shortcut help wraps and scrolls without clipping. Repeat page navigation and Esc with a running Quick Scan. Check settings, proposal selections and exported report afterwards. | Every page and the shortcut help remain usable and scrollable at the narrow size. Focus stays reachable. Shortcuts still route correctly. Settings files, proposals and report redaction are unchanged. No control is clipped or unreachable. |

## 4. Activity: diagnostic report and retention (checks 66–74)

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 66 | Real Save dialog, cancel and overwrite confirmation | Open Activity and settings. Press **Save diagnostic summary…**. Cancel the dialog. Reopen, save to a disposable folder. Reopen, select the same file and choose No at the LaptopCare overwrite confirmation. Repeat and choose Yes. | The explanation lists contents and exclusions. Cancel writes nothing and shows the export-cancelled message. Saving writes only after an explicit target. No leaves the existing file unchanged; Yes replaces it. Status says saved only after a successful replacement. No temporary file remains. No collection or history record is added. |
| 67 | Open exported report, contents, privacy and claims | Open the saved `.txt` in Notepad. Review it in English. Inspect Activity history, `activity.json` and `settings.json`. Check network activity and that no browser opens. | Readable UTF-8 text with title, version, UTC report/collection times, binary-unit sizes with exact bytes, dashboard totals, aggregate scan/duplicate outcomes, installed-app counts and activity count. States not-collected/unknown/partial/cancelled/failed distinctly. Explains observations, that logical size is not guaranteed recoverable space and that handoffs do not prove cleanup. Excludes users, machine names, drive labels, paths, file names, hashes, registry keys, app names, browser/profile details, command lines and proposal selections. No history entry, upload, telemetry or browser launch. |
| 68 | Report access denial, write failure and overwrite safety | Choose a write-denied folder and try to save. Choose a path on a missing/unavailable drive. Cancel the dialog. Select an existing target and decline overwrite. Inspect the target, temporary files and status each time. | Access denial, unavailable destination, write failure, cancel and declined overwrite each show the localized status. Existing file is unchanged on failed overwrite. No raw exception or path appears. No success after failure. No temporary file remains after a handled failure. |
| 69 | Report French, keyboard, high contrast and narrow window | Switch to French. Use keyboard only to activate **Enregistrer le résumé de diagnostic…** and save a file. Open and review it. Enable high contrast, 200% scaling and 1366 × 768. Inspect the Activity card. | Headings, explanation, button, dialog title/filter, status, report headings, states, units, error categories and skip reasons switch to French. Save is reachable in tab order with visible focus and an accessible name. Card wraps/scrolls at 200% scaling. Report stays local UTF-8 text with no sensitive paths/names or cleanup claim. |
| 70 | Retention options and explanations | Open Activity and settings. Review **History retention** and choose each option. Shorten from default to 7 days with old and recent disposable records. Inspect entries, count and `activity.json`. | Selector shows default (up to 200 records), 7, 30 and 90 days. Explanation says shortening removes older LaptopCare records only and does not undo or change maintenance actions or any other file. Choosing 7 days saves `settings.json` first, then removes only records older than the UTC cutoff. A record exactly on the cutoff is kept. Entries and count update. Clear history still empties history and updates the count. |
| 71 | Retention French, keyboard, high contrast and narrow window | Switch to French. Use keyboard only to change retention and read explanation, status and count. Enable high contrast, 200% scaling and 1366 × 768. Inspect the Activity card. | Label, four options, explanation, statuses and count switch to French. The selector is in logical tab order with visible focus and an accessible name. Text wraps at 200% scaling. No paths, app names, browser details, report content or raw exceptions appear. |
| 72 | Retention restart, invalid settings and failures | Set 30 days, close and reopen. Inspect selection, entries, count and JSON files. Edit a disposable `settings.json` to an invalid `activityRetentionDays` and reopen. Make a disposable settings or history file read-only/unwritable and change retention. Inspect status and files. | Restart keeps 30 days and excludes old records consistently. Invalid settings fall back safely to default without crashing or clearing history. Settings failure keeps the previous selection/history and shows the localized error without success. Prune failure after settings save keeps displayed history and shows the localized error without raw paths or success. Clear history remains available. |
| 73 | Rapid language/retention changes, stale completions and restart agreement | With disposable history older than 7, 10 and 40 days, change retention 7 then quickly to 30 and switch language. Try another retention change during a slow save. Close and reopen. Inspect selections, entries, count and JSON files. Clear history and export a diagnostic summary. | Language switches immediately. Selector shows the last requested retention. Settled files have the current complete language/retention pair, and entries match the latest policy. Records removed by an earlier shorter limit are not restored by a wider limit. Older completions do not restore old state. After Clear and export, the report activity count matches the displayed count. |
| 74 | Language save failure, not-saved error and later repair | Make disposable settings read-only/unwritable. Switch to French and inspect status, `settings.json`, retention and history. Restore write access, change retention, inspect language status and full `settings.json`. Restart and inspect the language. | UI switches to French immediately. On failure, French stays for this session, a localized error says it was not saved, no success or raw path appears, `settings.json` keeps the old language and retention/history are unchanged by the attempt. After write access returns, a successful retention save persists French with retention and clears the error. Restart keeps French and retention. Superseded failures do not show stale errors or revert newer choices. |

## 5. Browser cache guidance (checks 62–65)

Use a disposable VM with disposable browser profiles for Edge, Chrome and Firefox.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 62 | Native browser cache guidance and user controls | On Browsers, review each browser card. Follow the card's menu, shortcut or copied internal address in that browser. Select only cached images/files (Edge/Chrome) or Temporary cached files and pages only (Firefox), then click the browser's Clear/Delete button yourself. | Each card shows its native cache-control path and fixed address. LaptopCare does not open/close a browser, inspect profiles, detect activity, estimate cache size or clear data. The user performs every browser step. No cleanup completion is claimed. |
| 63 | Cache versus personal data, no guaranteed space or speed | Review cache guidance and data distinctions in English against the browser dialog. Leave cookies, site data, history, downloads, passwords, autofill and other categories unchecked for cache-only steps. Observe a page load. | Text distinguishes cache from cookies/site data, history, downloads, passwords, form data, bookmarks and settings. It does not recommend clearing unrelated categories. It says clearing cache may temporarily slow page loads and does not guarantee recovered space. LaptopCare makes no cleanup or savings claim. |
| 64 | Fixed clipboard destinations, failure and privacy | Press each extension/cache Copy button. Paste into the matching browser. Lock or make the clipboard unavailable and press Copy again. Inspect Activity history, `activity.json`, `settings.json` and browser profiles. | Only `edge://extensions`, `edge://settings/clearBrowserData`, `chrome://extensions`, `chrome://settings/clearBrowserData`, `about:addons` and `about:preferences#privacy` are copied. They open the matching control or need manual pasting. No web URL, executable or command line launches. Clipboard failure shows the manual-copy message. No browser detail, address or history event is saved. |
| 65 | Browser guidance French, keyboard, accessibility and narrow window | Switch to French. Use keyboard only to reach and read every guidance/copy control. Enable high contrast, 200% scaling and 1366 × 768. Confirm no network or profile access is needed. | Cache steps, distinctions, slowdown/no-guarantee wording, menus and labels switch to French. Controls are reachable with visible focus and accessible copy-button names that include the address. Long text wraps or scrolls readably. Guidance remains offline and touches no browser profile. |

## 6. Duplicate review: plan, revalidation and Explorer handoff (checks 45–61)

Use disposable duplicate folders.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 45 | Proposal and keep-one invariant | Run Find duplicates on two or more groups. Mark copies and try to mark every copy in a group. Use Clear proposed candidates. | No copy starts selected and no original is marked. Text says it is only a proposal and nothing was recycled, deleted or changed. Proposed count and logical size (not guaranteed recoverable) update. The last unselected copy cannot be marked and an explanation appears. Deselect and clear work. No recycle/delete control exists and no file changes. |
| 46 | Proposal invalidation and stale rows | After marking candidates, change folder, exclusions, start another scan or run Find duplicates again. | Previous plan and selections clear on scope/exclusion/result changes. No stale selection attaches to a new result. After rerun, every copy starts unselected. |
| 47 | Partial and cancelled results are review-only | Add a candidate with no identity or deny access so the result is Partial. Also cancel a duplicate search. Review the plan area. | Confirmed groups remain reviewable, but marking is unavailable and the page explains that a complete duplicate search is required. Check boxes are disabled and selections do not change. |
| 48 | Proposal privacy and no filesystem change | Mark and clear candidates. Inspect Activity history, `activity.json`, `settings.json`, Recycle Bin and file modification times. | No paths, hashes, selections or plan data appear in history or saved files. Reviewing or marking adds no history record. No file is recycled, deleted, modified or moved. No elevation, network or background process. |
| 49 | Proposal French and accessibility | Switch to French. Use keyboard only to reach and toggle proposal check boxes. Enable high contrast, 200% scaling and 1366 × 768. | Heading, notice, explanation, policy, summary, rejection message, clear button and column header switch to French. Check boxes have accessible names that include the file path, are keyboard-operable with visible focus and layout stays usable. |
| 50 | Explicit read-only proposal check | Run Find duplicates, mark a candidate and review the Read-only proposal check guidance. Press Check proposal (read-only). | No check starts automatically. Button is unavailable with no candidate. Guidance says it reopens proposed candidates and one unselected copy, compares fresh bytes, does not reuse discovery hashes, is point-in-time only, does not permit recycling and does not guarantee later changes. No recycle/delete control and no file changes. |
| 51 | Passing check and later change | Mark one candidate and run the check. Modify the candidate or an unselected copy (same length). Run the check again. | First check shows Passed with per-group text and unchanged selections. After the change it shows Failed with changed/replaced or content-mismatch reason and keeps selections unchanged. No original or replacement keeper is chosen. |
| 52 | Missing, unreadable, unsafe and comparison failures | Delete a proposed candidate or an unselected copy. Deny read access to one copy. Replace a copy with a link/placeholder. If reproducible, test a result with no usable comparison copy. | Each case fails conservatively with a clear reason and failed role. Missing, unreadable and unsafe cases are distinct. Other affected groups may still be checked. No selection changes automatically. |
| 53 | Check cancellation, overlap, close and handle release | Start a check on a larger set and press Cancel check. Try a scan, duplicate search or second check during the run. Close the window during a check. After a completed or cancelled check, delete or rename the tested files. | Cancelled is distinct from Passed and lists passed, failed, cancelled and skipped groups accurately. Overlapping operations are rejected and UI stays responsive. No stale result after close. Handles are released so files can be deleted or renamed. |
| 54 | Check invalidation | Run a passing check, then change selection, clear candidates, change folder/exclusions, start a scan or run Find duplicates again. | Stored result and per-group text disappear immediately when state changes. No old result or selection is reused after rerun. |
| 55 | Revalidation French, accessibility and privacy | Switch to French. Use keyboard only to start and cancel a check. Enable high contrast and 200% scaling on 1366 × 768. Inspect history, saved files, Recycle Bin and timestamps. | All check text switches to French. Controls are reachable with visible focus and accessible names. No paths, hashes, selections or results are saved or added to history. No activity record is added by the check. No file is recycled, deleted, modified or moved. |
| 56 | Check locks editing | Mark candidates in a complete plan. Start a check and try to toggle a box, deselect a candidate and use Clear proposed candidates. Let one check pass, one fail and cancel one. | While running, all proposal boxes and Clear are disabled and attempted edits do not change effective state or selections. After passed, failed or cancelled, editing works again. No stale result attaches to a changed selection. |
| 57 | Explorer handoff guidance and focused row | Run Find duplicates on two identical copies. Mark one as proposed, select the other and review Show in Explorer guidance, target and result. Repeat with the proposed row selected. | Guidance distinguishes the focused row, proposed candidates and the copy sent to Explorer. It says proposals and passed checks perform no cleanup, Explorer is controlled by the user and Windows, and LaptopCare does not observe, verify or undo it. Explorer opens only with the focused row selected. Proposals are unchanged. |
| 58 | Explorer handoff failure and manual guidance | Select a duplicate row, make its file missing or replace it with a link, then use Show in Explorer. Also try when Windows blocks Explorer. | Structured error category with manual guidance to open File Explorer and navigate manually. No shell command or interpolated path appears. Proposals and summary do not change. |
| 59 | Explorer handoff privacy, French and accessibility | Use Show in Explorer on duplicate rows, including a failed handoff. Inspect history and saved files. Switch to French. Use keyboard only, high contrast and 200% scaling on 1366 × 768. | No path, hash, selection, check result or handoff detail is saved or added to history. Guidance, accessible name, target, success, failure category and manual guidance switch to French. Controls are keyboard-reachable with visible focus and readable at scaling. |
| 60 | Delayed handoff, focus change and overlap | Select a duplicate row and press Show in Explorer. While it is slow, select another row and press again. Try scan Show in Explorer. Change folder, exclusions or run Find duplicates before it finishes. | Only the first submitted copy is requested. Overlapping attempts are rejected without changing target or status. After scope/result changes the old completion does not restore status or attach to new results. Success names the submitted copy. Proposals and check results stay unchanged. |
| 61 | Delayed failure, close and privacy after focus change | Start a duplicate Show in Explorer request, move focus and let it fail (make the submitted file missing first). Repeat and close the window before it finishes. Inspect history and saved files. | Delayed failure shows the structured category and manual guidance without changing proposals. Closing during a pending request causes no stale status, command re-enable, crash or history record. Local status clearing is not described as cancelling or undoing the submitted request. |

## 7. Installed software inventory and handoff (checks 34–44)

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 34 | Explicit listing and read-only boundary | On Apps and memory, review the explanation and press List installed applications. | Nothing starts on page open. Text explains registry sources, missing apps and read-only behaviour. No uninstall, delete, registry-write or selection-for-action control. |
| 35 | Sources, scopes, views and metadata | List installed applications on a VM with test apps. Compare with Windows Settings. Check rows with missing fields and per-user/per-machine copies. | All-user and current-user scopes and 64/32-bit views appear with labels. Identical view aliases are not duplicated. Per-user and per-machine copies stay distinct. Missing fields read Unknown, not blank or zero. |
| 36 | Registry size estimates | Inspect columns and notes. | Size is labelled as an installer registry estimate. No guaranteed-reclaimable total or savings claim. Missing sizes read Unknown. |
| 37 | Failure, cancellation, overlap and close | Use a test-only restricted key/policy to deny one uninstall entry. Cancel a listing. Start another and close the window during it. | Access failure is isolated, other apps stay visible, outcome is Partial and the skipped entry/source is shown. Cancellation is distinct and incomplete. No overlap or stale overwrite. UI stays responsive and the process closes cleanly. |
| 38 | Installed apps French and accessibility | Switch to French. Use keyboard only, high contrast, 200% scaling and 1366 × 768. Sort columns. | Headings, notes, outcome, summary, skip reasons and headers switch to French. Controls and grid are keyboard-reachable with visible focus and accessible names. Sorting works without changing data. |
| 39 | Installed apps privacy and network | List apps. Inspect Activity history, saved files, network activity and Task Manager. Note missing Store/MSIX or portable apps. | No app names, registry keys, dates or sizes are saved or added to history. No network, telemetry, elevation prompt, background updater or process. Coverage gaps match documented source limits. |
| 40 | Installed apps handoff and ownership | Review the **Uninstall apps in Windows** action and inventory note. Press **Open Windows Installed apps**. Compare an inventory row with Settings without uninstalling. | Settings does not open on load, listing or selection. Text says Windows owns selection/confirmation/uninstall, LaptopCare cannot verify completion or measure recovered space, there is usually no general undo and a registry row may not match a Settings entry. Only the generic action exists, with no per-row uninstall control. Windows Settings opens at Installed apps. |
| 41 | Handoff failure and offline steps | Block or disable the Installed apps Settings page with test-only policy or a disabled handler. Press the handoff. Review result and manual steps. | Structured outcome and error category shown without crash or misleading success. Offline Settings steps remain visible. LaptopCare launches no uninstall command, registry uninstall value or elevated process. |
| 42 | Handoff French and accessibility | Switch to French. Use keyboard only, high contrast, 200% scaling and 1366 × 768 on Apps and memory. | Action title, description, button, steps, inventory note and failure message switch to French. Controls are reachable with visible focus and accessible names. Layout stays usable. |
| 43 | Handoff privacy | Trigger the handoff (use a dummy or unavailable Settings page). Inspect Activity history, `activity.json` and processes. | History records only the generic action and outcome. No app names, registry keys, inventory metadata, URI or command line are saved. Inventory adds no history. No extra network, telemetry, background process or elevation occurs. |
| 44 | Completion and recovered space are not verified | After opening Settings through LaptopCare, uninstall a dummy app in Windows (or cancel). Return to LaptopCare and inspect state and history. | LaptopCare makes no claim that uninstall completed or space was recovered. History keeps only the handoff outcome. Checks 34–39 still apply. |

## 8. Folder analysis and duplicate discovery (checks 16–33)

Use disposable folders and synthetic files only.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 16 | Folder scope preview and explicit scan | On Storage and cleanup, choose a normal folder in your own files. Review scope and exclusions, then press Start scan. | No scan starts on page open or after folder pick. Scope and exclusions are visible before scanning. Scan starts only on request. |
| 17 | Unsafe roots rejected | Try a network path, removable drive, `C:\Windows`, `C:\Program Files`, a junction/symlink folder and a cloud-only placeholder folder. | Scope is rejected with the matching message and no enumeration starts. |
| 18 | Reparse points and cloud placeholders | Create a junction loop and a symlink in a scanned folder. Add an offline/cloud-only placeholder without downloading it. Scan. | Junction, symlink and placeholder appear in skipped items with reasons. Scan terminates and does not hydrate the cloud file. |
| 19 | Permission and changing-file errors | Deny read access to one subfolder/file. Rename or change a file during a scan. | Other files stay listed. Outcome is Partial. Skipped reasons are shown. No crash. |
| 20 | Cancel, restart and close | Start a large scan, cancel, start another, then close the window during a scan. | Cancelled is clearly distinct. No overlapping scans. Stale results never overwrite newer ones. Process closes without lingering workers. |
| 21 | Hard links, sparse files, Unicode, long paths | Scan a folder with hard links, a sparse file, Unicode names, a path longer than 260 characters and a file with unreadable allocated size. | Hard links counted once by volume/file ID. Logical and allocated sizes shown separately with Unknown where unavailable. Totals explanation visible. No crash. |
| 22 | Filters, sorting and age wording | Sort each column. Filter by size, extension and modification date. Try the same start and end day, 31 December 9999 as the end, reversed dates and a negative size. Clear filters. | Both endpoint dates are included. Invalid filters explain why all scanned files are shown. Sorting and valid filters update rows. Folder totals and duplicate proposals stay unchanged. Age is information only, not proof a file is safe to delete. |
| 23 | Show in Explorer and privacy | Select a scanned file, hide it with a filter and verify Show in Explorer is disabled even after clearing filters. Select a visible file and press Show in Explorer. Inspect Activity history and `activity.json`. | Explorer opens with the file selected. No shell command is used. The scanned path does not appear in history. Only a handoff message appears. |
| 24 | New screen accessibility and French | Use folder analysis with keyboard only, high contrast, 200% scaling and 1366 × 768. With Narrator, enter an invalid extension and return focus to that field. Repeat in French. | Controls are reachable with accessible names, readable and usable. Narrator announces the result count and the field exposes its validation message. Both switch to French. |
| 25 | Read-only boundary | Review Storage page and results controls. | No delete, recycle, uninstall, registry, automatic selection, maintenance queue or original marking. Duplicate discovery is read-only and requires an explicit action. |
| 26 | Child beneath junction or nested ancestor | Create junction `Allowed\Alias` to another folder and choose `Allowed\Alias\Child`. Also try a normal folder with a nested junction ancestor. | Scope is rejected with the reparse-point message before enumeration. No files from the target appear. |
| 27 | Replacement during scan and Explorer through a link | Replace a queued folder with a junction during a scan. Replace a discovered file with a link. Select a file reached through an ancestor junction for Show in Explorer. | Scan reports the changed/queued item safely and exposes no files outside scope. Show in Explorer is blocked. Invalid-file outcome is partial or inaccessible. No shell command is used. |
| 28 | Explicit duplicate search | Choose a valid folder, review the explanation and press Find duplicates. | No content is read or hashed before the action. UI states that contents are read and may take time. Same scope/exclusions are used. No automatic scan. |
| 29 | Confirmed groups and no original | Create two identical files, an empty pair, a same-size different file and a unique-size file. Run Find duplicates. | Groups show member paths, sizes and comparison status. Empty files are labelled empty. Same-size different and unique-size files are not grouped. No original, preselection, delete or recycle control. Text says equal content does not prove a copy is unnecessary. |
| 30 | Hard links and duplicate identities | Create two hard links to one file plus a separate identical copy. Run Find duplicates. | The hard link is not shown as a separate duplicate copy. The distinct copy and one link/file are grouped. No guaranteed savings claim. |
| 31 | Duplicate safety with links and placeholders | Put a junction ancestor and an offline/cloud-only placeholder in scope. Replace a file during the search. | Links are rejected or skipped with reasons and no outside files are read. No placeholder is downloaded. A replaced/changing file is skipped with ChangedDuringScan and the result is partial or inaccessible. |
| 32 | Duplicate failures and cancellation | Deny read access to one candidate. Search several candidates and cancel. Start another search. | Access failure is isolated and reported as skipped. Cancelled is distinct and incomplete. No overlap or stale UI result. Handles are released so files can be deleted afterwards. |
| 33 | Duplicate Show in Explorer, privacy and French | Select a confirmed member and use Show in Explorer. Inspect history and `activity.json`. Switch to French. Use keyboard and high contrast/200% scaling. | Explorer opens with the member through the validated adapter. No scanned path, content or hash appears in history or logs. Duplicate text switches to French and stays usable with keyboard and scaling. |

### Folder storage usage summary (checks 89–93)

Use disposable folders with nested child folders, root-level files, empty files and enough child folders to exceed the top-eight display. All checks below are **unrun**.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 89 | Keyboard access and focus | Scan a disposable folder with nested child folders and root-level files. Use Tab/Shift+Tab, arrow keys and F6 to move through Storage and cleanup and the file results grid. Switch language while the summary is visible. | The summary adds no keyboard trap or hidden focus stop. Existing scan, cancel, filter, Show in Explorer and navigation controls keep their order and focus behaviour. The summary updates from the current result without starting a scan. Detailed file results remain available. |
| 90 | Screen-reader text and honest states | With a screen reader, read the summary heading, introductory notes, total, each group row and each bar. Repeat with an empty folder, zero-byte files, a partial scan, a cancelled scan and an inaccessible result. | The screen reader reads the observed logical size label, grouping rule, denominator note, counting note, total, row label, readable size and percentage. Each bar has an accessible name that states the label, observed logical size and percentage of the current scan result. Empty, zero-byte, partial, cancelled and inaccessible states are announced honestly; skipped or excluded items are not estimated. Detailed results remain reachable. |
| 91 | High contrast and colour independence | Enable a Windows high-contrast theme. Scan a folder with several child folders and root-level files. Review the summary, bars, totals and partial or skipped notes. | Text, bars, headings and cards use readable system colours. No value, percentage, grouping or state relies on colour alone. Bar values are also written as readable size and percentage text. Focus remains visible. No cleanup, reclaimable-space or duplicate-savings claim appears. |
| 92 | French layout and labels | Switch to French. Scan a folder with several child folders and root-level files. Review the heading, notes, total, rows, percentages, Other folders bucket and accessible names. | Heading, notes, labels, Other folders and root-level file labels, totals, percentages and accessible names switch to French. Decimal percentages use French formatting. Long folder names wrap without clipping. Detailed results and existing controls remain localised and usable. |
| 93 | 200% scaling, narrow window and long names | Use a 1366 × 768 display at 200% scaling and shrink the window to its minimum. Scan a folder with more than eight child folders, root-level files, long or Unicode child folder names and zero-byte files. Review the summary and file results. | The summary shows at most eight largest child folders, an Other folders bucket for the remainder and root-level files separately. Rows and notes wrap and scroll without horizontal clipping or unreachable controls. Percentages sum to the represented logical bytes of the current result, not drive capacity. Values stay readable and no control overlaps. |

### Outcome messages (checks 94–97)

All checks below are **unrun**. Use a disposable Windows account and restore the changed permissions afterwards.

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 94 | Launch that cannot be recorded | Deny write access to `%LOCALAPPDATA%\LaptopCare`. Open a Settings page and Task Manager from LaptopCare. Block Task Manager by policy and try again. Restore access and repeat. | Each launch result is the same as with a working history. A separate warning says the result was not added to Activity history. It does not suggest repeating the launch or claim cleanup. It disappears after the next recorded launch. |
| 95 | Clear history failure and retry | With entries shown, deny write access to the history file and press Clear history. Restore access and press it again. | The first attempt says history could not be cleared and keeps the entries. The second clears them and replaces the message. No path or exception text appears. |
| 96 | Screen-reader announcements | With Narrator on, open a tool, copy a browser address twice, save and cancel a diagnostic report, change retention and use Show in Explorer. Switch language with a status visible. | Each outcome is read once without moving focus. The recording warning is read as well as the launch result. Progress updates are not read repeatedly. |
| 97 | Manual browser fallback by keyboard | In English and French, make the clipboard unavailable. Press Copy on the last browser card with the keyboard, then follow the message. Repeat with high contrast, 200% scaling and the narrowest window. | The message appears on that card. Shift+Tab reaches the matching address, Ctrl+A selects it and Ctrl+C copies it once the clipboard is free. Text wraps without clipping. |

## 9. Dashboard, settings and general UI (checks 1–15)

| ID | Check | Steps | Pass criteria |
|---|---|---|---|
| 1 | Standard account offline | Disconnect network. Sign in as a standard user and start LaptopCare. | Dashboard loads without elevation or network prompts. Drives and memory show real values. Actions open Windows destinations. |
| 2 | Inaccessible or unavailable drive | Use a VM with a second fixed VHD offline or access-denied. | Other drives and memory remain visible. Missing drive values read Unknown or a capacity note, not zero. |
| 3 | Repeated refresh, cancel and close | Press Quick Scan repeatedly. Cancel mid-scan, retry and close during another scan. Repeat on Apps and memory during a process refresh. | The window stays responsive. Cancellation keeps the previous Quick Scan results and prevents another scan until the reader returns. No stale update, crash or lingering process after close. |
| 4 | Missing or policy-blocked tool | On a test VM, rename or block `cleanmgr.exe`/`taskmgr.exe` with software restriction policy. | Action shows manual steps, keeps the error category and records the accurate outcome in history. |
| 5 | Unsupported target or bad input | Covered by automated portable and Windows tests with undefined enum values. Optionally inspect that no such action reaches a launcher. | Rejected before process creation. No history entry for invalid actions. |
| 6 | French locale | Switch display language to French. Also start Windows with French UI on a fresh profile. | Visible strings, errors and steps are French. Layout stays usable. Restart keeps the choice. English fallback for other languages. |
| 7 | Corrupt preferences | Replace `%LOCALAPPDATA%\LaptopCare\settings.json` with invalid JSON and start. | App starts with defaults. Saving language creates a `.corrupt` backup and a valid file. |
| 8 | Settings window opens | Press **Open Storage settings**, then close Settings. | History shows “Opened Windows Settings”. Nothing claims cleanup was done or verified. |
| 9 | Recycle Bin and Disk Cleanup | Open both from Storage. | Recycle Bin and Disk Cleanup open. Ctrl+Shift+Esc opens Task Manager as fallback. |
| 10 | Clipboard unavailable | Lock the clipboard with another process and press Copy on a browser address. | Message says copying failed and asks for manual copy. No crash. |
| 11 | Memory trend and top processes | Open Apps and memory, wait for samples, start/close an app and press Refresh top processes. Cancel a refresh, retry, then leave and immediately return during a refresh. | Trend updates while visible and stops when hidden. Processes show working set with the not-additive note. Unreadable processes are skipped. A cancelled refresh cannot repopulate the list. A new refresh works once the previous read ends. |
| 12 | Keyboard and accessibility | Navigate with Tab/Shift+Tab/arrows/Enter. Enable high contrast, 200% scaling and a 1366 × 768 display. | All controls reachable in logical order with visible focus and accessible names. Text readable in high contrast. Layout fits. |
| 13 | Portable ZIP with spaces on clean Windows | Copy the ZIP to `C:\Temp Folder\Laptop Care\`, extract and start `LaptopCare.exe` without .NET 10 installed. | App starts with no runtime prompt. Data is written under `%LOCALAPPDATA%\LaptopCare`. |
| 14 | History and clear | Run actions, close and reopen the app, then Clear history. | History persists between runs with accurate outcomes. Clear empties the list and file. |
| 15 | Untrusted file content | Inspect `activity.json` and `settings.json`. | Only documented redacted fields are present. No paths, URIs or command lines. |

## Results template (paste into a PR or issue)

```markdown
## Manual release check results

- Tester:
- Date:
- Source commit:
- Artefact(s) and SHA-256:
- VM image / Windows build:
- Account type: standard local user (not administrator)
- Network: offline
- Build: installer / portable ZIP (state which)
- Overall result: PASS / FAIL / BLOCKED

### Release blockers (highest risk first)

| Check | Result (Pass/Fail/Blocked) | Notes or evidence |
|---|---|---|
| 84 Clean standard-account install | | |
| 85 Upgrade and reinstallation | | |
| 86 Running-app prompt | | |
| 87 Uninstall ownership and data preservation | | |
| 88 Non-ASCII path, provenance, unsigned/SmartScreen, runtime update | | |
| 86 Unattended refusal (repeat) | | |
| 80 Clean extraction, checksum, launch without .NET | | |
| 81 Package provenance and unsigned labelling | | |
| 82 Tamper detection | | |
| 83 Distribution limits and runtime update | | |

### Full checklist

| Check | Result (Pass/Fail/Blocked) | Notes |
|---|---|---|
| 1–5 Dashboard, drives, scan, tool failure, invalid input | | |
| 6–15 French, corrupt settings, Clipboard, memory, accessibility, ZIP, history, privacy | | |
| 16–25 Folder analysis, safety, links, filters, privacy, accessibility | | |
| 26–33 Duplicate discovery, links, failures, French, privacy | | |
| 34–44 Installed software inventory and Installed apps handoff | | |
| 45–49 Proposal plan, invalidation, partial results, privacy, accessibility | | |
| 50–56 Read-only proposal check, failures, cancellation, invalidation, editing lock | | |
| 57–61 Explorer handoff guidance, failure, privacy, delayed and overlapping requests | | |
| 62–65 Browser cache guidance, clipboard, French and accessibility | | |
| 66–69 Diagnostic report save, contents, failures, French and accessibility | | |
| 70–74 Retention options, failures, rapid changes, language save failure | | |
| 75–79 Keyboard shortcuts, AZERTY, focus, high contrast, narrow window | | |
| 80–83 Portable package clean-VM checks | | |
| 84–88 Installer release-blocker checks | | |
| 89–93 Folder storage usage summary keyboard, screen reader, high contrast, French and scaling | | |
| 94–97 Outcome messages, history failures, announcements and manual browser fallback | | |

### Failed or blocked checks

- Check ID — observed result, steps to reproduce, screenshot/report path:

### Attestation

I ran the checks marked Pass on the VM, account and artefact listed above. Checks marked Blocked or not listed were not run. I did not bypass Windows security warnings.
```

Do not merge a release or tag while any priority check is **Fail** or **Blocked**. Record every result honestly, including warnings that did not block installation.
