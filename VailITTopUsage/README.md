# VailITTopUsage

A lightweight Windows tray app that shows **which apps are using your PC's resources** (CPU,
memory, disk/file I/O and, optionally, network) right now. It keeps a compact history in the
background and creates **reports with treemaps, heatmaps, rankings and timelines** as HTML, PDF and CSV.

It is the desktop companion to [VailITMonitor](../VailITMonitor): VailITMonitor is a service that
records machine-wide totals, and VailITTopUsage shows *which apps* are behind them.

* **.NET 10, WinForms.** One `.exe`, no installer needed, runs as a standard user.
* **Light by design.** One Windows call reads every process at once (no WMI, no per-process handles).
  It reads every 2 s while the window is open and every 15 s while hidden. It runs in Windows
  "efficiency mode", and the window is fully released when you close it to the tray. The status bar
  and every report show VailITTopUsage's own CPU and memory use, so you can check this yourself.
* **Configurable.** Every setting is in *File › Settings* (also stored as `settings.json`), with
  the recommended defaults below.

## Quick start

```powershell
# 1. Build (needs the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10)
.\scripts\Build-VailITTopUsage.ps1

# 2. Install for the current user and start it (no admin rights needed)
.\scripts\Install-VailITTopUsage.ps1

# 3. See what reports look like straight away (simulated data, kept in a separate folder)
& "$env:LOCALAPPDATA\Programs\VailITTopUsage\VailITTopUsage.exe" demo C:\Temp\TopUsageDemo

# Remove it again (keeps your history unless you add -RemoveData)
.\scripts\Uninstall-VailITTopUsage.ps1
```

You can also just run `publish\VailITTopUsage.exe` from where it is.

**Ready-built packages:** if you have a `VailITTopUsage-<version>-win-x64.zip`, extract it and follow
its `INSTALL.txt`; the `publish` folder is already built, so skip step 1. To make the zips yourself,
run `.\scripts\Package-VailITTopUsage.ps1`, which writes them to `dist\`.

## What you get

| | |
|---|---|
| **Tray icon** | Two small bars: CPU (blue) and memory (green). Hover for the busiest app. Left-click opens the window; right-click for reports, settings, exit. |
| **Window** | CPU, memory, disk and network tiles with trend lines, a sortable table of the busiest apps, and a live trend chart (machine totals or the busiest apps). Right-click an app to copy its name, open its file location or create an alert for it. |
| **History** | Each minute, the busiest 15 apps by CPU, by memory and by I/O are saved (the rest are added together as "(other apps)"). Per-minute detail is kept for 14 days and an hourly summary for 365 days. That's about 2–3 MB a day plus about 30 MB a year. |
| **Reports** | *File › Generate report* or the tray menu. Periods: last hour, today, yesterday, 24 h, 7 days, 30 days, this/last month, or custom. Formats: **HTML** (one file, interactive, light/dark), **PDF** and **CSV**. They contain CPU and memory **treemaps**, CPU and memory **heatmaps** (app × time), **top-app bar charts** for CPU, memory, I/O and network, **timelines** of the top apps, whole-machine charts and a full table. See [`samples/`](samples). |
| **Alerts** | Off by default, with no rules. Add rules such as "any app above 80 % CPU for 2 minutes" or "chrome above 4 GB"; each fires a Windows notification and is listed in reports. |
| **Command line** | `VailITTopUsage.exe report yesterday html,pdf` for scheduled or scripted reports. |

## Administrator rights: recommendation

**Run it as a standard user (the default).** Windows hands every process's name, CPU time, memory and
I/O to any user in a single call, so nothing important is missing without admin rights.

Administrator rights add only one thing: **per-app network traffic**. Windows only reports which app
sent or received data through event tracing (ETW), and that needs admin rights. It also costs a
little CPU on very busy networks, so it is **off by default**. To use it, set:

* *Network › PerAppNetwork* = `true`, and
* *General › Elevation* = `WhenNeeded` (asks for admin rights only while per-app network is on)
  or `Always`.

With `Always` and *Start with Windows*, the app registers a scheduled task that starts it elevated at
sign-in, so there is no UAC prompt each time. Details: [docs/03-Configuration.md](docs/03-Configuration.md#administrator-rights).

## Documentation

| Guide | What's in it |
|---|---|
| [01 How it works](docs/01-How-It-Works.md) | How readings are taken cheaply, what each number means, the history database, the reports |
| [02 Build, install & remove](docs/02-Build-Install.md) | Step by step, upgrades, all-users install, troubleshooting |
| [03 Configuration](docs/03-Configuration.md) | Every setting and its default, administrator rights, alert examples |
| [04 Editing the code](docs/04-Editing-The-Code.md) | A tour of the source and how to make common changes |

## Folder layout

```
VailITTopUsage/
├─ VailITTopUsage.sln               open this in Visual Studio
├─ src/
│  ├─ VailITTopUsage/               the Windows app (WinForms): readings, tray, window, dialogs
│  └─ VailITTopUsage.Core/          settings, history database, alerts, reports (not Windows-specific)
├─ tests/VailITTopUsage.Tests/      unit tests for the Core (dotnet test)
├─ scripts/                         Build / Package / Install / Uninstall
├─ docs/                            the guides above
├─ samples/                         example reports made from simulated data
├─ publish/                         (built output)
└─ dist/                            (release zips made by Package-VailITTopUsage.ps1)
```
