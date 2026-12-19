# 1. Using VailITNetInfo

VailITNetInfo has one program file, `VailITNetInfo.exe`, which works in two ways:

* **With no arguments** it opens a window.
* **With arguments** it runs from the command line (scripts and scheduled tasks), then exits.

Both editions (.NET 10 and .NET Framework 4.8) behave identically. Everything below applies to both.

---

## 1.1 The window

The window has three parts. At the top is where and how to save, in the middle the report, and at the bottom the other actions.

| Control | What it does |
|---|---|
| **Save to folder** | Where reports go: a local folder, a mapped drive or a `\\server\share\folder` path. **Browse...** picks one, **Open folder** opens it in Explorer. |
| **File name** | Defaults to `{computer}`, which is replaced by the computer's name. You can also use `{date}`, `{time}`, `{user}` and `%ENVIRONMENT%` variables, e.g. `{computer}_{date}`. |
| **Format** | Text, JSON, HTML, Text + HTML, or all three. |
| **Only if changed** | Skip writing when the settings are the same as in the file already there. |
| **Keep history** | Before replacing a changed report, move the old one into a `History` subfolder. |
| **Change log** | Append what changed to `<name>.changes.log`. |
| **Save** (Enter) | Saves what is on screen. A message lists each file and what happened to it. |
| **Refresh** | Reads the settings again. |
| **Copy** | Copies the text report to the clipboard (handy for a ticket or e-mail). |
| **Scheduled task...** | Creates or removes the scheduled task. See [guide 2](02-Scheduled-Tasks.md). |
| **Command line...** | Shows the command-line help. |

The window remembers your choices in `%LOCALAPPDATA%\VailITNetInfo\window.settings`.

---

## 1.2 The command line

```text
VailITNetInfo.exe /show                  print the report in the console
VailITNetInfo.exe /save [options]        save it
VailITNetInfo.exe /task:... [options]    manage the scheduled task (guide 2)
VailITNetInfo.exe /?                     help
```

Options may start with `/`, `-` or `--`, and take a value after `:` or `=`:
`/path:D:\Net`, `-path=D:\Net` and `--path:D:\Net` are the same. Put quotes around values
with spaces: `/path:"D:\Network Reports"`.

### Save options

| Option | Meaning | Default |
|---|---|---|
| `/path:<folder or file>` | Folder (`C:\...`, `Z:\...`, `\\server\share\...`). If it ends in `.txt`, `.json` or `.html` it is the full file name, and the format comes from the extension. Created if missing. | `C:\ProgramData\VailITNetInfo\Reports` |
| `/name:<name>` | File name without extension. `{computer}` `{date}` `{time}` `{user}` and `%VARS%` are filled in. | `{computer}` |
| `/format:<list>` | `txt`, `json`, `html` or `all`, comma separated | `txt` |
| `/changesonly` | Only write if the settings changed since that file was saved | off |
| `/history` | Move the previous version of a changed file into `History\<name>_yyyyMMdd-HHmmss.<ext>` | off |
| `/keep:<n>` | History copies to keep per file (0 = all) | 30 |
| `/changelog` | Append the differences to `<name>.changes.log` | off |
| `/retries:<n>` | If the folder can't be reached, try again this many times, 15 seconds apart | 2 |
| `/quiet` | Print nothing (the run log still records the result) | off |
| `/log:<file or none>` | Run log | `C:\ProgramData\VailITNetInfo\VailITNetInfo.log` |

`/show` prints the report in the console. With `/format:json` or `/format:html` it prints that
format instead. `/show` and `/save` can be used together.

### Exit codes

| Code | Meaning |
|---|---|
| 0 | OK (including "nothing changed, nothing written") |
| 1 | Error, for example the folder could not be written. The message is in the run log. |
| 2 | Bad arguments |
| 5 | Administrator rights needed (creating a SYSTEM task from a normal prompt) |

### A note on consoles

`VailITNetInfo.exe` is a *windowed* program, so a scheduled task never flashes a console window.
When you start it from a command prompt it writes to that prompt, but cmd.exe does not wait for
windowed programs: the output can appear after the next prompt has been drawn. Press Enter to
get a clean prompt. To wait for it and get the exit code:

```bat
start /wait VailITNetInfo.exe /save & echo %errorlevel%
```

```powershell
$p = Start-Process VailITNetInfo.exe '/save' -Wait -NoNewWindow -PassThru; $p.ExitCode
```

In a `.bat` file, cmd waits automatically.

---

## 1.3 The reports

All three formats contain the same information.

* **Text (`.txt`)**: laid out like `ipconfig /all`. Easy to read, search and compare.
* **HTML (`.html`)**: one page, no scripts or external files, dark-mode aware. Good for a share
  people browse.
* **JSON (`.json`)**: the raw collected data, for scripts (`Get-Content PC.json | ConvertFrom-Json`)
  or other tools.

Example (shortened, made-up values):

```text
VailITNetInfo network report
============================
  Computer ..... : PC-0142
  Collected .... : 2026-12-19 08:00:04 -05:00
  Tool ......... : VailITNetInfo 1.0.0 (.NET 10 edition)
  Fingerprint .. : 6F1C0E...9A2B
Values marked * change on their own and are ignored when looking for changes.

[Computer]
  Computer name ............... : PC-0142
  Domain ...................... : corp.example.com
  DNS suffix search list ...... : corp.example.com
                                  example.com
...
[Adapter: Ethernet]
  Description ................. : Intel(R) Ethernet Connection I219-LM
  Status ...................... : Up
  Link speed* ................. : 1 Gbps
  MAC address ................. : 3C-52-82-11-22-33
  Network category ............ : Domain
  DHCP enabled ................ : Yes
  IPv4 address ................ : 10.20.30.142/24 (mask 255.255.255.0) [DHCP]
  Default gateway ............. : 10.20.30.1
  DHCP server ................. : 10.20.0.10
  DNS server .................. : 10.20.0.10
                                  10.20.0.11
...
[IPv4 routes]
  0.0.0.0/0 ................... : 10.20.30.1 on Ethernet (Network management)
  10.20.30.0/24 ............... : on-link on Ethernet (Local)
  Persistent routes ........... : (none)
```

---

## 1.4 How changes are detected

Each report carries a **fingerprint**: a SHA-256 hash of all the settings. The time stamp and
the values marked `*` are left out. Those values change by themselves and are not settings:

* link speed (Wi-Fi changes it constantly)
* connectivity (Internet / local network)
* IPv6 addresses built from router adverts (Windows creates new privacy addresses every day)
* operating system build (monthly updates)
* the account the report was collected as
* warnings

With `/changesonly`, a file is only rewritten when the new fingerprint differs from the one in
the file. This works for every format and also across editions.

With `/changelog`, VailITNetInfo reads the previous **text** report back and records exactly what
was removed (`-`) and added (`+`):

```text
2026-12-20 09:14:31 -05:00  PC-0142  Settings changed: 1 removed, 1 added.
    - [Adapter: Ethernet] DNS server: 10.20.0.11
    + [Adapter: Ethernet] DNS server: 10.20.0.12
```

Save the text format (alone, or with others) if you want those details. With JSON or HTML only,
the log just records that something changed.

With `/history`, the replaced report is moved to `History\PC-0142_20261219-080004.txt`,
named after the time it was saved. The newest 30 per file are kept (`/keep:<n>`).

---

## 1.5 Files it writes

| File | When |
|---|---|
| `<folder>\<name>.txt/.json/.html` | Every save (or only on change with `/changesonly`) |
| `<folder>\History\<name>_<stamp>.<ext>` | With `/history`, when a report changed |
| `<folder>\<name>.changes.log` | With `/changelog`, when a report changed or was first saved |
| `C:\ProgramData\VailITNetInfo\VailITNetInfo.log` | Every command-line save or task change (one entry per run, kept under 1 MB). `/log:none` turns it off. |
| `%LOCALAPPDATA%\VailITNetInfo\window.settings` | The window's last choices |

Reports are first written to `<file>.tmp` and then renamed. A failure halfway (network drop)
therefore never leaves a half-written report.
