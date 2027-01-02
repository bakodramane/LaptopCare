# Manual check results: build f0bcfaa

Results of the [manual release checks](MANUAL_CHECKS.md) for one build. They do not apply to any other build. This record authorises no signing, tag or release.

| Item | Value |
|---|---|
| Commit | `f0bcfaa234e41803ebb5e61d3754ffd7f381c67e` |
| Version | 0.1.0, unsigned |
| CI run | [52292188813](https://github.com/bakodramane/LaptopCare/actions/runs/52292188813) |
| Portable ZIP SHA-256 | `61279e7a5139358cdd79d655c63a9ef432f0a6de2a99f7195e7cd0d221151a43` |
| Installer SHA-256 | `21ef8dc0922d065a9b43d9630e73c64e312c59bcbb607eb974e674f560312f07` |
| Date | 2026-12-30 |
| Test machine | Windows 11 Pro 26H2 (OS build 26300.10251) in a Hyper-V generation 2 VM |
| Account | Standard local user |
| Network | Offline, except to install Chrome and Firefox |
| Result | 95 Pass, 2 Blocked, 0 Fail |

## Limits

- Most results are the maintainer's report of pass, without a screenshot or other saved evidence.
- Narrator was read from its speech history. The VM had no audio.
- The French AZERTY layout was used on a QWERTY keyboard.
- The VM was offline for check 88, so SmartScreen's online check was not observed.
- The cloud placeholder and the blocked tools were imitated.
- Checks 5 and 17 are Blocked. Check 5 has no manual route and relies on automated tests. The maintainer will retest check 17.

## Antivirus finding: McAfee blocks the installer

**Open.** On 2027-01-02, McAfee on the maintainer's own Windows laptop blocked and quarantined `LaptopCare-win-x64-setup.exe` when it was opened. LaptopCare was not installed.

- McAfee named the threat `ti!21EF8DC0922D`. Those 12 characters match the start of the installer's SHA-256 above, so the file was almost certainly the original CI output.
- The name gives no malware family. User reports describe `ti!` names as hash-based. McAfee's reason is unknown.
- A false alarm is likely for a new, unsigned installer, but it is not confirmed. CI runs no antivirus scan.
- Keep McAfee on. Do not restore the file or add an exclusion. Ask McAfee to [review the file](https://www.mcafee.com/support/s/article/000001921?language=en_US).
- The block may affect other McAfee users, so resolve it before any release. No check result changes, because the manual pass used a different machine.

## Check 17 retest

Use the same build and confirm its SHA-256 first. Two cases remain:

- **Removable drive:** a USB flash drive. Windows can report an external hard disk as a fixed drive, which does not test this case. A Hyper-V VM cannot normally show a flash drive as removable, so use a spare Windows 11 x64 PC with a standard account. Wait until the antivirus finding above is explained.
- **Cloud-only folder:** a real cloud folder that has not been downloaded, using a throwaway account in the VM. Reconnect the network for this case only.

For each case, record the exact message, whether Start scan stayed unavailable, and whether the cloud files stayed cloud-only.

## Results

| ID | Check | Result | Evidence |
|---|---|---|---|
| 84 | Clean standard-account per-user installation offline | Pass | Installed as standard user tester, offline, under C:\Users\tester. The maintainer confirmed on 2026-12-31 that the SHA-256 matched and no UAC prompt appeared. No screenshot. An earlier run as administrator was discarded. |
| 85 | Upgrade and reinstallation | Pass | Marker removed, data hashes unchanged, version 0.1.0, commit f0bcfaa, one uninstall entry and one shortcut (screenshot). No-auto-start process check reported by tester, not in screenshot. |
| 86 | Running-app prompt during install and uninstall | Pass | Marker survived attempts while app open; unattended exit 0 after close (screenshot). Prompts and non-zero exit while open reported by tester, not in screenshot. |
| 87 | Uninstall ownership and data preservation | Pass | After uninstall: folder, shortcut and entry gone (False False 0); settings, history and report hashes unchanged; no other files changed in Documents, Desktop, Downloads (screenshot). |
| 88 | Non-ASCII path, provenance, unsigned build, SmartScreen and update responsibility | Pass | Non-ASCII path install and upgrade exit 0, payload checksums bad: 0, both files NotSigned, uninstall removed folder. Marked setup copy (ZoneId=3) showed no warning; VM offline, so online SmartScreen not observed. Readme claims checked in the downloaded ZIP by Claude. |
| 80 | Clean-Windows extraction, checksum and launch without .NET | Pass | Tester reported all steps A-E matched: no dotnet, sidecar and payload hashes good, launched offline from a path with spaces, reopened, nothing written to its folder. No screenshot. |
| 81 | Package contents, provenance and unsigned labelling | Pass | Manifest 0.1.0, f0bcfaa, win-x64, Release, SDK 10.0.405, runtimes 10.0.16 match runtimeconfig; no forbidden files or build paths; required files present; NotSigned (screenshots). Tester saw no publisher claim in the app. |
| 82 | Missing or tampered payload is detected | Pass | Fresh copy bad: 0; changed byte, deleted file and altered checksum line gave bad: 1, 2, 3; wrong sidecar hash and altered ZIP gave False; new extraction bad: 0 (screenshot). |
| 83 | Distribution limits and runtime-update responsibility | Pass | No releases or tags; docs state unsigned and rebuild needed for runtime updates (checked by Claude); tester moved the extracted folder and the app started. |
| 75 | Keyboard-only page navigation, focus and help | Pass | Tester reported all keyboard navigation, focus and help steps passed. No screenshot. |
| 76 | Active-operation cancellation with Esc and idle behaviour | Pass | Tester reported Esc behaviour passed. Refresh top processes and List installed applications finished before Esc could be pressed, so Esc was not exercised on them. No screenshot. |
| 77 | French keyboard layout and shortcut help | Pass | French AZERTY layout set in the VM; physical keyboard is QWERTY, so a physical AZERTY keyboard was not tested. Tester reported all steps passed. |
| 78 | Visible focus and high contrast | Pass | Night sky contrast theme in the VM, English and French. Tester reported it passed. No screenshot. |
| 79 | Narrow window, 200% scaling and shortcut preservation | Pass | 1366x768 at 200% scaling, minimum window. Tester reported it passed. No screenshot. |
| 89 | Keyboard access and focus | Pass | Keyboard only at 200% scaling. Tester reported it passed. No screenshot. |
| 90 | Screen-reader text and honest states | Pass | Checked from Narrator speech history text; the VM had no audio, so nothing was heard. Tester reported it passed. |
| 91 | High contrast and colour independence | Pass | Night sky contrast, 200% scaling. Tester reported pass. No screenshot. |
| 92 | French layout and labels | Pass | French layout and labels. Tester reported pass. No screenshot. |
| 93 | 200% scaling, narrow window and long names | Pass | Minimum window at 200% scaling with long names. Tester reported pass. No screenshot. |
| 94 | Launch that cannot be recorded | Pass | History folder write-denied; Task Manager block imitated with an IFEO debugger entry, then removed. Tester reported pass. |
| 95 | Clear history failure and retry | Pass | History folder write-denied, then restored. Tester reported pass. |
| 96 | Screen-reader announcements | Pass | Checked from Narrator speech history text; no audio in the VM. Tester reported pass. |
| 97 | Manual browser fallback by keyboard | Pass | Clipboard held by a second PowerShell process. Tester reported pass. |
| 1 | Standard account offline | Pass | Tester reported pass. No screenshot. |
| 2 | Inaccessible or unavailable drive | Pass | Tester reported pass. No screenshot. |
| 3 | Repeated refresh, cancel and close | Pass | Tester reported pass. No screenshot. |
| 4 | Missing or policy-blocked tool | Pass | Tester reported pass. Policy block imitated with an IFEO debugger entry, then removed. No screenshot. |
| 5 | Unsupported target or bad input | Blocked | No manual way to inject an invalid action. Covered by automated tests, which passed in the candidate record. |
| 6 | French locale | Pass | Tester reported pass. The maintainer confirmed on 2026-12-31 that LaptopCare was also started under French Windows on a fresh profile. No screenshot. |
| 7 | Corrupt preferences | Pass | Tester reported pass. No screenshot. |
| 8 | Settings window opens | Pass | Tester reported pass. No screenshot. |
| 9 | Recycle Bin and Disk Cleanup | Pass | Tester reported pass. No screenshot. |
| 10 | Clipboard unavailable | Pass | Covered by the check 97 run (clipboard held by another process). |
| 11 | Memory trend and top processes | Pass | Tester reported pass. No screenshot. |
| 12 | Keyboard and accessibility | Pass | Tester reported pass. No screenshot. |
| 13 | Portable ZIP with spaces on clean Windows | Pass | Tester reported pass. No screenshot. |
| 14 | History and clear | Pass | Tester reported pass. No screenshot. |
| 15 | Untrusted file content | Pass | Tester reported pass. No screenshot. |
| 16 | Folder scope preview and explicit scan | Pass | Tester reported pass. No screenshot. |
| 17 | Unsafe roots rejected | Blocked | Network share, C:\Windows, Program Files and junction cases reported passing. Removable drive and real cloud folder not available in the VM, so not tested. |
| 18 | Reparse points and cloud placeholders | Pass | Cloud placeholder imitated with the offline file attribute. Tester reported pass. |
| 19 | Permission and changing-file errors | Pass | Tester reported pass. No screenshot. |
| 20 | Cancel, restart and close | Pass | Tester reported pass. No screenshot. |
| 21 | Hard links, sparse files, Unicode, long paths | Pass | A file with unreadable allocated size was not produced. Tester reported pass. |
| 22 | Filters, sorting and age wording | Pass | Tester reported pass. No screenshot. |
| 23 | Show in Explorer and privacy | Pass | Tester reported pass. No screenshot. |
| 24 | New screen accessibility and French | Pass | Tester reported pass. Checked from Narrator speech history; no audio in the VM. No screenshot. |
| 25 | Read-only boundary | Pass | Tester reported pass. No screenshot. |
| 26 | Child beneath junction or nested ancestor | Pass | Tester reported pass. No screenshot. |
| 27 | Replacement during scan and Explorer through a link | Pass | Tester reported pass. No screenshot. |
| 28 | Explicit duplicate search | Pass | Tester reported pass. No screenshot. |
| 29 | Confirmed groups and no original | Pass | Tester reported pass. No screenshot. |
| 30 | Hard links and duplicate identities | Pass | Tester reported pass. No screenshot. |
| 31 | Duplicate safety with links and placeholders | Pass | Tester reported pass. No screenshot. |
| 32 | Duplicate failures and cancellation | Pass | Tester reported pass. No screenshot. |
| 33 | Duplicate Show in Explorer, privacy and French | Pass | Tester reported pass. No screenshot. |
| 34 | Explicit listing and read-only boundary | Pass | Tester reported pass. No screenshot. |
| 35 | Sources, scopes, views and metadata | Pass | Tester reported pass. No screenshot. |
| 36 | Registry size estimates | Pass | Tester reported pass. No screenshot. |
| 37 | Failure, cancellation, overlap and close | Pass | Tester reported pass. No screenshot. |
| 38 | Installed apps French and accessibility | Pass | Tester reported pass. No screenshot. |
| 39 | Installed apps privacy and network | Pass | Tester reported pass. No screenshot. |
| 40 | Installed apps handoff and ownership | Pass | Tester reported pass. No screenshot. |
| 41 | Handoff failure and offline steps | Pass | Installed apps page hidden by test policy; tester reported LaptopCare showed a failure. No screenshot. |
| 42 | Handoff French and accessibility | Pass | Tester reported pass. No screenshot. |
| 43 | Handoff privacy | Pass | Tester reported pass. No screenshot. |
| 44 | Completion and recovered space are not verified | Pass | Tester reported pass. No screenshot. |
| 45 | Proposal and keep-one invariant | Pass | Tester reported pass. No screenshot. |
| 46 | Proposal invalidation and stale rows | Pass | Tester reported pass. No screenshot. |
| 47 | Partial and cancelled results are review-only | Pass | Tester reported pass. No screenshot. |
| 48 | Proposal privacy and no filesystem change | Pass | Tester reported pass. No screenshot. |
| 49 | Proposal French and accessibility | Pass | Tester reported pass. No screenshot. |
| 50 | Explicit read-only proposal check | Pass | Tester reported pass. No screenshot. |
| 51 | Passing check and later change | Pass | Tester reported pass. No screenshot. |
| 52 | Missing, unreadable, unsafe and comparison failures | Pass | Tester reported pass. The optional no-usable-comparison-copy case was not separately reported. No screenshot. |
| 53 | Check cancellation, overlap, close and handle release | Pass | Tester reported pass. No screenshot. |
| 54 | Check invalidation | Pass | Tester reported pass. No screenshot. |
| 55 | Revalidation French, accessibility and privacy | Pass | Tester reported pass. No screenshot. |
| 56 | Check locks editing | Pass | Tester reported pass. No screenshot. |
| 57 | Explorer handoff guidance and focused row | Pass | Tester reported pass. No screenshot. |
| 58 | Explorer handoff failure and manual guidance | Pass | Tester reported pass. No screenshot. |
| 59 | Explorer handoff privacy, French and accessibility | Pass | Tester reported pass. No screenshot. |
| 60 | Delayed handoff, focus change and overlap | Pass | Tester reported pass. Tester confirmed the request was caught while still in progress. No screenshot. |
| 61 | Delayed failure, close and privacy after focus change | Pass | Tester reported pass. Tester confirmed the request was caught while still in progress. No screenshot. |
| 62 | Native browser cache guidance and user controls | Pass | Edge, Chrome and Firefox in the VM. Tester reported pass. Browser versions not recorded. |
| 63 | Cache versus personal data, no guaranteed space or speed | Pass | Edge, Chrome and Firefox in the VM. Tester reported pass. Browser versions not recorded. |
| 64 | Fixed clipboard destinations, failure and privacy | Pass | Edge, Chrome and Firefox in the VM. Tester reported pass. Browser versions not recorded. |
| 65 | Browser guidance French, keyboard, accessibility and narrow window | Pass | Edge, Chrome and Firefox in the VM. Tester reported pass. Browser versions not recorded. |
| 66 | Real Save dialog, cancel and overwrite confirmation | Pass | Tester reported pass. No screenshot. |
| 67 | Open exported report, contents, privacy and claims | Pass | Tester reported pass. No screenshot. |
| 68 | Report access denial, write failure and overwrite safety | Pass | Tester reported pass. No screenshot. |
| 69 | Report French, keyboard, high contrast and narrow window | Pass | Tester reported pass. No screenshot. |
| 70 | Retention options and explanations | Pass | Tester reported pass. Exact-cutoff record not tested by hand (automated tests cover it). No screenshot. |
| 71 | Retention French, keyboard, high contrast and narrow window | Pass | Tester reported pass. No screenshot. |
| 72 | Retention restart, invalid settings and failures | Pass | Tester reported pass. No screenshot. |
| 73 | Rapid language/retention changes, stale completions and restart agreement | Pass | Tester reported pass. A slow save could not be forced; rapid changes only. No screenshot. |
| 74 | Language save failure, not-saved error and later repair | Pass | Tester reported pass. No screenshot. |
