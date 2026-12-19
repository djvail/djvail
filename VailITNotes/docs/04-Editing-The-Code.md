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
| `Data/NoteProps.cs` | A note's tags, pinned and archived flags (cleaning tag names, merging two PCs' changes), and `NoteTitles` (naming untitled notes by their first line) |
| `Data/NoteVault.Tags.cs` | Storing tags and flags, renaming tags, tag colours, saved searches, and feeding notes to the search |
| `Search/NoteQuery.cs` | The advanced search language: tokenizer, parser, and matching (AND/OR/NOT, phrases, regex, fields, dates) |
| `Search/NoteSearcher.cs` | Runs a query over the vault and builds the result lines with highlights |
| `AppSettings.cs` | Every setting, with its default. Loaded from and saved to `settings.json` |
| `TextSearch.cs` | Find next/previous, replace, replace all, line/column maths |
| `Data/NoteVault.Sync.cs` | The vault's sync bookkeeping: which notes are synced, their last synced version, unsent changes, conflicts, the sync key and token |
| `Sync/SyncCrypto.cs` | Sync passphrase key derivation, wrapping the sync key, encrypting notes for the service |
| `Sync/SyncContracts.cs` | The JSON messages between VailITNotes and the service |
| `Sync/SyncApiClient.cs` | HTTPS and WebSocket client for the service, with certificate pinning |
| `Sync/SyncEngine.cs` | Connect/disconnect, push and pull, applying remote changes, merging, conflicts, live updates |
| `Sync/TextMerge.cs` | Line-based three-way merge (Myers diff) and the suggested conflict resolution |
| **App** (`src/VailITNotes`) | |
| `Program.cs` | Single-instance check, theme, password prompt, start-up |
| `NotesApp.Sync.cs` | The app's reaction to sync: updating open notes, status bar messages, sync commands |
| `NotesApp.cs` | The app controller: windows, opening and saving notes, history versions, locking, idle timer, global hotkey, moving tabs between windows, session restore |
| `UI/EditorForm.cs` | An editor window: menus and shortcuts, tabs, status bar, auto-save, lock and unlock |
| `UI/TabStrip.cs` | The self-drawn tab bar: reordering, drag-out, close buttons |
| `UI/NoteEditor.cs` | One open note: `PlainTextBox` (a plain-text RichTextBox) and `LineNumberGutter` |
| `UI/LockOverlay.cs` | The password screen that covers a locked window |
| `UI/Theme.cs` | Light and dark colours, and the code that applies them to any window |
| `UI/ThemedForm.cs` | Base class of every window (font, DPI, theme, dark title bar) |
| `UI/Native.cs` | The few Win32 calls (hotkey, dark title bar and scroll bars) |
| `NotesApp.Tags.cs` | Tags, pin and archive commands, the advanced search window, replacing across notes |
| `Dialogs/*.cs` | Open, Find/Replace, History, Settings, Sync, sync conflict, password and text-input dialogs; `AdvancedSearchDialog`, `SearchBuilderDialog`, `ReplaceInNotesDialog`, `TagsDialog` |
| **Sync service** (`src/VailITNotes.SyncService`) | |
| `Program.cs` | Runs the service, or a command (`setup-code`, `fingerprint`, `devices`, `revoke`, `reset`) |
| `SyncServer.cs` | Web host, HTTPS, rate limits, the `/api/v1` endpoints and the WebSocket |
| `SyncStore.cs` | The service's SQLite database: PCs, encrypted notes and their versions |
| `CertificateManager.cs` | Loads or creates the HTTPS certificate |
| `ChangeHub.cs` | Tells connected PCs when something changed |
| `appsettings.json` / `SyncServiceOptions.cs` | The service's settings |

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
