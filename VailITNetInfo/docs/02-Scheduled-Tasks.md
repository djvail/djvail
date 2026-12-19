# 2. Scheduled tasks: keeping the reports up to date

A scheduled task runs `VailITNetInfo.exe /save ...` for you. A good setup:

* runs **daily**, **at start-up** and **whenever a network connects or disconnects**,
* uses `/changesonly /history /changelog`, so the share only gets a new file when something
  really changed, with a full history and a readable change log.

```bat
:: From an elevated command prompt (Run as administrator)
"C:\Program Files\VailITNetInfo\VailITNetInfo.exe" /task:create /path:\\fileserver\it\network /format:txt,html /changesonly /history /changelog
```

The same can be done in the window: **Scheduled task...** shows every choice as a check box,
and shows the matching command line so you can copy it to other computers.

> **First copy the program to a fixed place** such as `C:\Program Files\VailITNetInfo`
> (the install script does this). The task runs the .exe from wherever it was when you created
> the task. If that is your Downloads folder, the task breaks when the file is moved.

---

## 2.1 Task options

| Option | Meaning | Default |
|---|---|---|
| `/task:create` | Create the task, or replace it if it exists | |
| `/task:delete` | Remove it | |
| `/task:query` | Show its settings, last run time and last result | |
| `/task:run` | Run it now | |
| `/task:xml [/out:file.xml]` | Write the task definition to the screen or a file, without creating it | |
| `/taskname:<name>` | Name in Task Scheduler (root folder) | `VailITNetInfo` |
| `/schedule:<list>` | When to run, see below | `daily,startup,networkchange` |
| `/time:<HH:mm>` | Time for `daily` and `weekly` (24-hour) | `08:00` |
| `/day:<Mon..Sun>` | Day for `weekly` | `Mon` |
| `/every:<minutes>` | Interval for `hourly` / `interval` | `60` |
| `/runas:<account>` | `SYSTEM`, `user` or `DOMAIN\name` | `SYSTEM` |

Every **save option** given with `/task:create` (`/path`, `/name`, `/format`, `/changesonly`,
`/history`, `/keep`, `/changelog`, `/retries`, `/log`) is passed on to the task. The task also
always adds `/save /quiet`.

### Schedules

| Name | Runs | Task Scheduler trigger |
|---|---|---|
| `daily` | every day at `/time` | Daily |
| `weekly` | every week on `/day` at `/time` | Weekly |
| `hourly`, `interval` | every `/every` minutes, starting at `/time` today | One time, repeated indefinitely |
| `startup` | 2 minutes after Windows starts (the network needs a moment) | At startup |
| `logon` | 1 minute after anyone signs in (only you, with `/runas:user`) | At log on |
| `networkchange` | 30 seconds after a network connects or disconnects | On event: `Microsoft-Windows-NetworkProfile/Operational`, IDs 10000 and 10001 |

Combine them with commas: `/schedule:weekly,startup,networkchange /day:Fri /time:17:00`.

`networkchange` is what keeps the report current on laptops (Wi-Fi, docking, VPN). A burst of
events only causes one run, because the task is set to ignore new starts while one is running.
With `/changesonly` the many unchanged runs only add a line to the run log.

Other task settings: runs on battery, starts as soon as possible after a missed run, stops after
10 minutes if something hangs, below-normal priority.

---

## 2.2 Which account runs it?

| `/runas:` | Runs | Creating it needs | Writing to a network share |
|---|---|---|---|
| `SYSTEM` (default) | always, whether or not anyone is signed in, invisibly | an elevated prompt | as the **computer account** `DOMAIN\PC-NAME$` |
| `user` | only while you are signed in, as you | nothing special (but `startup` needs admin) | as **you** |
| `DOMAIN\name` | always, as that account | an elevated prompt + the account's password | as **that account** |

For `DOMAIN\name`, a separate window opens where `schtasks.exe` asks for the password. The
password never passes through VailITNetInfo, its command line or its log. If the task later fails
with a logon error, give the account the *Log on as a batch job* right (Local Security Policy or GPO).

---

## 2.3 Saving to a network share

1. **Use a `\\server\share\folder` path.** Mapped drive letters (`Z:`) belong to your sign-in
   session, and a scheduled task cannot see them. If you give one, `/task:create` replaces it
   with the network path behind it and tells you.
2. **Give the task's account write access.** For a SYSTEM task on domain computers:
   * Share permissions: *Everyone: Change* (or *Domain Computers: Change*).
   * NTFS permissions on the folder: *Domain Computers: Modify* (this folder, subfolders and files).

   Each computer then writes as `DOMAIN\PC-NAME$`. Computers outside a domain cannot authenticate
   this way: use `/runas:DOMAIN\name` or `/runas:user` instead.
3. **One folder for all computers works well.** Each file is named after its computer:
   `PC-0141.txt`, `PC-0142.txt`, ..., and `History\` holds every computer's old copies.
4. If the share is briefly unreachable (start-up, VPN not up yet), the save is retried twice,
   15 seconds apart (`/retries:<n>`). If it still fails, the run log says why and the task's
   *Last Run Result* shows `0x1`.

---

## 2.4 Many computers

* **Group Policy / Intune**: copy the .exe to every PC (e.g. GPO *Files* preference to
  `C:\Program Files\VailITNetInfo\`), then deploy the task. To create the XML, run
  `VailITNetInfo.exe /task:xml /out:VailITNetInfo.xml /path:\\fileserver\it\network /changesonly /history /changelog`
  and import it in a GPO *Scheduled Tasks* preference (*Import*) or with
  `schtasks /Create /TN VailITNetInfo /XML VailITNetInfo.xml`.
* **A script**: run `Install-VailITNetInfo.ps1` remotely, e.g. through `Invoke-Command`, after
  copying the files.

---

## 2.5 Checking and troubleshooting

```bat
VailITNetInfo.exe /task:query        :: settings, "Last Run Time", "Last Result" (0 = OK)
VailITNetInfo.exe /task:run          :: run it now
type C:\ProgramData\VailITNetInfo\VailITNetInfo.log
```

| Symptom | Cause / fix |
|---|---|
| `Creating this task needs administrator rights` | Use an elevated prompt, or `/runas:user` without `startup`. |
| Last result `0x1`, log says *Access to the path ... is denied* | The task's account can't write to the folder. See 2.3. |
| Log says *The network path was not found* | The share or the network wasn't available. Retries are automatic. Check the path from that PC. |
| Last result `0x2` | Bad arguments in the task. Run the same `/save ...` command by hand to see the message. |
| Task shows *The system cannot find the file specified* | The .exe was moved or deleted after the task was created. Re-create the task. |
| Nothing new on the share | Probably nothing changed: with `/changesonly`, unchanged runs write nothing. The run log has a *Skipped (no changes)* line for each run. |
