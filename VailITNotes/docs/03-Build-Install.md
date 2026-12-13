# 3. Build and install

## 3.1 What you need

* Windows 10 (1809 or later) or Windows 11, 64-bit.
* To build: the **.NET 10 SDK**. Install it with `winget install Microsoft.DotNet.SDK.10`
  (Visual Studio 2022 17.14+ or 2026 includes it).
* To run the default (small) build: the **.NET 10 Desktop Runtime**
  (`winget install Microsoft.DotNet.DesktopRuntime.10`). If it is missing, Windows shows a message
  with a download link the first time you start the app.

## 3.2 Build

From the `VailITNotes` folder, in PowerShell:

```powershell
.\scripts\Build-VailITNotes.ps1               # about 3 MB folder, needs the Desktop Runtime
.\scripts\Build-VailITNotes.ps1 -SelfContained # one ~55 MB .exe, needs nothing else
.\scripts\Build-VailITNotes.ps1 -RunTests      # run the unit tests first
```

The result goes in `publish\`. You can run `publish\VailITNotes.exe` straight from there, or copy
the folder anywhere you like, such as a USB stick. Notes are always stored in
`%APPDATA%\VailITNotes`, not next to the .exe.

Without the script:

```powershell
dotnet publish src\VailITNotes\VailITNotes.csproj -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o publish
```

In Visual Studio, open `VailITNotes.sln`, set **VailITNotes** as the startup project and press F5.

## 3.3 Install

```powershell
.\scripts\Install-VailITNotes.ps1                     # Start menu shortcut
.\scripts\Install-VailITNotes.ps1 -DesktopShortcut    # + desktop shortcut
.\scripts\Install-VailITNotes.ps1 -StartWithWindows   # + start when you sign in
```

This installs for your user only, into `%LOCALAPPDATA%\Programs\VailITNotes`, with no
administrator rights needed. To update, build again and re-run the install (close the app first).
Your notes are never touched by installing or updating.

If PowerShell refuses to run the scripts, allow local scripts for this window only:

```powershell
Set-ExecutionPolicy -Scope Process RemoteSigned
```

## 3.4 Uninstall

```powershell
.\scripts\Uninstall-VailITNotes.ps1               # keeps your notes
.\scripts\Uninstall-VailITNotes.ps1 -RemoveNotes  # also deletes them (asks you to type DELETE)
```

## 3.5 The sync service (optional)

To keep notes the same on several PCs, build and install the sync service on one of them
(as administrator). Everything about it is in [Sync between PCs](05-Sync-Service.md).

```powershell
.\scripts\Build-VailITNotesSync.ps1        # one ~45 MB .exe with .NET inside, in publish-sync
.\scripts\Install-VailITNotesSync.ps1      # Windows service + firewall rule; shows the setup code
.\scripts\Uninstall-VailITNotesSync.ps1    # keeps the service's data unless -RemoveData
```

## 3.6 Moving to another PC

Copy `%APPDATA%\VailITNotes\notes.vault` (or a backup made with *File > Back Up Vault*) to the
same place on the new PC, then install VailITNotes there. It opens with the same password.
(Or use sync: connect the new PC to your sync service and it gets every synced note.)
`settings.json` can be copied too, if you want the same settings.

## 3.7 Resource use

The app is built to stay small:

* native Windows controls (WinForms), not a browser engine;
* workstation, non-concurrent garbage collector (no background GC threads), with
  `GC.ConserveMemory` on so memory is handed back to Windows sooner;
* ReadyToRun pre-compiled code for fast start-up;
* no polling: an idle check every 5 seconds and the auto-save check once a second, both on the UI
  thread and both cheap;
* one process for all windows.

Expect roughly 30 to 50 MB of memory with a few notes open, and close to 0% CPU while idle.
