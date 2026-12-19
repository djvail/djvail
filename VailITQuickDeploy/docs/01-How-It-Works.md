# 1. How it works

## 1.1 The parts

```
  Admin PC                                         Each server
 ┌───────────────────────────┐   admin share     ┌──────────────────────────────────────────┐
 │ VailITQuickDeploy.Manager │ ─ \\SRV\C$\... ─▶ │ C:\ProgramData\VailITQuickDeploy\         │
 │  - edits config.vqd       │                   │   config.vqd     (encrypted configuration) │
 │  - installs the service   │   SCM (sc.exe,    │   password.vqk   (delivered password)      │
 │  - pushes config/password │ ─ ServiceCtrl) ─▶ │   inbox\*.vqc    (encrypted commands)      │
 │  - sends "run" commands   │                   │   status.json    (read back by the manager)│
 │  - reads status and logs  │ ◀──────────────── │   logs\, NetInfo\                          │
 └───────────────────────────┘                   │                                            │
                                                 │ VailITQuickDeploy service (LocalSystem)    │
                                                 │   watches the folder, runs jobs, collects  │
                                                 │   network settings                         │
                                                 └──────────────────────────────────────────┘
```

* **VailITQuickDeploy.exe** is the service and the command-line tool. When Windows starts it, it runs
  as the service. When you start it from a console, it is the command line (`VailITQuickDeploy.exe help`).
* **VailITQuickDeploy.Manager.exe** is the central console. It needs no server component: it only uses
  the admin share and the Service Control Manager, so the service needs no open port and no firewall rule.
  Run it as an account that is an administrator on the servers.
* **VailITQuickDeploy.Core.dll** holds everything both use.

## 1.2 The data folder (on every server)

`C:\ProgramData\VailITQuickDeploy` (only SYSTEM and Administrators can open it; the service sets this):

| File / folder | What it is |
|---|---|
| `config.vqd` | The configuration, encrypted with the configuration password. The same file goes to every server. |
| `public.key` | The server's RSA public key (3072-bit). The manager uses it to deliver the password. |
| `service.key` | The matching private key, protected with DPAPI (machine scope). |
| `password.dat` | The configuration password, protected with DPAPI (machine scope): useless on any other computer. |
| `password.vqk` | A password the manager has just delivered. The service stores it and deletes this file. |
| `inbox\*.vqc` | Commands ("run job X", "collect network settings"), encrypted with the configuration password. |
| `status.json` | Heartbeat, configuration state, last result of each job. No secrets. |
| `logs\yyyy-MM-dd.log` | The service log (kept 30 days). |
| `logs\runs\*.log` | One log per job run: everything the script printed, SQL messages and result rows. |
| `NetInfo\` | Network settings, if no other folder is configured. |
| `work\` | Inline scripts while they run (deleted afterwards). |

## 1.3 Security model

* **The configuration is encrypted with a password you choose** (minimum 8 characters).
  PBKDF2-HMAC-SHA256 (210,000 iterations, random salt) turns it into two keys: AES-256-CBC encrypts,
  and HMAC-SHA256 authenticates (encrypt-then-MAC). A wrong password, or any change to the file, is
  detected before anything is decrypted. AES-GCM would be the modern choice, but .NET Framework 4.8
  has no `AesGcm`, and both editions must read the same files.
* **Nothing runs without the password.** The service can only open `config.vqd` once a server has the
  password. Every command in the inbox must be encrypted with that same password, or it is rejected
  and logged. Commands older than 24 hours are ignored.
* **The password is never sent in clear text.** On its first start each service creates an RSA key pair.
  The manager encrypts the password with the server's public key (RSA-OAEP-SHA256). Only that
  server's service can decrypt it. The service then stores it with DPAPI, tied to that machine.
* **Run-As passwords and SQL passwords exist only inside the encrypted configuration.** They are
  decrypted in memory when a job runs.
* **What protects the stored password is the folder ACL.** DPAPI (machine scope) stops the file from being
  used on another computer. It does not stop a local administrator on the same server, and nothing
  can, because the service must be able to read the password itself. Treat server administrators as
  trusted.
* `config export` and the manager's *Export JSON* write the passwords in clear text. They warn you when
  you do this.

## 1.4 How a job runs

1. The service decides a job is due: its schedule (`OnServiceStart`, `Interval`, `Daily`), or a "run"
   command from the manager or `VailITQuickDeploy.exe trigger`. A job that is already running is not
   started again. A job runs only on the computers listed in `TargetComputers` (empty = all).
2. **Script** (if configured). With a Run-As account, the service calls `LogonUser` (a *batch* logon,
   falling back to *interactive* if that right is missing), loads the user's profile and environment,
   and starts the script with `CreateProcessAsUser`. `.cmd`/`.bat` scripts run through `cmd.exe /d /c`.
   PowerShell scripts run through `powershell.exe` (or `pwsh.exe`) with `-NoProfile -NonInteractive -ExecutionPolicy Bypass -File`.
   Inline scripts are written to a temporary file that only that user may read. Output and errors are
   captured line by line. After the timeout, the script **and everything it started** are stopped.
3. **SQL** (if enabled). The script is split on `GO` lines (and `GO n` repeats). Each batch runs in turn.
   `PRINT` messages and up to 20 rows of every result set go to the run log. With **Windows**
   authentication and a Run-As account, the connection is made while impersonating that account.
   Without one, it runs as the service account (the computer account on the network).
4. With `Mode = Parallel` (default), steps 2 and 3 **start at the same time**. With `ScriptThenSql`, the SQL runs only if
   the script succeeded (exit code 0).
5. The result (success, exit code, batches, duration, log file) goes into `status.json` for the manager.

## 1.5 How the network settings are collected

`System.Net.NetworkInformation` reads, for each adapter (loopback and tunnel adapters are skipped unless you ask for them):
name, description, type, status, speed, MAC, MTU, DHCP on/off, IPv4 addresses with prefix and mask,
IPv6 addresses, default gateways, DNS servers, DHCP servers, WINS servers, DNS suffix, dynamic DNS
registration and adapter ID. It also reads the host and domain names, and optionally the full `ipconfig /all`.

It saves `<name>.txt` (readable) and/or `<name>.json` (for scripts). The default name is the
**device name**, and the name may also use `{Date}` and `{Time}`. Before saving, it compares the new
settings with the previous file. Any difference is appended to `<name>_changes.log` as `-` (before) and
`+` (now) lines, and with *KeepHistory* a dated copy goes into `history\`. Speed is not compared, because
it changes all the time on Wi-Fi. See `samples\SERVER01.txt` and `samples\SERVER01_changes.log`.

When the **service** writes to a network share, it does so as the **computer account** (`DOMAIN\SERVER$`).
Give *Domain Computers* (or the specific computer accounts) write access to the share, or use a
scheduled task that runs as a domain user (`--ru`).

## 1.6 Resource use

* The service blocks on a `SemaphoreSlim` until a `FileSystemWatcher` event or a 30-second time-out.
  Each wake-up reads two timestamps and writes a heartbeat once a minute.
* No timers spin, there is no network listener, and no database. Logs are plain files.
* .NET 10 edition: workstation non-concurrent GC with `GCConserveMemory=7`, so the heap stays small.
  .NET Framework edition: the same GC settings in `VailITQuickDeploy.exe.config`.
