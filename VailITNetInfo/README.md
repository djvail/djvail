# VailITNetInfo

A small Windows tool that collects **all of a computer's current network settings** and saves them
to a local folder or a network share. The file is named after the computer by default
(`PC-0142.txt`). Scheduled-task support is built in, so the saved copy stays current, with
a history of every change.

It comes in **two editions with the same features and the same output**, so you can compare
the old and new ways of writing .NET:

| | .NET 10 edition | .NET Framework 4.8 edition |
|---|---|---|
| Folder | `src/VailITNetInfo.Net10` | `src/VailITNetInfo.Net48` |
| Runtime | .NET 10 (LTS, supported to Nov 2028) | .NET Framework 4.8, built into Windows |
| Download size | 0.7 MB (needs the .NET 10 Desktop Runtime), or 49 MB self-contained (needs nothing) | 130 KB, no dependencies |
| Style | C# 14: records, `required`, raw strings, source generators (`[LibraryImport]`, `[GeneratedRegex]`, System.Text.Json) | C# 7.3: classes, `[DllImport]`, `RegexOptions.Compiled`, `DataContractJsonSerializer` |

## What it collects

* **Computer:** name, host name, domain, primary DNS suffix, DNS suffix search list, NetBIOS node type, WINS proxy, IP routing.
* **Every network adapter:** description, type, status, link speed, MAC address, adapter ID,
  network profile and category (Domain / Private / Public), DHCP on/off, APIPA,
  IPv4 addresses with subnet masks, IPv6 addresses, default gateways, DHCP servers,
  DNS servers, connection DNS suffix, DNS registration, WINS servers, interface index, MTU, forwarding.
* **IPv4 routing table** (without the loopback, multicast and broadcast noise) and **persistent routes** (`route -p`).
* **Proxy settings:** the user's (Internet Options) and the machine's WinHTTP proxy.
* **Hosts file** entries.

It reads what Windows already knows. It sends nothing on the network and needs no admin rights to collect.
A run takes a fraction of a second and then exits. In command-line mode Windows Forms is never loaded.

## Quick start

```bat
:: Open the window: view, copy, save, and set up a scheduled task with a few clicks
VailITNetInfo.exe

:: Save PC-NAME.txt to the default folder (C:\ProgramData\VailITNetInfo\Reports)
VailITNetInfo.exe /save

:: Save text + HTML to a share, only when something changed, keeping history and a change log
VailITNetInfo.exe /save /path:\\fileserver\it\network /format:txt,html /changesonly /history /changelog

:: Keep it up to date automatically: daily at 08:00, at start-up and whenever a network connects
:: (run from an elevated prompt)
VailITNetInfo.exe /task:create /path:\\fileserver\it\network /format:txt,html /changesonly /history /changelog

VailITNetInfo.exe /?          :: every option
```

Or install it properly (copies it to `C:\Program Files\VailITNetInfo` and creates the task):

```powershell
.\scripts\Install-VailITNetInfo.ps1 -Edition Net48 -CreateTask -ReportPath \\fileserver\it\network -Shortcut
```

## Which download?

| File | Use it when |
|---|---|
| `VailITNetInfo-1.0.0-Net48.zip` | Smallest and simplest. Runs on any Windows 10/11 or Server 2016+ as is. |
| `VailITNetInfo-1.0.0-Net10.zip` | The computers have the **.NET 10 Desktop Runtime** (`winget install Microsoft.DotNet.DesktopRuntime.10`). If it is missing, Windows offers to download it. |
| `VailITNetInfo-1.0.0-Net10-SelfContained.zip` | You want the .NET 10 edition with nothing to install. |
| `VailITNetInfo-1.0.0-Source.zip` | The code, scripts and these guides (also in this repository). |

The executables are not code-signed, so Windows SmartScreen may warn on first run
(*More info → Run anyway*), or run `Unblock-File` on the files.

## Documentation

| Guide | What's in it |
|---|---|
| [01 Using VailITNetInfo](docs/01-Using-VailITNetInfo.md) | The window, every command-line option, the report formats, change detection, history and the change log |
| [02 Scheduled tasks](docs/02-Scheduled-Tasks.md) | Schedules, run-as accounts, saving to network shares (permissions), deploying to many PCs, troubleshooting |
| [03 Building and the code](docs/03-Building-And-Code-Tour.md) | How to build, a tour of the source, and how to make common changes |
| [04 .NET Framework vs modern .NET](docs/04-Framework-vs-Modern-NET.md) | A side-by-side comparison of the two editions, for learning |

## Folder layout

```
VailITNetInfo/
├─ VailITNetInfo.sln                 open this in Visual Studio (both editions)
├─ src/
│  ├─ VailITNetInfo.Net10/           modern .NET 10 edition
│  └─ VailITNetInfo.Net48/           .NET Framework 4.8 edition
├─ scripts/
│  ├─ Build-VailITNetInfo.ps1        build all editions into .\publish
│  ├─ Install-VailITNetInfo.ps1      copy to Program Files, create the task
│  └─ Uninstall-VailITNetInfo.ps1    remove it again
└─ docs/                             the guides above
```
