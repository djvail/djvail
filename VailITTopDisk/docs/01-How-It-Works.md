# How it works

## The life of a scan

1. **You choose what to scan.** Tick drives, add folders, and set any filters. Overlapping targets are
   tidied first: if you tick `C:\` and also add `C:\Users`, the folder is scanned only once, as part of `C:\`.
2. **A background thread scans** at below-normal priority, so the PC stays responsive. The status bar shows
   progress, and **Stop** (or Esc) keeps everything found so far.
3. **Only what matters is kept:**
   - **Largest files.** A fixed-size "top N" list (1,000 by default). A file smaller than the smallest one
     on the list is counted, then forgotten.
   - **Folders.** Every folder's total size and file count are added up. A folder below the *map detail*
     size (10 MB by default) is merged into its parent once it has been counted, so the tree stays small.
   - **File types.** Totals per extension, grouped into eight categories plus "Other".

   This is why a drive with millions of files can be scanned in modest memory.
4. **The results are shown** in the Map, Largest files, Folders, File types and Not read tabs, and can be
   exported as reports.

Nothing runs after you close the window.

## The two scan engines

### Standard scan (default)

This scan walks the folders with the Windows `FindFirstFileEx` API. It asks for the "basic" information
(no short 8.3 names) and uses large fetch buffers, which is the quickest documented way to list folders.

- **Long paths.** Paths longer than 260 characters work, because `\\?\` paths are used.
- **Links.** Junctions and symbolic links (for example `C:\Documents and Settings`) are **not** followed
  unless you turn that on, so the same files are not counted twice. OneDrive folders are not treated as links.
- **OneDrive online-only files.** These are skipped by default, because they use no space on this PC.
- **Folders that can't be read.** They are listed on the **Not read** tab with the reason, usually
  "Access denied". Run as administrator to include them.

### Fast NTFS scan (optional)

This scan reads the drive's **Master File Table (MFT)** directly. The MFT is the index that NTFS keeps of
every file. Reading it in large sequential chunks is usually much faster than opening every folder,
especially on hard disks and on drives with millions of files. The drive is opened **read-only**.

It is used only when all of these are true; otherwise that target uses the standard scan, with a note in
the results explaining why:

- the app is running as administrator;
- the target is on a local NTFS drive (fixed or removable).

How it differs from the standard scan:

- **Hard links.** A file with several hard links is counted once, at one of its paths. The standard scan
  counts each link. Windows has many hard-linked files in `C:\Windows\WinSxS`, so "system" totals differ.
- **Sizes and dates.** These come from the file table. Windows can update them lazily, so a file that is
  being written at that moment may show a slightly older size or date than Explorer.
- **Junctions and links** are never followed.
- **Results.** For everything else they are the same as the standard scan, including filters, hidden and
  system rules, and folders to skip.

## The maps

Both maps are *squarified treemaps*: each rectangle's area is proportional to its size.

- **Folder map.** Shows the folder tree. Click a folder to zoom in; use the Up button, Backspace or the
  mouse back button to zoom out. Files that are too small to draw are grouped into one "N other files" box
  per folder. Right-click for actions.
- **File map** ("Largest files by type"). Shows the largest files grouped by type.

### Colours by file type

| Type | Examples |
|---|---|
| Video | mp4, mkv, mov, avi |
| Archives & disk images | zip, 7z, iso, vhdx, vmdk, wim |
| Images | jpg, png, heic, raw formats, psd |
| Programs, games & system | exe, dll, msi, sys, pak and other game data |
| Documents | pdf, docx, xlsx, pptx, txt |
| Audio | mp3, flac, wav, m4a |
| Databases, mail & backups | pst, ost, db, mdf, bak |
| Logs, temp & dumps | log, tmp, dmp, etl, cab |
| Other (grey) | everything else |

The colours were chosen to stay distinguishable for the common kinds of colour blindness. Every view also
names the type in text, so colour is never the only clue.

## The reports

All four writers are part of the app; no third-party libraries are used.

| Format | Contents |
|---|---|
| **HTML** | One self-contained file that works offline. Tabs: overview, zoomable folder map, sunburst, file map, largest files and largest folders (searchable, sortable, paged), file types, not read, and scan details. Light and dark theme. |
| **PDF** | Summary page (totals, drive bar, type chart, top files), folder map, file map, a charts page, then tables. Letter or A4, landscape. |
| **Excel** | Sheets: Summary (with two native bar charts), Largest files, Largest folders, File types, Not read, and Maps (pictures). Real numbers and dates, so it sorts and filters properly. |
| **CSV** | `_files.csv`, `_folders.csv` and `_types.csv`: UTF-8, with sizes both in bytes and in readable form (e.g. "42.6 GB"). Values that could be read as spreadsheet formulas are made safe. |

Report files are named `VailITTopDisk_<computer>_<yyyyMMdd_HHmm>` and are saved to
`Documents\VailITTopDisk Reports` unless you choose another folder.

> The PDF uses the standard Helvetica font that every PDF reader has, so the file stays small. Characters
> outside Western European languages (for example Chinese or Cyrillic file names) appear as `?` in the PDF
> only. HTML, Excel and CSV show every character.

## File actions (off by default)

Right-click a file, or press Delete, for actions. What is offered depends on **Settings > File actions**:

| Mode | Adds |
|---|---|
| **Read-only** (default) | Open containing folder, Copy path, Copy name, Properties, Show in map. Nothing on disk is changed. |
| **Recycle Bin** | Move to Recycle Bin, which can be undone. |
| **Full** | Delete permanently, and Move to... (another folder or drive). |

- **Confirmations.** Every action asks first and uses the normal Windows dialogs.
- **Protection.** With *Protect Windows and program folders* on (the default), files are refused when they:
  - are under Windows, Program Files or ProgramData;
  - have the System attribute;
  - are pagefile.sys, hiberfil.sys or swapfile.sys.
- **Totals.** Files you remove disappear from the lists and maps straight away. Folder totals are updated by
  the next scan.
