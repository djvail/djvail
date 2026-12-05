# 4. Editing the code

The UI is written in plain C# with no designer files, so every window is a single `.cs` file you
can read from top to bottom.

## 4.1 Tour of the source

| File | What it does |
|---|---|
| **Core** (`src/VailITNotes.Core`, no Windows dependencies) | |
| `Security/VaultCrypto.cs` | PBKDF2 key derivation, AES-256-GCM seal/open, `VaultKey` (the unlocked data key; wipes itself) |
| `Data/NoteVault.cs` | The SQLite vault: schema, password set-up/unlock/change, notes, search, history versions, backup. **All SQL lives here.** |
| `Data/Models.cs` | `Note`, `NoteInfo`, `NoteVersionInfo` records |
| `AppSettings.cs` | Every setting, with its default. Loaded from and saved to `settings.json` |
| `TextSearch.cs` | Find next/previous, replace, replace all, line/column maths |
| **App** (`src/VailITNotes`) | |
| `Program.cs` | Single-instance check, theme, password prompt, start-up |
| `NotesApp.cs` | The app controller: windows, opening and saving notes, history versions, locking, idle timer, global hotkey, moving tabs between windows, session restore |
| `UI/EditorForm.cs` | An editor window: menus and shortcuts, tabs, status bar, auto-save, lock and unlock |
| `UI/TabStrip.cs` | The self-drawn tab bar: reordering, drag-out, close buttons |
| `UI/NoteEditor.cs` | One open note: `PlainTextBox` (a plain-text RichTextBox) and `LineNumberGutter` |
| `UI/LockOverlay.cs` | The password screen that covers a locked window |
| `UI/Theme.cs` | Light and dark colours, and the code that applies them to any window |
| `UI/ThemedForm.cs` | Base class of every window (font, DPI, theme, dark title bar) |
| `UI/Native.cs` | The few Win32 calls (hotkey, dark title bar and scroll bars) |
| `Dialogs/*.cs` | Open, Find/Replace, History, Settings, password and text-input dialogs |

## 4.2 Edit, build, test

```powershell
dotnet test tests\VailITNotes.Core.Tests        # encryption, vault, history, find/replace, settings
dotnet run --project src\VailITNotes            # start the app
```

To try things without touching your real notes, point the app at a test vault: in
`%APPDATA%\VailITNotes\settings.json`, set `"VaultPath": "C:\\Temp\\test.vault"`, then start the
app. It asks you to create a password for the new vault. Remove the line to go back.

The core and tests build and run on Linux and macOS too. The app project also builds there (with
`EnableWindowsTargeting`), but it only runs on Windows.

## 4.3 Common changes

* **A new setting**: add a property to `AppSettings` (its initial value is the default), a control
  in `SettingsDialog` (load it in the constructor, store it in `OnOk`), and use it where needed,
  usually in `NoteEditor.ApplySettings` or `EditorForm.ApplySettings`.
* **A menu item or shortcut**: `EditorForm.BuildMenu`. `Item(text, action, keys)` already ignores
  clicks while the app is locked and shows any error in a message box.
* **Colours**: the `Theme.Dark` and `Theme.Light` tables in `UI/Theme.cs`.
* **Auto-save timing**: `EditorForm.AutoSave`. **When history versions are made**: `NotesApp.SaveEditor`
  and `NotesApp.CreateEditor`.
* **The vault format**: if you change the schema, bump `NoteVault.FormatVersion` and add an upgrade
  step in `CreateSchema` so existing vaults keep working.
