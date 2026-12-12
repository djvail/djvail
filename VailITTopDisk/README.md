# VailITTopDisk

A lightweight Windows app that finds what is using your disk space. It lists the largest files and
folders, draws them as maps and charts, and saves reports as interactive HTML, PDF, Excel and CSV.

![Report overview](docs/images/report-overview.png)

- **Runs only while it is open.** No service, no scheduled task, no tray icon, no internet access, no installer.
- **Light on resources.** It keeps only the largest files (1,000 by default) and folders bigger than the map
  detail size (10 MB by default), so memory stays small even on drives with millions of files. Scans run at
  below-normal priority, and memory use is shown in the status bar.
- **Filters:** drives, folders (or drag folders onto the window), file-type groups, included and excluded
  extensions, name wildcards, minimum size, last-modified date, and folders to skip.
- **Views:** a zoomable folder map (treemap), a map of the largest files coloured by type, a sortable list of
  the largest files, a folder tree, totals by file type, and the folders that could not be read.
- **Reports:**
  - **HTML:** one self-contained file with zoomable folder and file maps, a sunburst, charts and searchable tables. Light and dark theme.
  - **PDF:** summary, folder map, file map, charts and tables.
  - **Excel (.xlsx):** sheets with live bar charts and pictures of the maps.
  - **CSV:** files, folders and types.

  See [samples/](samples) for reports made from demo data.
- **Safe defaults:**
  - **Hidden and system files.** Hidden files are included; system files are not. Change this in Settings.
  - **Scan engine.** The standard scan works on every drive. The optional **fast NTFS scan** reads the
    drive's file table directly; it needs administrator rights and falls back to the standard scan when it
    can't run.
  - **File actions.** These are **read-only** by default. In Settings you can allow
    *Move to Recycle Bin*, or also *Delete permanently* and *Move to*. Every action asks first, and
    Windows and program folders are protected.

Two editions are built from the same code:

| | .NET 10 edition | .NET Framework 4.8 edition |
|---|---|---|
| What you get | one `VailITTopDisk.exe` (~47 MB, runtime inside), or ~0.5 MB with the .NET 10 Desktop Runtime installed | `VailITTopDisk.exe` (~290 KB) + `.exe.config` |
| Needs | nothing (or the .NET 10 Desktop Runtime for the small build) | nothing on Windows 10/11 (.NET Framework 4.8 is built in) |
| Best for | the newest runtime, slightly faster scans | the smallest download |

Both editions read and write the same settings file.

## Quick start

```powershell
# Needs the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10
.\scripts\Build-VailITTopDisk.ps1
.\publish\Net48\VailITTopDisk.exe          # or .\publish\Net10\VailITTopDisk.exe
```

To look around first, choose **File > Load demo data**, or start the app with `/demo`.

## Documentation

1. [How it works](docs/01-How-It-Works.md): scanning, the two scan engines, the maps and the reports
2. [Build and run](docs/02-Build-Run.md)
3. [Settings](docs/03-Settings.md): every option, its default, and the settings file
4. [Editing the code](docs/04-Editing-The-Code.md): where things are, and how to try changes on any OS
5. [.NET Framework 4.8 vs .NET 10](docs/05-Framework-vs-Modern-NET.md)

## Project layout

```
src/Shared/Core         model, filters, settings, formatting, demo data
src/Shared/Scanning     standard scanner (FindFirstFileEx), fast NTFS (MFT) scanner, scan coordinator
src/Shared/Reporting    map layout, HTML / PDF / Excel / CSV writers (no third-party libraries)
src/Shared/UI           the Windows Forms window, map control, settings and export dialogs
src/VailITTopDisk.Net10 start-up + settings file code for .NET 10
src/VailITTopDisk.Net48 start-up + settings file code for .NET Framework 4.8
tools/...SampleBuilder  developer tool: sample reports, and trying the scanners on any OS
```
