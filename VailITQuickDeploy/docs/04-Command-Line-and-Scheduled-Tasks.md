# 4. Command line and scheduled tasks

`VailITQuickDeploy.exe` is the service and the command-line tool. Both editions have the same commands.
Most commands need an **elevated** console, because they use `C:\ProgramData\VailITQuickDeploy`.
Add `--quiet` to any command to print only errors. Exit code 0 = success.

## 4.1 Network settings

```text
VailITQuickDeploy.exe netinfo [--out <folder>] [--name <file name>] [--format text|json|both]
                              [--no-ipconfig] [--all-adapters] [--no-changes] [--history]
```

| Example | Result |
|---|---|
| `netinfo` | `C:\ProgramData\VailITQuickDeploy\NetInfo\SERVER01.txt` and `.json` |
| `netinfo --out D:\Reports` | `D:\Reports\SERVER01.txt/.json` |
| `netinfo --out \\fileserver\IT\NetInfo` | on the share (as the user running the command) |
| `netinfo --out \\fs\IT --name "{ComputerName}_{Date}" --format text` | `SERVER01_20261219.txt` |
| `netinfo --out \\fs\IT --history` | also `\\fs\IT\history\SERVER01_<stamp>.txt` whenever something changed |

Changes since the last run are printed and appended to `<name>_changes.log`.

## 4.2 Jobs

```text
VailITQuickDeploy.exe run     [--job <name|id> | --all] [--config <file.vqd>] [password option]
VailITQuickDeploy.exe trigger [--job <name|id> | --all | --netinfo]            [password option]
```

* `run` runs the job **in this console**, with live output. It uses the service's `config.vqd` unless you
  give `--config`.
* `trigger` asks the **running service** to run it. Use it in scripts when the job should run under the
  service, as the manager would.
* **Password options**: `--password <pw>`, `--password-env <VARIABLE>`, or `--stored-password` (the one
  stored with `set-password`; needs an administrator or SYSTEM). With none of these you are prompted.

## 4.3 Password and configuration

```text
set-password [--password <pw> | --password-env <VAR>]   store it on this computer (DPAPI)
clear-password
config new    --out <file.vqd>
config show   --config <file.vqd>                        passwords masked
config export --config <file.vqd> --out <file.json>      clear text!
config import --in <file.json> --out <file.vqd>
config deploy --config <file.vqd>                        copy to this computer's service
```

## 4.4 Service

```text
install [--start] | uninstall | start | stop | status | version | help
```

## 4.5 Scheduled tasks: keeping the network information up to date

The service can collect on its own schedule (`NetworkInfo.IntervalMinutes`). A Windows **scheduled
task** is the alternative when you want it **without the service**, **as a particular user** (for a share
the computer account cannot write to), or **controlled by GPO/Intune**.

`schedule` builds the `schtasks.exe` line, prints it and runs it. Add `--print` to only print it.

```text
schedule [--task netinfo|run] [--job <name>] [--every <when>] [--time HH:mm]
         [--name <task name>] [--ru SYSTEM|DOMAIN\user] [--rp <password>]
         [--delay <minutes>] [--computer <server>] [--print]
         [netinfo options: --out --name --format --no-ipconfig --all-adapters --no-changes --history]
unschedule --name <task name> [--computer <server>]
```

`--every`: `minute:N`, `hourly`, `hourly:N`, `daily`, `daily:N`, `weekly:MON,WED,FRI`, `monthly:DAY`,
`onstart`, `onlogon`. Default: daily at 02:00, as SYSTEM, task name `VailITQuickDeploy\NetInfo`.
`--delay` adds a random delay, so hundreds of servers don't write to the share in the same second.
With `--ru DOMAIN\user` you are asked for that user's password, unless you give `--rp`.

Examples (all in [`samples/scripts/Scheduled-Task-Examples.cmd`](../samples/scripts/Scheduled-Task-Examples.cmd)):

```bat
:: Daily at 02:00 to a share, as SYSTEM
VailITQuickDeploy.exe schedule --task netinfo --every daily --time 02:00 --out \\fileserver\IT\NetInfo

:: What that runs:
schtasks.exe /Create /F /TN VailITQuickDeploy\NetInfo /TR "\"C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe\" netinfo --quiet --out \\fileserver\IT\NetInfo" /SC DAILY /MO 1 /ST 02:00 /RU SYSTEM /RL HIGHEST

:: Every 4 hours, keep dated copies of changes, spread over 15 minutes
VailITQuickDeploy.exe schedule --task netinfo --every hourly:4 --time 00:05 --history --delay 15 --out \\fileserver\IT\NetInfo

:: At start-up
VailITQuickDeploy.exe schedule --task netinfo --every onstart --name "VailITQuickDeploy\NetInfo at start-up"

:: As a domain account (prompts for its password)
VailITQuickDeploy.exe schedule --task netinfo --every daily --time 06:30 --ru CONTOSO\svc_netinfo --out \\fileserver\IT\NetInfo

:: A job every Monday and Friday at 22:00 (uses the stored password)
VailITQuickDeploy.exe schedule --task run --job "Nightly maintenance" --every weekly:MON,FRI --time 22:00

:: On another server (VailITQuickDeploy must be installed there)
VailITQuickDeploy.exe schedule --task netinfo --computer SERVER02 --every daily --time 02:00 --out \\fileserver\IT\NetInfo

:: Run now, show, remove
schtasks.exe /Run /TN VailITQuickDeploy\NetInfo
schtasks.exe /Query /TN VailITQuickDeploy\NetInfo /V /FO LIST
VailITQuickDeploy.exe unschedule --name VailITQuickDeploy\NetInfo
```

In the manager, the **Scheduled task** tab builds the same lines, shows them for this computer and for
a remote one (`/S SERVER01`), and **Create on ticked servers** creates the task everywhere at once.

Notes:
* `schtasks /TR` is limited to 261 characters. Both the command and the manager warn you when a line is too long.
* SYSTEM writes to shares as the computer account (`DOMAIN\SERVER$`).
* With PowerShell instead of schtasks: `Register-ScheduledTask` with `New-ScheduledTaskAction -Execute "C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe" -Argument 'netinfo --quiet --out \\fileserver\IT\NetInfo'`.
