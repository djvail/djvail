# 1. How it works

## 1.1 The pieces

```
 ┌──────────── VailITTopUsage.exe (one process, standard user) ──────────────┐
 │                                                                           │
 │  Timer (every 2 s visible / 15 s hidden)                                  │
 │     │                                                                     │
 │     ▼                                                                     │
 │  Sampler ── ProcessReader  (NtQuerySystemInformation: every process)      │
 │     │     ├ SystemReader   (GetSystemTimes, GlobalMemoryStatusEx, PDH,    │
 │     │     │                 network adapter counters)                     │
 │     │     └ NetworkTracer  (optional, admin: ETW TCP/UDP events)          │
 │     ▼                                                                     │
 │  Snapshot ──► window + tray icon (only if visible)                        │
 │     │     ──► AlertEngine ──► Windows notification                        │
 │     ▼                                                                     │
 │  MinuteAggregator ──► UsageStore (SQLite, once a minute)                  │
 │                         │  hourly: summary + cleanup                      │
 │                         ▼                                                 │
 │  ReportService ── ReportBuilder ──► HtmlReport / PdfReport / CsvReport    │
 └───────────────────────────────────────────────────────────────────────────┘
```

## 1.2 Taking a reading cheaply

| What | How | Cost |
|---|---|---|
| Every process: name, CPU time, memory, I/O | **One** call to `NtQuerySystemInformation(SystemProcessInformation)` into a buffer that is allocated once and reused. The same call Task Manager uses. Works for a standard user. | ~1 ms for 300 processes |
| Total CPU | `GetSystemTimes` | microseconds |
| Memory | `GlobalMemoryStatusEx` | microseconds |
| Disk | `pdh.dll` *PhysicalDisk(_Total)* counters, opened once | microseconds |
| Network totals | each adapter's byte counters (adapter list refreshed once a minute) | microseconds |
| Friendly names | the program file's description, read **once per program** and cached | only on first sight |
| Per-app network (optional) | Windows' TCP/IP event tracing (ETW) | depends on traffic; off by default |

Strings are only created when a new process appears. A normal reading creates almost no garbage, so
the .NET garbage collector has almost nothing to do.

**Why readings can be infrequent without losing accuracy:** Windows keeps running totals of each
process's CPU time and I/O bytes. A reading compares the totals with the previous reading, so a
15-second gap gives the exact average over those 15 seconds. Nothing between readings is missed;
you only lose detail *within* the 15 seconds. Memory is a level, not a total, so it is sampled.

**Other things that keep it light:**

* The timer is re-armed after each reading, so readings can never pile up, even on a very busy PC.
* The window is destroyed when you close it to the tray, and its memory is handed back to Windows.
* "Efficiency mode" means below-normal priority and Windows power throttling (EcoQoS; Windows 11
  shows a leaf icon in Task Manager). It deliberately doesn't use *Idle* priority: on a PC at
  100 % CPU, that could stop the app from showing you **what** is at 100 %.
* The garbage collector is set to favour a small heap (`ConserveMemory`, workstation, non-concurrent).
* The database is written once a minute in one transaction; the hourly summary and cleanup run once an hour.
* QuestPDF (the PDF engine) is only loaded when you actually create a PDF.

## 1.3 What the numbers mean

| Column | Meaning |
|---|---|
| **CPU** | % of the **whole machine** (all cores = 100 %), like Task Manager. A program using one core flat out on an 8-core PC shows 12.5 %. |
| **Memory** | By default the *private working set*: RAM used only by that app (Task Manager's "Memory" column). Can be switched to *working set* or *private bytes*. |
| **Disk / file I/O** | Bytes read and written by the app through Windows file I/O. This includes cached reads, network shares and some device I/O, so it can be higher than the physical disk figure. The **Disk** tile shows the physical disks. |
| **Network** | Per app only with *PerAppNetwork* (admin). The **Network** tile always shows the machine total. |
| **Processes** | How many processes are added together into the app (e.g. 28 for Chrome). |

Apps are grouped by **program file name** (every `chrome.exe` is one app). Turn off
*Sampling › GroupByApp* to see each process separately.

## 1.4 The history database

`%LocalAppData%\VailITTopUsage\VailITTopUsage.db` is a single SQLite file. Open it with any SQLite
tool, such as DB Browser for SQLite.

| Table | Contents | Kept |
|---|---|---|
| `app_minute` | per minute, per stored app: CPU avg/max, memory avg/max, I/O and network bytes, processes | 14 days |
| `sys_minute` | per minute: machine CPU, memory, disk, network, process count, VailITTopUsage's own use | 14 days |
| `app_hour`, `sys_hour` | the same, summed up per hour | 365 days |
| `apps` | app key → display name | |
| `alerts` | every alert that fired | 365 days |

Each minute the top N apps (default 15) **by CPU, by memory, by I/O and by network** are stored.
The union is usually 20–30 apps, because the top lists overlap. Everything else is added together
as **(other apps)**, so totals stay right and the database stays small.

CPU in the hourly table is the average over the hour, so an app that ran at 60 % for 10 minutes
shows 10 % for that hour. Memory is the average **while the app was running**.

## 1.5 Reports

A report is built once (`ReportBuilder`) and then written in each format you pick:

* **HTML**: one self-contained file (inline SVG charts, no internet needed). Hover any box, bar,
  cell or point for exact values. It follows your light/dark setting and has a Theme button. Click
  table headings to sort.
* **PDF**: the same charts (QuestPDF draws the same SVG), for printing or email.
* **CSV**: `_apps.csv` (one row per app), `_timeline.csv` (top apps over time), `_system.csv`
  (machine over time). The decimal point is always `.`, and the file is UTF-8 with a BOM, so it
  opens correctly in Excel anywhere.

| Chart | Shows |
|---|---|
| CPU treemap / memory treemap | Each app's share as a box; the biggest consumers jump out |
| Top apps by CPU / memory / I/O / network | Ranked bars |
| Top apps' CPU / memory over time | Lines for the five biggest, one colour per app across all charts |
| CPU / memory heatmap | Apps × time; darker = more. Shows *when* each app was busy, and empty cells show when the PC was off |
| Whole machine | Total CPU, memory, disk and network over time |
| All apps table | Every figure, sortable |

Reports up to 48 hours use the per-minute history. Longer ones, or ones older than the per-minute
history, use the hourly summary. Files are saved in `%LocalAppData%\VailITTopUsage\Reports` and
deleted after 90 days (configurable).
