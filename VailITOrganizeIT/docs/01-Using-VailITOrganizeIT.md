# 1. Using VailITOrganizeIT

## 1.1 Choose a folder and scan

At the top of the window:

* **Folder**: type a path, click **Browse...**, click one of the **Quick** links
  (Downloads, Desktop, Documents), or drag a folder from Explorer onto the window.
  You can also start the app with a folder: `VailITOrganizeIT.exe "D:\Inbox"`, or put a shortcut
  to it in `shell:sendto` to get *Send to → VailITOrganizeIT* in Explorer.
* **Include subfolders**: off by default. When on, files in subfolders are organized too and
  are moved *up* into the type folders (`Downloads\stuff\a.jpg` → `Downloads\Images\a.jpg`).
  The type folders themselves (`Images`, `PDFs`...) are never re-sorted.
* **Scan** reads the folder, then looks for duplicates. It changes nothing. **Cancel** in the
  status bar stops a long scan.

Protected folders are refused: drive roots, Windows, Program Files, ProgramData, AppData and the
root of your user profile (choose a subfolder such as Downloads instead).

Left alone, always: hidden and system files, `desktop.ini`/`Thumbs.db`, unfinished downloads
(`.crdownload`, `.part`...), Office lock files (`~$...`), links, and every subfolder (folders are
never moved).

**Tip: work the tabs right to left** (Suggestions and Duplicates first, then Organize), so you don't
file away things you're about to delete.

## 1.2 Organize

The left list shows each type with its file count and size; the right list shows every file and
where it would go.

* **Arrange**: by type; by type, then year (`Images\2026`); by type, then year and month
  (`Images\2026\12`); or by extension (`JPG`, `PDF`). The year and month are the file's
  *modified* date, which for downloads is the day it was downloaded.
* Untick a type on the left to leave all of its files where they are, or untick single files.
* **Organize N files** asks once, then moves them. If a name is already taken in the target folder,
  the file is moved as `name (2).ext` (shown in the list as *renamed*). Nothing is overwritten.
* Files that can't be moved (open in another program, no permission) are listed afterwards;
  the rest are moved anyway.
* Double-click a file to open it; right-click for *Show in folder*.

### Categories

**Categories...** opens the list of type folders and their extensions. Add a row (say `CAD` with
`.dwg .dxf .step`), rename a folder, or move an extension to another row. When two rows list the
same extension, the higher row wins. Extensions in no row go to `Other`. **Reset to defaults**
brings back the built-in list. The categories are also used by the command line.

## 1.3 Duplicates

Lists sets of files with exactly the same contents, whatever their names. The finder compares
sizes first, then the first 64 KB, and only then the whole file (SHA-256), so it is fast and never
lists two files that differ.

* **Look in subfolders too** (on by default) also finds copies you already filed away.
* **Keep**: which copy stays unticked: the best name (not `(1)`, `- Copy`, `Copy of`), the oldest,
  the newest, or the one nearest the top folder. **Auto-tick** applies it again after hand changes.
* Ticked = will be deleted. You can't tick every copy of a set: one always stays.
* **Delete ticked copies** sends them to the **Recycle Bin**. If a file can't go to the Recycle Bin
  (on some network shares, or too big for it), Windows asks first.
  **Delete permanently** skips the Recycle Bin: there is no way back.
* OneDrive "online-only" files are skipped, so their contents aren't downloaded just to compare them.

## 1.4 Suggestions

| Suggestion | Starts ticked? |
|---|---|
| Unfinished downloads (untouched for a day) | Yes |
| Archives already extracted (a folder with the same name is next to the zip) | Yes |
| Installers older than 30 days | Yes |
| Large files (1 GB or more) | No: decide one by one |
| Files not changed for over a year | No: decide one by one |
| Empty folders | Yes |

Select one and press **Review and clean up...** (or double-click): tick what should go and send it to
the Recycle Bin. The limits are in `settings.json` (`OldInstallerDays`, `OldFileDays`, `LargeFileMegabytes`).

## 1.5 History and Undo

Every Organize run, from the window or the command line, is listed with its date, folder and file
count. **Undo this run** moves every file back to where it was and removes the folders the run
created if they're empty. If a file was moved, renamed or deleted since, it is reported and the
rest are still put back. If the original name has been taken in the meantime, the file comes back
as `name (2).ext`.

## 1.6 Command line

```
VailITOrganizeIT /organize:<folder> [/apply] [/group:type|year|month|extension] [/recurse]
VailITOrganizeIT /duplicates:<folder> [/recurse]
VailITOrganizeIT /suggest:<folder> [/recurse]
VailITOrganizeIT /?
```

* Without `/apply`, `/organize` shows what it would do.
* `/duplicates` and `/suggest` only report: deleting is done in the window.
* Environment variables work in paths: `/organize:"%USERPROFILE%\Downloads"`.
* Exit codes: `0` done, `1` some files could not be moved, `2` bad command line or folder.

### Organize Downloads every night with Task Scheduler

```bat
schtasks /create /tn "VailITOrganizeIT Downloads" /sc daily /st 21:00 ^
  /tr "\"C:\Tools\VailITOrganizeIT.exe\" /organize:\"%USERPROFILE%\Downloads\" /apply"
```

Run it as yourself (the default), not as SYSTEM, so `%USERPROFILE%` is your profile and the run
appears in *your* History tab.

## 1.7 Where things are kept

| What | Where |
|---|---|
| Settings and categories | `%LOCALAPPDATA%\VailITOrganizeIT\settings.json` |
| Undo history (one JSON file per run) | `%LOCALAPPDATA%\VailITOrganizeIT\History\` |

Delete the folder to reset everything. The app doesn't use the network at all.
