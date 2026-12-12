# 2. Build, install & remove

## 2.1 Build

You need the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`, or Visual Studio 2022
17.14+ / 2026). From the `VailITTopUsage` folder:

```powershell
.\scripts\Build-VailITTopUsage.ps1                       # self-contained (recommended)
.\scripts\Build-VailITTopUsage.ps1 -RunTests             # run the unit tests first
.\scripts\Build-VailITTopUsage.ps1 -FrameworkDependent   # smaller; needs the .NET 10 Desktop Runtime
.\scripts\Build-VailITTopUsage.ps1 -Runtime win-arm64    # for ARM PCs (e.g. Snapdragon laptops)
```

| Build | `publish` folder | Needs on the PC |
|---|---|---|
| Self-contained (default) | `VailITTopUsage.exe` (~50 MB) + `e_sqlite3.dll` + three `questpdf_*` files, ~66 MB | nothing |
| `-FrameworkDependent` | ~22 MB of files | .NET 10 Desktop Runtime (`winget install Microsoft.DotNet.DesktopRuntime.10`) |

**Memory and CPU use are the same for both.** The difference is only the size on disk.

Keep the DLLs next to the `.exe`: SQLite needs them for the history and QuestPDF needs them for PDFs.

### Release packages (zips)

```powershell
.\scripts\Package-VailITTopUsage.ps1
```

This writes three zips and their checksums to `dist\`:

| Zip | For | Size |
|---|---|---|
| `VailITTopUsage-<ver>-win-x64.zip` | most PCs (Intel/AMD); nothing to install | ~53 MB |
| `VailITTopUsage-<ver>-win-x64-framework-dependent.zip` | Intel/AMD PCs that already have the .NET 10 Desktop Runtime | ~12 MB |
| `VailITTopUsage-<ver>-win-arm64.zip` | Windows on ARM (e.g. Snapdragon laptops) | ~50 MB |

Each zip contains `publish\`, `scripts\`, `docs\`, `samples\`, `README.md` and an `INSTALL.txt`, so
`scripts\Install-VailITTopUsage.ps1` works straight from the extracted folder. Files downloaded from
the internet are blocked by Windows; run `Get-ChildItem -Recurse | Unblock-File` in the extracted
folder first. The program isn't code-signed, so SmartScreen may warn the first time it runs: click
*More info › Run anyway*.

## 2.2 Install

```powershell
.\scripts\Install-VailITTopUsage.ps1
```

This installs for the **current user**, with no administrator rights needed:

* Program files: `%LocalAppData%\Programs\VailITTopUsage`
* Start menu shortcut: *VailITTopUsage*
* It starts straight away, in the tray. Look for the two-bar icon. Windows may hide new tray icons
  under the **^** arrow; drag it onto the taskbar to keep it visible.
* *Start with Windows* is on by default (a value under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). Turn it off in *Settings › General*.

Options:

```powershell
.\scripts\Install-VailITTopUsage.ps1 -DesktopShortcut
# For every user of the PC (run PowerShell as Administrator). Each user still has their own settings and history:
.\scripts\Install-VailITTopUsage.ps1 -InstallPath "C:\Program Files\VailITTopUsage"
```

There is nothing else to install: no service, no driver, no registry entries except the optional
*Start with Windows* value.

### Where things are

| What | Where |
|---|---|
| Settings | `%LocalAppData%\VailITTopUsage\settings.json`, or `settings.json` next to the `.exe` if one is there ("portable" mode) |
| History database | `%LocalAppData%\VailITTopUsage\VailITTopUsage.db` |
| Reports | `%LocalAppData%\VailITTopUsage\Reports` |
| Log | `%LocalAppData%\VailITTopUsage\Logs\VailITTopUsage.log` (max 2 MB) |

**Portable / company default:** put a `settings.json` next to `VailITTopUsage.exe` and that file is
used instead. This is handy on a USB stick, or to ship your own defaults with the app.

## 2.3 Upgrade

Build, then run `Install-VailITTopUsage.ps1` again. It closes the running copy, replaces the program
files and starts it again. Settings and history are kept.

## 2.4 Remove

```powershell
.\scripts\Uninstall-VailITTopUsage.ps1               # keeps settings, history and reports
.\scripts\Uninstall-VailITTopUsage.ps1 -RemoveData   # deletes them too
```

If you used *Elevation = Always* with *Start with Windows*, a scheduled task named `VailITTopUsage`
exists. The script removes it; run it as Administrator if it says it couldn't.

## 2.5 Command line

```
VailITTopUsage.exe                              start (window or tray, per settings)
VailITTopUsage.exe --minimized                  start in the tray
VailITTopUsage.exe --settings D:\my.json        use another settings file
VailITTopUsage.exe report yesterday             create yesterday's report (default formats)
VailITTopUsage.exe report week html,pdf         periods: hour 24h today yesterday week 30days month lastmonth
VailITTopUsage.exe demo C:\Temp\TopUsageDemo    simulated week of data + sample reports in a separate folder
```

Only one copy runs per user. Starting it again opens the existing window. `report` works while the
app is running (it reads the same database). For a report every Monday, for example, create a
Task Scheduler task that runs `VailITTopUsage.exe report week pdf`, or turn on
*Reports › AutoDailyReport* for a daily one.

## 2.6 Troubleshooting

| Problem | Fix |
|---|---|
| No tray icon | It may be hidden under the **^** arrow on the taskbar. Check Task Manager for *VailITTopUsage*. |
| "Per-app network unavailable" in the status bar | It needs administrator rights: set *General › Elevation* to `WhenNeeded` or `Always` and accept the UAC prompt. |
| Some system apps show a file name instead of a friendly name | Windows doesn't let a standard user read those program files. The figures are still complete. |
| Disk tile stays at 0 | The PhysicalDisk performance counters may be disabled. Run `lodctr /R` in an admin prompt, then restart the app. |
| Report says "No usage was recorded" | Check *History › Enabled*, and that the app was running in that period. |
| Something else | Look in `%LocalAppData%\VailITTopUsage\Logs\VailITTopUsage.log`. |
