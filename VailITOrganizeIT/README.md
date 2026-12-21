# VailITOrganizeIT

A Windows app that **tidies a messy folder**, such as Downloads: it sorts the files into folders
by type, finds duplicate files to delete, and suggests clean-ups. Everything is previewed first,
nothing is ever overwritten, deletes go to the Recycle Bin, and every Organize run can be undone.

C# / .NET 10 / Windows Forms. See [the app definition](docs/00-App-Definition.md) for the full design.

| Tab | What it does |
|---|---|
| **Organize** | Sorts files into `Images`, `PDFs`, `Documents`, `Spreadsheets`, `Presentations`, `Archives`, `Installers`, `Disk Images`, `Audio`, `Video`, `Code`, `Fonts`, `Shortcuts`, `Email`, `Torrents` and `Other`, optionally by year or month too, or by extension. Untick anything you want left where it is. |
| **Duplicates** | Finds files with identical contents (size, then the first 64 KB, then SHA-256), keeps the best copy and sends the rest to the Recycle Bin. One copy is always kept. |
| **Suggestions** | Unfinished downloads, zip files already extracted, old installers, very large files, files untouched for a year, empty folders. Review and clean up in one click. |
| **History** | Every Organize run, with **Undo**. |

## Quick start

1. Run `VailITOrganizeIT.exe`, click **Downloads** (or Browse, or drop a folder on the window).
2. Press **Scan**. Nothing changes yet.
3. Tip: look at **Duplicates** and **Suggestions** first, then **Organize**.

From the command line (for scripts and Task Scheduler; it never deletes anything):

```bat
VailITOrganizeIT.exe /organize:"%USERPROFILE%\Downloads"                 :: preview
VailITOrganizeIT.exe /organize:"%USERPROFILE%\Downloads" /apply          :: do it
VailITOrganizeIT.exe /organize:D:\Inbox /group:month /apply
VailITOrganizeIT.exe /duplicates:"%USERPROFILE%\Downloads" /recurse      :: report
VailITOrganizeIT.exe /suggest:"%USERPROFILE%\Downloads"                  :: report
VailITOrganizeIT.exe /?
```

## Build

```powershell
winget install Microsoft.DotNet.SDK.10
.\scripts\Build-VailITOrganizeIT.ps1          # tests, then publish\Net10 and publish\Net10-SelfContained
dotnet test                                   # just the tests (they also run on Linux/macOS)
```

`publish\Net10\VailITOrganizeIT.exe` is about 360 KB and needs the .NET 10 Desktop Runtime
(`winget install Microsoft.DotNet.DesktopRuntime.10`). The self-contained build needs nothing installed.

## Documentation

| Guide | What's in it |
|---|---|
| [00 App definition](docs/00-App-Definition.md) | What it does and why, the safety rules, and ideas for later versions |
| [01 Using VailITOrganizeIT](docs/01-Using-VailITOrganizeIT.md) | Each tab, the categories, the command line, Task Scheduler, where settings live |
| [02 Building and the code](docs/02-Building-And-Code-Tour.md) | How to build and test, a tour of the source, common changes |

## Folder layout

```
VailITOrganizeIT/
├─ VailITOrganizeIT.sln
├─ src/
│  ├─ VailITOrganizeIT.Core/     the logic (scan, categorize, move, undo, duplicates, suggestions); any OS
│  └─ VailITOrganizeIT/          the Windows app: window, command line, Recycle Bin
├─ tests/VailITOrganizeIT.Tests/ xUnit tests for the Core
├─ scripts/Build-VailITOrganizeIT.ps1
└─ docs/
```
