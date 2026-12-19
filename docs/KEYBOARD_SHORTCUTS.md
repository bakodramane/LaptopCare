# Keyboard shortcuts

LaptopCare adds a small fixed set of keyboard shortcuts for page navigation, moving focus between the navigation rail and page content, and cancelling an active read-only operation. The shortcuts reuse existing commands and never start an operation or change settings.

## Shortcuts

| Shortcut | Action | Scope and behaviour |
|---|---|---|
| `Ctrl+Page Down` | Next page | Moves to the next page in the left navigation rail and wraps from the last page to the first. |
| `Ctrl+Page Up` | Previous page | Moves to the previous page in the left navigation rail and wraps from the first page to the last. |
| `F6` | Move focus | Toggles keyboard focus between the navigation list and the first enabled focusable control in the current page content. |
| `Esc` | Cancel active read-only operation | Cancels the operation that is currently running on the selected page: Quick Scan, folder scan, duplicate search, proposal check or installed-application listing. |

The same help is shown in English and French in the **Keyboard shortcuts** card on **Activity and settings**.

## Scope and safety rules

- Shortcuts are registered as normal WPF `KeyBinding` entries on `MainWindow`. There are no global hooks, background hotkeys, low-level keyboard hooks, raw input handling or elevated input handling.
- `Ctrl+Page Down` and `Ctrl+Page Up` only change `MainViewModel.SelectedPage`. They do not start work on the newly selected page.
- `F6` moves keyboard focus only. It does not change the selected page, activate a button or alter data.
- `Esc` calls the existing cancellation command through `PageViewModel.ActiveCancellationCommand`:
  - Home: `CancelCommand`.
  - Storage and cleanup: `CancelScanCommand`, `CancelDuplicatesCommand` or `CancelRevalidationCommand`, whichever read-only operation is active.
  - Apps and memory: `CancelSoftwareCommand`.
  - Browsers and Activity and settings: no active read-only operation, so the command is unavailable.
- The shortcut is unavailable when the underlying cancel command is unavailable, and it reuses the command's existing overlap guards and cancellation behaviour.
- Cancellation keeps the established results: Quick Scan keeps the last snapshot and marks the scan cancelled; a folder scan returns its cancelled/partial result; a cancelled duplicate search is incomplete; a cancelled proposal check reports `Cancelled` and restores editing; a cancelled application listing reports `Cancelled` and does not claim a complete inventory.
- No shortcut starts a scan, changes retention, clears history, launches maintenance tools, opens Explorer, recycles files or performs cleanup.
- No shortcut writes Activity history, changes settings, changes proposal selections or changes diagnostic report redaction.

## Conflict review

### WPF controls and text editing

- `Tab` and `Shift+Tab` are not bound. Standard focus traversal remains unchanged.
- `Ctrl+C`, `Ctrl+V`, `Ctrl+X`, `Ctrl+A`, `Ctrl+Z`, `Delete`, `Enter` and `Space` are not bound. Standard text editing and selection behaviour remains unchanged.
- `Ctrl+Page Up` and `Ctrl+Page Down` are not used for caret movement or selection by WPF `TextBox`, `ComboBox`, `DatePicker` or `DataGrid` in this app. The shortcuts still work when a text control has focus; the control keeps its text and editing state.
- `F6` is not a text-editing gesture. In content it finds the first visible, enabled tab stop in visual order. If no focusable control exists, focus stays where it was.
- `Esc` is not handled by ordinary WPF `TextBox` input. A `ComboBox` drop-down or `DatePicker` popup handles `Esc` itself to close the popup; the window-level binding then applies to the main window. No button uses `IsCancel`, and the window has no default close-on-`Esc` behaviour.
- `Ctrl+Page Down` and `Ctrl+Page Up` are standard page/tab navigation gestures in several Windows applications. The middle `ScrollViewer` does not bind them, and the app has no `TabControl` that would claim them.

### French keyboards

- French AZERTY keyboards keep dedicated `Page Up` and `Page Down` keys, labelled `Pg. préc.` and `Pg. suiv.` on many models. The `Ctrl` modifier is layout-independent, and these shortcuts do not use `AltGr`, dead keys or shifted top-row characters.
- Direct page shortcuts such as `Ctrl+1` to `Ctrl+5` were deliberately not used. On AZERTY the top-row digit keys require `Shift`, and WPF keyboard gestures map virtual keys positionally, so a displayed `Ctrl+1` label can mislead French users.
- `Alt`-based shortcuts and `Ctrl+Alt` are avoided because `AltGr` is commonly mapped to `Ctrl+Alt` on French keyboards and can conflict with character input.
- The French help uses `Échap` and `Ctrl+Page vers le bas` / `Ctrl+Page vers le haut`, matching the same physical keys as the English help.

### System and common application shortcuts

- The shortcuts do not use `Alt+F4`, `Win` key combinations, `Ctrl+Shift+Esc`, `Ctrl+Esc`, `Alt+Tab`, `Ctrl+Alt+Delete` or any operating-system reserved sequence.
- `F6` is a standard Windows pane-focus convention and does not replace normal `Tab` navigation. Laptop keyboards may require `Fn+F6` or a similar manufacturer modifier to send `F6`; the in-app help cannot change firmware behaviour.
- Compact keyboards may require `Fn` to send `Page Up` or `Page Down`. They still send the same WPF keys when pressed.

## Limitations

- The shortcut set is fixed. There is no configurable keybinding system, macro support or shortcut editor.
- There is no direct numeric page jump or search shortcut.
- `Esc` targets the active read-only operation on the currently selected page. If the user navigates away while a folder scan or other operation continues, `Esc` on the new page does not cancel the hidden operation; the user can return to that page and use its Cancel control.
- `F6` focuses the first focusable control in the current page content, not a specific section. Users can continue with `Tab` or arrow keys.
- Shortcut help is text in the Activity and settings page; there is no separate shortcut dialog or overlay.
- Automated WPF tests verify registered bindings, command routing, disabled commands, text-focus preservation, active cancellation and language switching in the test host. They do not simulate physical French AZERTY hardware, high-contrast themes, display scaling or interactive screen-reader output; those remain manual checks.

## Validation

- Release build on Linux: succeeded with 0 warnings and 0 errors.
- Portable tests on Linux: 245 passed, 0 failed, 0 skipped.
- Windows CI run `50481747510` on code head `8d73eb73563fe1bc4d182df39a5c0ba720b5e840`: **passed** on Linux and Windows, including the new WPF shortcut assertions in `SmokeTests`, portable tests, Windows adapter/fixture tests, self-contained publish and ZIP upload. Details are in `docs/STATUS.md`.
- Manual checks 75–79 in [MANUAL_CHECKS.md](MANUAL_CHECKS.md) remain **blocked/unrun** because no interactive Windows desktop, VM or French AZERTY hardware was available.
