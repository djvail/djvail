# VailITQuickDeploy

A small Windows service that you install on many servers, plus a **central Windows manager**, for:

* **Running jobs on many servers at once.** A job is a **batch or PowerShell script run as a specific
  Windows account**, and an optional **SQL script**. Both start **at the same time** (or one after the other).
  SQL uses Windows authentication as that account, or a SQL login.
* **Keeping the jobs secret.** The configuration, with every password in it, is **encrypted with a password**
  (AES-256 + HMAC, PBKDF2 key). Nothing runs without that password. It is delivered to each server
  encrypted with that server's own key.
* **Recording every server's network settings**: adapters, IP addresses, masks, gateways, DNS, DHCP, WINS,
  MAC, MTU and the full `ipconfig /all`. They are saved to a local folder or a network share as
  **`<device name>.txt` / `.json`**, with a **change log** each time something changes.
  **Scheduled-task command lines** are included to keep these files up to date.
* **Using very few resources.** The service sleeps until a file it watches changes, or for 30 seconds at a
  time. It opens no network port: the manager works through the admin share (`\\server\C$`) and the
  Service Control Manager, which Windows administrators already have.

It comes in **two editions with the same features and the same file formats**, so you can compare old and
new .NET side by side. A configuration saved by one edition opens in the other.

| | .NET 10 edition | .NET Framework 4.8 edition |
|---|---|---|
| Source | `src/Net10/...` | `src/Net48/...` |
| Runtime on servers | .NET 10 Runtime (or a self-contained build) | Built into Windows (10 1903+/Server 2022+; an update for older) |
| Service host | Generic Host, `BackgroundService` | `ServiceBase` (`OnStart`/`OnStop`) |
| C# | 14: records, primary constructors, collection expressions, `LibraryImport` | 7.3: classic classes, `DllImport` |
| JSON / SQL | `System.Text.Json` / `Microsoft.Data.SqlClient` (NuGet) | `JavaScriptSerializer` / `System.Data.SqlClient` (built in) |
| Service files | 55 files, 6.7 MB | 3 files, 144 KB |

## Quick start

```powershell
# 1. Build (or use the downloaded package, which already has the publish folders)
.\scripts\Build-VailITQuickDeploy.ps1 -Zip

# 2. On your admin PC, run the manager (as an account that is administrator on the servers)
.\publish\Net10\Manager\VailITQuickDeploy.Manager.exe
#    File > New configuration   (choose the password)
#    Jobs tab: add a job - script, Run-As account, optional SQL
#    Servers > Add servers      (SRV01, SRV02, ...)
#    Deploy > Install / upgrade service on ticked servers   (answer Yes to push the configuration + password)
#    Run > Run selected job on ticked servers               (F9), then Refresh (F5) to see the results

# 3. Network settings on any computer, from the command line
VailITQuickDeploy.exe netinfo --out \\fileserver\IT\NetInfo       # -> \\fileserver\IT\NetInfo\<COMPUTERNAME>.txt/.json

# 4. ...and keep them up to date with a scheduled task
VailITQuickDeploy.exe schedule --task netinfo --every daily --time 02:00 --out \\fileserver\IT\NetInfo
```

## Documentation

| Guide | What's in it |
|---|---|
| [01 How it works](docs/01-How-It-Works.md) | Parts, the data folder, the security model, how a job runs, the network collector |
| [02 Build, install & deploy](docs/02-Build-Install.md) | Building, installing on one server, deploying to many (manager or script), upgrades, removal, troubleshooting |
| [03 Configuration](docs/03-Configuration.md) | Every job and network setting, with the JSON format |
| [04 Command line & scheduled tasks](docs/04-Command-Line-and-Scheduled-Tasks.md) | Every command, and ready-made `schtasks` lines |
| [05 .NET Framework vs modern .NET](docs/05-Framework-vs-Modern-NET.md) | A guided side-by-side comparison of the two editions |

## Folder layout

```
VailITQuickDeploy/
├─ VailITQuickDeploy.sln            open in Visual Studio 2022 17.14+ / 2026 (all projects, both editions)
├─ src/
│  ├─ Net10/                        modern .NET 10 edition
│  │  ├─ VailITQuickDeploy.Core/      encryption, configuration, script/SQL runners, network collector, agent engine
│  │  ├─ VailITQuickDeploy.Service/   VailITQuickDeploy.exe - the Windows service AND the command line
│  │  └─ VailITQuickDeploy.Manager/   VailITQuickDeploy.Manager.exe - the central Windows Forms console
│  └─ Net48/                        .NET Framework 4.8 edition (same three projects)
├─ tests/                           smoke tests for each edition (they also check the two read each other's files)
├─ scripts/                         Build, Install, Deploy (many servers), Uninstall
├─ samples/                         example configuration, job scripts, scheduled-task lines, network report
└─ docs/
```
