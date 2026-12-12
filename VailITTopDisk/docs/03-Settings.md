# Settings

Open **Tools > Settings** (or **Settings...** on the toolbar). Every default is the safest choice.
**Restore defaults** puts them all back.

## Scanning

| Setting | Default | Notes |
|---|---|---|
| Scan engine | **Standard** | *Fast NTFS* reads the drive's file table directly. It needs administrator rights and local NTFS drives, and falls back to the standard scan otherwise. See [How it works](01-How-It-Works.md#the-two-scan-engines). |
| Include hidden files and folders | **On** | Hidden folders such as `AppData` and `ProgramData` are often where the space goes. |
| Include system files and folders | Off | Turn on to see `pagefile.sys`, `hiberfil.sys`, `System Volume Information`, etc. Reading some of them needs administrator rights. |
| Include OneDrive "online-only" files | Off | Online-only files use no space on this PC, so they are skipped by default. |
| Follow junctions and folder links | Off | Following links can count the same files twice; loops are detected. |
| Keep the largest N files | 1,000 | 10 to 100,000. More uses a little more memory. |
| Show folders in the map from N MB | 10 | Smaller folders are merged into their parent. A lower number gives more detail and uses more memory. |

## File actions

| Setting | Default | Notes |
|---|---|---|
| Mode | **Read-only** | *Recycle Bin* adds "Move to Recycle Bin". *Full* also adds "Delete permanently" and "Move to...". Every action asks first. |
| Protect Windows and program folders | **On** | Refuses actions on files under Windows, Program Files and ProgramData, on files with the System attribute, and on pagefile/hiberfil/swapfile. |

## Reports

| Setting | Default | Notes |
|---|---|---|
| Formats | HTML + PDF | Excel and CSV can be ticked here or in the Export dialog. |
| Report folder | `Documents\VailITTopDisk Reports` | |
| Open the report when done | On | Opens the HTML (or PDF) report. |
| List the largest N files | 500 | Rows in the PDF, Excel and CSV file tables. The HTML report always includes every kept file. |
| PDF page size | Letter | Letter or A4, landscape. |

## Filters on the main window

The filter panel remembers its last values between runs.

| Filter | Example | Notes |
|---|---|---|
| Drives | C:, D: | Network drives are listed too. CD/DVD drives are not. |
| Folders | `D:\Projects` | Add with the button, or drag folders onto the window. |
| File types | *Video* | A group fills in "Only these extensions". |
| Only these extensions | `mp4; mkv; iso` | Separate with `;`, `,` or spaces. `(none)` means files without an extension. |
| Never these extensions | `sys` | |
| Name | `*backup*; *.bak` | Wildcards `*` and `?`. Plain text matches anywhere in the name. |
| At least | `100 MB`, `1.5 GB`, `500k` | Minimum file size. |
| Last modified | Not changed in 1 year | Finds old files that may no longer be needed. |
| Skip folders | `node_modules`, `C:\Windows\WinSxS`, `*\Temp` | One per line: a folder name (skipped wherever it appears) or a path, with wildcards. |

## The settings file

The settings are saved as JSON, in this order of preference:

1. `VailITTopDisk.settings.json` **next to the exe**, if that file exists (portable mode);
2. otherwise `%APPDATA%\VailITTopDisk\VailITTopDisk.settings.json`.

Settings shows the path in use. Both editions read and write the same file.
You can edit the file by hand; out-of-range values are corrected when it loads, and a damaged file is
ignored, so the defaults are used. Enum values are numbers:

| Setting | Values |
|---|---|
| `Engine` | 0 = Standard, 1 = FastNtfs |
| `Actions` | 0 = ReadOnly, 1 = RecycleBin, 2 = Full |
