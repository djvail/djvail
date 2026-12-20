# VailITSystemAudit

A lightweight Windows service (C# / .NET 10) that records:

- **File changes**: created, modified, deleted and renamed files, with the **process** that made each change and the **user account** that process runs as.
- **Network share changes**: files changed, deleted or refused through SMB shares, with the **remote user** and the client's IP address (Windows "Detailed File Share" auditing, event 5145).
- **Logons**: logons, logoffs, failed logons (with the reason and source IP), lock/unlock, Remote Desktop reconnect/disconnect, and clearing of the Security log.
- **System updates**: Windows Update installs and failures, Windows packages (KBs) installed by hand, driver installs, and software installs and removals (MSI).

It keeps **daily logs** for a configurable period. It rolls them up into **weekly, monthly, quarterly and annual summaries** by process, user and file. It writes **monthly, quarterly and yearly reports** (HTML and CSV). Each quarter it **zips that quarter's reports and copies the zip to a network audit folder**, with the server name and date range in the zip's name and in a manifest inside it.

```
VailITSystemAudit/
├─ src/VailITSystemAudit.Core/   platform-neutral: settings, filters, summaries, storage, reports, archive
├─ src/VailITSystemAudit/        the Windows service: ETW file collector, event-log collector, hosting
├─ tests/VailITSystemAudit.Tests unit + end-to-end tests (run anywhere)
└─ scripts/                      Build / Install / Uninstall (PowerShell)
```

---

## How it works

| What | How | Cost |
|---|---|---|
| File changes | **ETW kernel file events** (Event Tracing for Windows). This is the same mechanism Windows' own performance tools use. Each event carries a process ID. The process name and account are looked up once per process and cached. | Exclusions are checked on the event thread before anything is queued. A burst of writes from one save counts as one `Modified`. |
| Logons, share access, updates | **Event-log subscriptions** (`EventLogWatcher`) on Security, System, Setup and Application. Windows pushes only the matching events, so there's no polling. | Close to zero when idle. |
| Storage | **SQLite**: one file per day (`Data\Daily\audit-yyyy-MM-dd.db`) plus `Data\summary.db` for summaries and state. Events are written in batches every 5 seconds. | Small writes. Retention is a file delete. |
| Summaries, reports, archive, cleanup | Runs 2 minutes after start, then every 60 minutes. | Built from summaries, so a yearly report is quick. |

The service is tuned to stay out of the way:

- below-normal process priority
- workstation, non-concurrent GC with `ConserveMemory`
- a bounded event queue: if the disk can't keep up, events are counted and dropped, never blocking Windows
- bounded caches everywhere

### Repeated actions

If the same process, running as the same user, does the same action to the same file **5 or more times within 15 minutes**, one summary row is stored. The row holds the count, the first time and the last time. Fewer than 5 are stored individually. Both numbers are settings (`RepeatSummary`). Because of this, events reach the daily file up to 15 minutes after they happen.

### What is never audited

The service always ignores:

- its own process
- its program folder
- its data folder (databases, daily logs)
- its report folder

On top of that, your own exclusions apply: folders, wildcard path patterns, file types and process names. See *Settings*.

### Remembering where it left off

For each event-log subscription, the last record read is saved with the data. After a restart (or a reboot), reading continues from that record, so nothing is missed or duplicated. On the very first start, the service reads back 1 day of logons and 30 days of updates.

---

## Build and install

You need the .NET 10 SDK on the build machine (`winget install Microsoft.DotNet.SDK.10`).

```powershell
.\scripts\Build-VailITSystemAudit.ps1                     # runs the tests, then publishes to .\publish
# copy the folder to the server, then as Administrator:
.\scripts\Install-VailITSystemAudit.ps1 -ConfigureAuditPolicy -NetworkFolder '\\auditserver\Audit$'
```

The installer does the following:

- copies the program to `C:\Program Files\VailITSystemAudit` and keeps your `appsettings.json` on upgrade
- locks `C:\ProgramData\VailITSystemAudit` to SYSTEM and Administrators only
- registers the service: LocalSystem, automatic (delayed) start, restart on failure
- with `-ConfigureAuditPolicy`, turns on the Windows audit policy that logon tracking needs: Logon, Logoff, and Other Logon/Logoff Events (lock/unlock)

In a domain, set that audit policy in Group Policy instead, or Group Policy will overwrite it.

**Network folder permissions:** the service runs as LocalSystem, so on the network it is the **computer account** (`DOMAIN\SERVER01$`). Give that account *Modify* permission on the share and on the folder. If the folder can't be reached, the zip stays in `Reports\Archives` and the copy is retried every hour.

**File servers:** add `-ConfigureShareAuditPolicy` to turn on *Detailed File Share* auditing, so changes made through network shares are recorded with the remote user. Windows then logs every file opened through a share, so the Security log fills much faster. Make it bigger with `-SecurityLogSizeMB 2048`, for example. The service reads events as they arrive, so it doesn't depend on how long Windows keeps them.

```powershell
.\scripts\Install-VailITSystemAudit.ps1 -ConfigureAuditPolicy -ConfigureShareAuditPolicy -SecurityLogSizeMB 2048 -NetworkFolder '\\auditserver\Audit$'
```

Uninstall with `.\scripts\Uninstall-VailITSystemAudit.ps1`. Add `-RemoveFiles -RemoveData` to delete everything.

The default build is one self-contained `VailITSystemAudit.exe` (about 85 MB on disk, because the .NET runtime is inside it). Nothing needs to be installed on the server. `-FrameworkDependent` builds a much smaller folder, but the server then needs the .NET 10 Runtime.

### Commands

```
VailITSystemAudit.exe console                    run in a console window (Ctrl+C to stop)
VailITSystemAudit.exe maintenance                summaries, reports, archive and cleanup now
VailITSystemAudit.exe report monthly 2026-11-01  (re)write a report: monthly | quarterly | yearly
VailITSystemAudit.exe archive 2026-10-01         (re)create a quarter's zip and copy it to the network folder
VailITSystemAudit.exe config                     show folders, exclusions, share-audit status and event-log queries
```

---

## Where things are

```
C:\ProgramData\VailITSystemAudit\
├─ Data\Daily\audit-2026-12-20.db              every event for the day (kept Retention:DailyDays)
├─ Data\summary.db                             day/week/month/quarter/year summaries, update history, state
├─ Logs\Daily\2026-12-20\SERVER01_2026-12-20_file_activity.csv   readable daily logs: file activity,
│                                              logons, updates (written once the day is over)
└─ Reports\
   ├─ Monthly\2026-11\SERVER01_Monthly_2026-11.html  (+ CSV files)
   ├─ Quarterly\2026-Q4\SERVER01_Quarterly_2026-Q4.html
   ├─ Yearly\2026\SERVER01_Yearly_2026.html
   └─ Archives\VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip

\\auditserver\Audit$\SERVER01\VailITSystemAudit_SERVER01_2026-10-01_to_2026-12-31.zip
   └─ SERVER01_2026-10-01_to_2026-12-31\
      ├─ MANIFEST.txt          server, period, date range, creation time, list of files
      ├─ Monthly\2026-10\...  Monthly\2026-11\...  Monthly\2026-12\...
      └─ Quarterly\2026-Q4\...
```

### Report contents

Each report has:

- **Overview figures**: file actions by type, files, processes, accounts, logons, failed logons, and updates installed or failed.
- **Activity tables**: file activity **by user**, **by process**, **by process and user**, **network share activity by user**, **share access denied**, the **most active files** (with the processes and users that touched them), and every **deleted file**.
- **Logon tables**: logons **by user**, and logons by type and source (failed logons first). Clearing of the Security log is always listed.
- **Updates**: every **system update** in the period.
- **By-month trend** (quarterly and yearly reports only).

The HTML shows the top 50 rows of each table (`Reports:TopN`). The CSV files contain every row.

### Retention (defaults)

| Data | Kept |
|---|---|
| Daily detail files, daily CSV logs, day summaries | 90 days |
| Weekly summaries | 1 year |
| Monthly summaries | 3 years |
| Quarterly and annual summaries, update history, reports | forever (`0`) |

Detail is never deleted before it has been rolled into the longer summaries built from it.

---

## Settings (`appsettings.json`, section `Audit`)

**File exclusions and repeat-summary settings take effect immediately.** Everything else takes effect when the service restarts.

| Setting | Default | Meaning |
|---|---|---|
| `DataFolder` | `%ProgramData%\VailITSystemAudit` | Data, daily logs, reports |
| `ReportFolder` | *(DataFolder\Reports)* | Where reports go |
| `ServerName` | *(computer name)* | Name used in reports and archive names |
| `FileMonitoring:IncludedPaths` | `[]` (all local drives) | Watch only these folders |
| `FileMonitoring:ExcludedFolders` | WinSxS, Temp, Prefetch, registry hives, event logs, Defender, search index, Recycle Bin, … | Folders to ignore (environment variables allowed) |
| `FileMonitoring:ExcludedPathPatterns` | `*\AppData\Local\Temp\*`, browser caches, `pagefile.sys`, `NTUSER.DAT*`, … | `*` / `?` wildcards matched against the full path |
| `FileMonitoring:ExcludedExtensions` | `.tmp .temp .etl .pf` | File types to ignore |
| `FileMonitoring:ExcludedProcesses` | Windows Search processes | Process names to ignore (wildcards allowed) |
| `FileMonitoring:TrackDirectories` | `false` | Also record folder create/delete |
| `FileMonitoring:IgnoreSystemProcessWrites` | `true` | Drop writes from the System process (PID 4), which are mostly cache flushes of other programs' writes |
| `FileMonitoring:WriteCoalesceSeconds` | `2` | Writes closer together than this are one "Modified" |
| `RepeatSummary:Threshold` / `WindowMinutes` | `5` / `15` | Repeated-action summary rule |
| `Logons:LogonTypes` | `2, 7, 10, 11` | Interactive, unlock, Remote Desktop, cached. Add `3` for network logons (very busy on file servers and DCs). |
| `Logons:FailedLogonTypes` | `2, 3, 7, 8, 10, 11` | Includes network, to catch password guessing |
| `Logons:IgnoredAccounts` | SYSTEM, LOCAL/NETWORK SERVICE, DWM-\*, UMFD-\* | Plus machine accounts (`…$`) |
| `FileShares:Enabled` | `true` | Record network share access (needs the *Detailed File Share* audit policy) |
| `FileShares:TrackDenied` | `true` | Also record refused share requests (`Denied`) |
| `FileShares:TrackDirectories` | `false` | Also record requests on folders |
| `FileShares:IgnoredShares` | `IPC$ SYSVOL NETLOGON print$` | Share names to ignore (wildcards allowed) |
| `FileShares:IgnoredAccounts` | `ANONYMOUS LOGON` | Plus machine accounts (`…$`) |
| `Updates:Track…` | all `true` | Windows Update / drivers / software |
| `Retention:*Days` | see above | `0` = keep forever |
| `Reports:WeekStartsOn` | `Monday` | First day of the week |
| `Reports:FiscalYearStartMonth` | `1` | e.g. `7` → quarters and years start in July and are labelled `FY2027-Q1` |
| `Archive:NetworkFolder` | `""` | UNC path for the quarterly zip (empty = local zip only) |
| `Archive:CreateServerSubfolder` | `true` | Put the zip in `<NetworkFolder>\<ServerName>\` |

---

## Limitations

- **Network (SMB) file shares** are recorded from event 5145 with the process shown as `SMB share`. In the daily detail, the process path column holds the share and the client's IP address. Event 5145 records the access a client *asked for* when opening a file, not the change itself:
  - write access → `Modified`
  - delete access → `Deleted`, which also covers renames and moves, because those ask for delete access too
  - a refused request → `Denied`
  - read-only opens are ignored
  When share auditing is on, ETW events from the **System** process are skipped, because they would duplicate the share events. The service checks the real Windows audit policy at start. If the policy is off, it keeps the System-process events and writes a warning to the Application event log.
- File folder exclusions also apply to share activity, matched against the local path (e.g. `D:\Shares\...`).
- **Rename** records the old name. The kernel event doesn't carry the new name. The new name usually appears as a separate `Created` or `Modified`.
- **Created** means the program asked to create the file or replace it (CreateFile `CREATE_NEW` / `CREATE_ALWAYS`). A create that Windows then refuses (for example, access denied) is still recorded.
- File events that happen while the service is stopped are not recorded. ETW is live only. Logons and updates *are* caught up after a restart.
- Needs Windows 8 / Server 2012 or later for the named kernel session. On older systems set `FileMonitoring:SessionName` to `NT Kernel Logger`. Only one program can use that name at a time.
- `samples/Sample_Quarterly_Report.html` is a report generated from made-up demo data.
- The unit tests run on any OS. The ETW and event-log collectors can only be tested on Windows.
