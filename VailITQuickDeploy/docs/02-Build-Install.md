# 2. Build, install and deploy

All commands are for **PowerShell**. Installing needs an **elevated** window.
If scripts are blocked: `Set-ExecutionPolicy -Scope Process Bypass`. If files came from the internet:
`Get-ChildItem -Recurse <folder> | Unblock-File`.

## 2.1 What you need

| To... | You need |
|---|---|
| Run the **.NET 10** edition | The **.NET 10 Runtime** on servers (`winget install Microsoft.DotNet.Runtime.10`), and the **.NET 10 Desktop Runtime** on the PC running the manager (`winget install Microsoft.DotNet.DesktopRuntime.10`). Or build self-contained (`-SelfContained`) and install nothing. |
| Run the **.NET Framework 4.8** edition | .NET Framework 4.8: built into Windows 10 1903+ / Server 2022+, a free update for Server 2016/2019. |
| Run PowerShell 7 jobs (`PowerShellCore`) | `pwsh.exe` on the servers. Windows PowerShell 5.1 jobs need nothing. |
| **Build** either edition | The **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`), or Visual Studio 2022 17.14+/2026 with ".NET desktop development". The 4.8 Developer Pack is **not** needed: the reference assemblies come from NuGet. |
| Use the manager | An account that is a local administrator on the servers, the **admin share** `C$` reachable (SMB, TCP 445), and **remote service management** allowed (RPC). These are the defaults in a domain. |

## 2.2 Build

```powershell
.\scripts\Build-VailITQuickDeploy.ps1                        # both editions -> .\publish
.\scripts\Build-VailITQuickDeploy.ps1 -Zip                   # ... and .\dist\VailITQuickDeploy-<edition>-<version>.zip
.\scripts\Build-VailITQuickDeploy.ps1 -Edition Net10 -SelfContained   # no runtime needed on servers (bigger)
```

Each `publish\<edition>` folder contains `Service\`, `Manager\` (with `Manager\ServicePackage\`, a copy of
the service that *Install / upgrade* deploys), `scripts\`, `samples\` and this README.

What the script runs (useful in CI):

```powershell
dotnet publish src\Net10\VailITQuickDeploy.Service\VailITQuickDeploy.Service.Net10.csproj -c Release -r win-x64 --self-contained false -o publish\Net10\Service
dotnet publish src\Net10\VailITQuickDeploy.Manager\VailITQuickDeploy.Manager.Net10.csproj -c Release -r win-x64 --self-contained false -o publish\Net10\Manager
dotnet build   src\Net48\VailITQuickDeploy.Service\VailITQuickDeploy.Service.Net48.csproj -c Release -o publish\Net48\Service
dotnet build   src\Net48\VailITQuickDeploy.Manager\VailITQuickDeploy.Manager.Net48.csproj -c Release -o publish\Net48\Manager
```

Tests: `dotnet run --project tests\SmokeTests.Net10 -- C:\Temp\vqd`, then
`tests\SmokeTests.Net48\bin\Release\net48\SmokeTests.Net48.exe C:\Temp\vqd`, then the .NET 10 one again.
The second .NET 10 run also checks that each edition opens the other's files.

## 2.3 Deploy to many servers with the manager (recommended)

1. Start `Manager\VailITQuickDeploy.Manager.exe` (it asks for elevation).
2. **File > New configuration** and choose the password. Add jobs on the **Jobs** tab, and set up network
   collection on the **Network info** tab. **File > Save** writes `something.vqd` (encrypted; keep it).
3. **Servers > Add servers**: type names, or **Import list from file** (one per line, or a CSV whose first column is the name).
4. Tick the servers, then **Deploy > Install / upgrade service on ticked servers**. Answer **Yes** to push the
   configuration and password. For each server, several at a time, the manager:
   copies `ServicePackage` to `\\server\C$\Program Files\VailITQuickDeploy`, creates the service
   (delayed automatic start, restart on failure), starts it, waits for `public.key`, delivers the
   password (RSA-encrypted for that server) and copies `config.vqd`.
5. **F5** refreshes the list: service state, edition, *Password: set*, configuration name and job count,
   heartbeat and last result. Select a server to see its status and latest logs on **Server details**.
6. **Run > Run selected job** (F9) sends an encrypted "run" command. Results show up after F5.

Changing jobs later: edit, **Save**, then **Deploy > Push configuration only**. Each service reloads the
configuration within seconds. After **File > Change password**, use **Push configuration + password**.

## 2.4 Deploy with a script (no manager)

```powershell
# Install/upgrade and copy the configuration to every server in servers.txt
Get-Content servers.txt | .\scripts\Deploy-VailITQuickDeploy.ps1 -Source .\publish\Net48\Service -ConfigFile .\prod.vqd

# ... and set the password through WinRM (Invoke-Command)
Get-Content servers.txt | .\scripts\Deploy-VailITQuickDeploy.ps1 -Source .\publish\Net48\Service -ConfigFile .\prod.vqd `
    -Password (Read-Host -AsSecureString 'Config password') -UseWinRM
```

Without WinRM, deliver the password with the manager (**Push password only**), or on each server run
`VailITQuickDeploy.exe set-password`.

## 2.5 Install on one server

```powershell
.\scripts\Install-VailITQuickDeploy.ps1 -ConfigFile .\prod.vqd -SetPassword
# or by hand, from the folder holding the files:
.\VailITQuickDeploy.exe install --start
.\VailITQuickDeploy.exe config deploy --config .\prod.vqd
.\VailITQuickDeploy.exe set-password
.\VailITQuickDeploy.exe status
```

## 2.6 Upgrade, switch edition, remove

* **Upgrade**: build, then *Install / upgrade* again. The manager stops the service, copies the files and
  starts it. The configuration, keys and password are kept.
* **Switch edition** (for example 4.8 to 10): point *Tools > Settings > PackageFolder* at the other
  edition's `Service` folder and *Install / upgrade*. The data folder is shared, so nothing else changes.
  Only one edition can be installed on a server at a time (same service name).
* **Remove**: *Deploy > Uninstall service* in the manager, or
  `.\scripts\Uninstall-VailITQuickDeploy.ps1 -ComputerName SRV01,SRV02 -RemoveFiles -RemoveData`.

## 2.7 Troubleshooting

| Symptom | Cause / fix |
|---|---|
| Manager shows **unreachable** | No admin share or RPC access: firewall (File and Printer Sharing, Remote Service Management), or the account is not an administrator there. Test with `dir \\SRV01\C$` and `sc \\SRV01 query`. |
| **Password: MISSING** | Push the password. If `public.key` is missing, the service has not started yet. |
| Configuration: *The stored password does not open config.vqd* | The server has a different password. Push configuration + password. |
| Job fails with **Could not log on as ... (1385)** | The account has neither *Log on as a batch job* nor *Allow log on locally* on that server (GPO: User Rights Assignment). |
| Job fails with **(1326)** | Wrong user name or password in the job's Run As. |
| The script cannot reach a share | Batch logons do have network credentials. Check the share/NTFS permissions for the Run-As account. Without a Run-As account the script runs as `DOMAIN\SERVER$`. |
| Network info to a share fails from the service | The service writes as `DOMAIN\SERVER$`. Grant the computer accounts write access, or use a scheduled task with `--ru DOMAIN\user`. |
| SQL: *certificate chain was issued by an authority that is not trusted* | Set `TrustServerCertificate = true` (default), or install a trusted certificate on SQL Server. |
| .NET 10 service does not start | The .NET 10 Runtime is missing. Install it, or deploy a self-contained build. Check the Application event log, source *VailITQuickDeploy*. |

Logs: `C:\ProgramData\VailITQuickDeploy\logs\` (service) and `logs\runs\` (each job run), also shown in
the manager under **Server details**.
