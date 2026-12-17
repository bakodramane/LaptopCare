# Manual checks (interactive Windows desktop or VM)

These checks need a Windows 11 x64 machine or VM with a interactive desktop. They are not automated on Linux. Run them against the published build (`artifacts/portable/LaptopCare.exe`) and record the result before treating the increment as verified on Windows.

Use a standard (non-administrator) account and a disposable VM where possible. Do not run these checks on a work machine whose settings you cannot change back.

| # | Scenario | Steps | Expected |
|---|---|---|---|
| 1 | Standard account offline | Disconnect network, sign in as a standard user, start LaptopCare | Dashboard loads without elevation or network prompts; drives and memory show real values; actions open Windows destinations |
| 2 | Inaccessible or unavailable drive | Use a VM with a second fixed VHD set offline or access-denied | Other drives and memory remain visible; the missing drive values read “Unknown”/capacity note, not zero |
| 3 | Repeated refresh, cancel, close | Press Quick Scan repeatedly; cancel mid-scan; close the window while the Apps and memory page is active | No overlapping jobs, no stale overwrite, no crash, no lingering `DispatcherTimer` (process ends after close) |
| 4 | Missing or policy-blocked tool | On a test VM, rename or block `cleanmgr.exe`/`taskmgr.exe` via software restriction policy | Action shows manual steps, preserves the error category, and records the accurate outcome in Activity history |
| 5 | Unsupported target / malicious input | Automated: portable and Windows tests call services with undefined enum values | Rejected before process creation; no history entry for invalid actions |
| 6 | French locale | Switch display language to Français; also start Windows with French UI language on a fresh profile | All visible strings, errors and steps are in French; layout stays usable; restart keeps the choice; English fallback for other languages |
| 7 | Corrupt preferences | Replace `%LOCALAPPDATA%\LaptopCare\settings.json` with invalid JSON, then start | App starts with defaults; saving language creates `.corrupt` backup and a valid file |
| 8 | Settings window opens | Press “Open Storage settings”, then close Settings | Activity history shows “Opened Windows Settings”; nothing claims cleanup was done or verified |
| 9 | Recycle Bin and Disk Cleanup | Open both from the Storage page | Windows Recycle Bin and Disk Cleanup open; Ctrl+Shift+Esc opens Task Manager as fallback |
| 10 | Clipboard unavailable | Lock clipboard with another process and press Copy on a browser address | Message says copying failed and asks for manual copy; no crash |
| 11 | Memory trend and top processes | Open Apps and memory, wait a few samples, start/close an app, press “Refresh top processes”, leave the page | Trend updates while visible and stops when hidden; processes show working set with the “not additive” note; errors for unreadable processes are skipped |
| 12 | Keyboard and accessibility | Navigate with Tab/Shift+Tab/arrows/Enter, enable Windows high contrast, set display scaling to 200%, use a 1366 × 768 display | All controls reachable in logical order with visible focus; accessible names present; text readable in high contrast; layout fits |
| 13 | ZIP with spaces on clean Windows x64 | Copy the ZIP to e.g. `C:\Temp Folder\Laptop Care\`, extract, start `LaptopCare.exe` on a machine without .NET 10 installed | App starts with no runtime prompt; data is written under `%LOCALAPPDATA%\LaptopCare` |
| 14 | History and clear | Run several actions, close and reopen the app, then Clear history | History persists between runs, shows accurate outcomes, clear empties the list and file |
| 15 | Untrusted file content | Inspect `activity.json` and `settings.json` | Only the documented redacted fields are present; no paths, URIs or command lines |
