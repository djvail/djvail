# 0. App definition: VailITOrganizeIT

This is the plan the app was built from: what it does, what it deliberately does not do, and
the ideas that were weighed. Later guides describe how to use it and how the code works.

## 0.1 The problem

Folders such as **Downloads**, **Desktop** and old **Documents** dumps fill up with hundreds of
mixed files: installers, PDFs, photos, zip files and their extracted copies, the same file
downloaded three times as `report.pdf`, `report (1).pdf` and `report (2).pdf`, and half-finished
`.crdownload` files. Finding anything is slow, and the space is wasted.

## 0.2 What VailITOrganizeIT does

A Windows desktop app (C#, .NET 10, Windows Forms) with four jobs, each on its own tab:

| Tab | Job |
|---|---|
| **Organize** | Sorts the files of a folder into subfolders by type: `Images`, `Documents`, `PDFs`, `Spreadsheets`, `Presentations`, `Archives`, `Installers`, `Audio`, `Video`, `Code`, `Fonts`, `Disk Images`, `Shortcuts`, `Email`, `Torrents`, `Other`. Optionally also by year or by year and month (`Images\2026\12`), or by extension (`PDF`, `JPG`). |
| **Duplicates** | Finds files with identical contents (not just the same name), groups them, picks the one to keep and sends the rest to the Recycle Bin. |
| **Suggestions** | Looks at the folder and suggests clean-ups: leftover partial downloads, old installers, zip files that were already extracted, very large files, files untouched for over a year, empty folders. Most can be applied with one click. |
| **History** | Every Organize run is recorded. Any run can be **undone**: the files go back exactly where they were. |

### The core rules (safety first)

1. **Preview first, always.** Scanning never changes anything. You see every planned move or
   delete, can untick any line, and only the *Organize* / *Delete* button acts.
2. **Nothing is ever overwritten.** If `Documents\report.pdf` already exists, the file is moved as
   `report (2).pdf`.
3. **Deletes go to the Recycle Bin** by default. Permanent delete is a separate, clearly marked option.
4. **At least one copy of every duplicate is always kept.** A group with every copy ticked is refused.
5. **Moves are undoable** from the History tab, even after the app is closed and reopened.
6. **Protected places are refused**: drive roots (`C:\`), `C:\Windows`, `Program Files`,
   `ProgramData` and the root of a user profile. Organizing `Downloads` is fine; organizing
   `C:\Users\Dan` is not.
7. **Files it leaves alone**: hidden and system files, `desktop.ini`, files still downloading
   (`.crdownload`, `.part`, `.partial`, `.download`, `.opdownload`), links/junctions, and files in use
   (reported, not forced).
8. **Existing subfolders are left in place.** By default only the files directly in the folder are
   organized; *Include subfolders* is opt-in. The category folders it creates are never re-sorted.

### How duplicates are found (fast and exact)

1. Group the files by **size**. A file with a unique size can't have a duplicate: no reading needed.
2. For same-size files, hash only the **first 64 KB**. Most false matches fall away here.
3. For what remains, hash the **whole file with SHA-256**. Equal hashes = identical contents.

So a Downloads folder of several GB is usually checked in seconds, and only true copies are listed.

### Which copy is kept

Selectable rule, default **Best name**:

| Rule | Keeps |
|---|---|
| Best name | The copy without `(1)`, `- Copy`, `Copy of`, `_copy`; ties go to the oldest |
| Oldest | The first one downloaded (earliest modified date) |
| Newest | The most recent |
| Shortest path | The one closest to the top of the folder |

You can change any tick by hand before deleting.

## 0.3 Command line (for scripts and scheduled tasks)

Like the other VailIT tools, no arguments opens the window, and arguments run it from the command line:

```bat
VailITOrganizeIT.exe /organize:"%USERPROFILE%\Downloads"               :: preview only
VailITOrganizeIT.exe /organize:"%USERPROFILE%\Downloads" /apply        :: do it (undoable in the window)
VailITOrganizeIT.exe /organize:D:\Inbox /group:month /recurse /apply
VailITOrganizeIT.exe /duplicates:"%USERPROFILE%\Downloads"             :: report only
VailITOrganizeIT.exe /suggest:"%USERPROFILE%\Downloads"                :: report only
```

The command line never deletes anything: duplicates and suggestions are reported only, and the
deleting is done in the window, where you can see what goes.

## 0.4 Settings

`%LOCALAPPDATA%\VailITOrganizeIT\settings.json`: the categories and their extensions (editable in
the app under **Categories...**), the last folder, and the chosen options. Undo history is in
`%LOCALAPPDATA%\VailITOrganizeIT\History\` as one small JSON file per run.

## 0.5 Project layout

| Project | Target | What it is |
|---|---|---|
| `VailITOrganizeIT.Core` | `net10.0` | All the logic: scan, categorize, plan, move, undo, duplicates, suggestions. No UI, no Windows-only code, so it is unit-tested on any OS. |
| `VailITOrganizeIT` | `net10.0-windows` | The Windows Forms window, the command line, and Recycle Bin support. |
| `VailITOrganizeIT.Tests` | `net10.0` | xUnit tests for the Core, run against real temporary folders. |

## 0.6 Suggestions that were considered

Built in version 1.0 (above), plus these ideas for later versions, roughly in order of value:

| Idea | Why | Status |
|---|---|---|
| **Watch mode**: sort new downloads automatically as they arrive (FileSystemWatcher, tray icon) | Downloads stays clean with no effort | Later: needs a "settle" delay so half-written files are not moved |
| **Scheduled organize** through Task Scheduler, as VailITNetInfo does | Same result without a resident process | Possible now with the command line and Task Scheduler; a built-in button later |
| **Custom rules** beyond extension: name contains `invoice` → `Finance`; from site X (the `Zone.Identifier` stream records the download URL) | Smarter sorting | Later |
| **Similar images** (perceptual hash) in addition to exact duplicates | Finds resized/re-saved copies of the same photo | Later: slower and needs judgement, so exact duplicates first |
| **Duplicates across folders** (Downloads vs Documents) | Finds the copy you already filed | Partly now: point it at a parent folder with *Include subfolders* |
| **Export a report** (CSV/HTML) of what was moved or deleted | Audit trail for IT | The History files are JSON already; an export button later |
| Sorting **folders** themselves (e.g. extracted zip folders into `Archives`) | Complete clean-up | Left out on purpose: folders often hold apps or projects that break if moved |
| Content-based type detection (magic bytes) for files with a wrong or missing extension | Accuracy | Later; extension-based is predictable and fast |

## 0.7 Out of scope

* Cloud-only (OneDrive "online-only") files are scanned by name and size only; their contents are
  not downloaded for duplicate checks (they are skipped by the duplicate finder).
* No network or telemetry of any kind. Everything happens on the PC.
