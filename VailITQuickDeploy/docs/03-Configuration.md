# 3. Configuration

The configuration is one JSON document, stored **encrypted** as a `.vqd` file. Edit it in the manager:
the **Jobs** tab has a property grid plus *Inline script* / *Inline SQL* editors, and the **Network info**
tab holds the network settings. Or edit it as JSON and encrypt it:

```powershell
VailITQuickDeploy.exe config export --config prod.vqd --out prod.json   # clear text - delete it afterwards!
notepad prod.json
VailITQuickDeploy.exe config import --in prod.json --out prod.vqd
```

A complete example is in [`samples/sample-config.json`](../samples/sample-config.json).
**Enum values are numbers** in the JSON. They are listed below.

## 3.1 Top level

| Setting | Meaning |
|---|---|
| `ConfigName`, `Description` | Shown in the manager and in each server's status. |
| `Jobs` | The list of jobs (below). |
| `NetworkInfo` | Network settings collection (below). |

## 3.2 A job

| Setting | Default | Meaning |
|---|---|---|
| `Id` | random | Fixed identifier, used by "run" commands. |
| `Name` | | Shown everywhere; `--job` accepts the name or the Id. |
| `Enabled` | `true` | Disabled jobs never run. |
| `TargetComputers` | empty | Comma-separated computer names. Empty = every server that has the configuration. |
| `Mode` | `0` Parallel | `0` Parallel: script and SQL start together. `1` ScriptThenSql: SQL only after a successful script. |
| `Schedule.Mode` | `0` Manual | `0` Manual (only on request), `1` OnServiceStart, `2` Interval, `3` Daily. |
| `Schedule.IntervalMinutes` | 60 | For Interval. |
| `Schedule.DailyTime` | `02:00` | For Daily, local time `HH:mm`. Missed runs (server off) are caught up once. |
| `RunAs.UserName` | empty | `user`, `DOMAIN\user` or `user@domain`. Empty = the service account (LocalSystem). |
| `RunAs.Domain` | empty | Domain for a plain user name; `.` or empty = local account. |
| `RunAs.Password` | | The account's password (encrypted with the rest). |
| `RunAs.LogonType` | `0` Batch | `0` Batch (needs *Log on as a batch job*; falls back to Interactive), `1` Interactive, `2` Service. |
| `Script.Type` | `0` None | `0` None, `1` Batch (`cmd.exe`), `2` PowerShell (`powershell.exe` 5.1), `3` PowerShellCore (`pwsh.exe`). |
| `Script.Path` | | Local or UNC path of the script. Empty = use `Script.Inline`. |
| `Script.Inline` | | The script text itself (Inline script tab). |
| `Script.Arguments` | | Appended to the command line. |
| `Script.WorkingDirectory` | | Empty = the script's folder (`System32` for inline and UNC scripts). |
| `Script.TimeoutMinutes` | 30 | Then the script and its child processes are stopped. 0 = no limit. |
| `Sql.Enabled` | `false` | Run a SQL script. |
| `Sql.Server`, `Sql.Database` | `localhost`, `master` | Instance (`.\SQLEXPRESS`, `sql01,1433` ...) and database. |
| `Sql.Authentication` | `0` Windows | `0` Windows, as the Run-As account (or the service account); `1` SqlLogin. |
| `Sql.SqlUserName`, `Sql.SqlPassword` | | For SqlLogin. |
| `Sql.ScriptPath` / `Sql.Inline` | | A `.sql` file, or the text. `GO` lines separate batches; `GO 5` repeats one. |
| `Sql.Encrypt`, `Sql.TrustServerCertificate` | `true`, `true` | Connection encryption. Trusting the certificate suits internal self-signed SQL servers. |
| `Sql.CommandTimeoutSeconds` | 600 | Per batch. 0 = no limit. |
| `Sql.StopOnError` | `true` | Stop at the first failing batch. |

A script **succeeds** when its exit code is 0. SQL succeeds when every batch succeeds. The job
succeeds when both do.

## 3.3 Network settings (`NetworkInfo`)

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | The service collects by itself. |
| `RunOnServiceStart` | `true` | Collect each time the service starts. |
| `IntervalMinutes` | 1440 | Collect every N minutes (0 = only at start / on request). |
| `OutputFolder` | empty | Local folder or share. Empty = `C:\ProgramData\VailITQuickDeploy\NetInfo`. |
| `FileName` | `{ComputerName}` | File name without extension. Tokens `{ComputerName}`, `{Date}`, `{Time}`. |
| `Format` | `2` Both | `0` Text, `1` Json, `2` Both. |
| `IncludeIpconfigAll` | `true` | Append `ipconfig /all` to the text file. |
| `IncludeAllAdapters` | `false` | Include loopback and tunnel adapters. |
| `TrackChanges` | `true` | Compare with the previous file; append differences to `<name>_changes.log`. |
| `KeepHistory` | `false` | On a change, also keep a dated copy in `history\`. |

(If `FileName` contains `{Date}` or `{Time}`, every run writes a new file, so there is nothing to compare with.)

## 3.4 The manager's own settings

**Tools > Settings** (saved in `%APPDATA%\VailITQuickDeploy\manager.json` with the server list):
`PackageFolder` (what *Install / upgrade* copies; default `<manager folder>\ServicePackage`),
`InstallFolder` (default `C:\Program Files\VailITQuickDeploy`), `RemoteDataFolder`, and `MaxParallel` (servers
worked on at once, default 8).
