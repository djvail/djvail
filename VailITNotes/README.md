# VailITNotes

A small, fast notes app for Windows that encrypts everything you write.

* **Encrypted.** Every note, title and history version is encrypted (AES-256-GCM). You need your
  password to open the app, and the password is never stored.
* **Auto-lock.** After a few minutes of not using it (5 by default), or when you lock Windows,
  every window hides its notes and asks for the password again.
* **Lightweight.** Native Windows controls (.NET 10 WinForms), about 3 MB on disk, one process,
  no background services.
* **Light, dark or match Windows**, switchable at any time.
* **Line numbers and column position** that you can turn on or off.
* **Quick new note**: Ctrl+N in the app, or **Ctrl+Alt+N from anywhere in Windows**. You give it a
  title and it is time-stamped automatically.
* **Find notes** by title, by text inside them, or by date (created or modified).
* **Find and replace** inside a note, with match case, whole word and regular expressions.
* **History**: earlier versions of each note are kept so you can view, copy or restore them.
* **Tabs and windows**: open many notes as tabs. Drag a tab out of the tab bar to give it its own
  window, or drop it on another window to move it there.
* **Saves automatically**, so there is no "Save changes?" prompt.

## Quick start

```powershell
# 1. Build (needs the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10)
.\scripts\Build-VailITNotes.ps1

# 2. Install for your Windows user (no admin needed): Start menu shortcut
.\scripts\Install-VailITNotes.ps1 -DesktopShortcut

# The default build needs the .NET 10 Desktop Runtime on the PC:
#   winget install Microsoft.DotNet.DesktopRuntime.10
# Or build one standalone .exe with .NET inside (about 55 MB):
.\scripts\Build-VailITNotes.ps1 -SelfContained
```

When it first starts, VailITNotes asks you to **choose a password**. Use at least 8 characters;
a short phrase works well. **If you forget the password, your notes cannot be recovered**: no one
can reset it. Use *File > Back Up Vault* now and then.

## Where things are

| What | Where |
|---|---|
| Your notes (encrypted) | `%APPDATA%\VailITNotes\notes.vault` |
| Settings (not secret) | `%APPDATA%\VailITNotes\settings.json` |
| Error log (never note text) | `%APPDATA%\VailITNotes\error.log` |
| Installed program | `%LOCALAPPDATA%\Programs\VailITNotes` |

## Documentation

1. [Using VailITNotes](docs/01-Using.md): every feature and shortcut
2. [Security](docs/02-Security.md): how the encryption and locking work, and what they do not protect against
3. [Build and install](docs/03-Build-Install.md)
4. [Editing the code](docs/04-Editing-The-Code.md): tour of the source

## Project layout

```
VailITNotes/
├─ src/VailITNotes.Core/        Encryption, the vault (SQLite), settings, find/replace logic. No UI.
├─ src/VailITNotes/             The Windows app (WinForms)
├─ tests/VailITNotes.Core.Tests Unit tests for the core (run on any OS)
├─ scripts/                     Build, install, uninstall
└─ docs/
```
