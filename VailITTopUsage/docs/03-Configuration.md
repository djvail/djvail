# 3. Configuration

Open **File › Settings** (or *Settings…* in the tray menu). Select any setting to see what it does at
the bottom of the window. Changed values are shown in **bold**. *Restore defaults* resets everything.
Changes apply straight away; only gaining administrator rights needs a restart, and the app offers to
do that for you.

The same settings are in `settings.json` (`%LocalAppData%\VailITTopUsage\settings.json`). You can
edit it by hand; comments are allowed. A missing setting uses its default, a value out of range is
pulled back into range, and a broken file is saved as `settings.json.broken` and replaced with defaults.

## 3.1 All settings and their defaults

### General

| Setting | Default | What it does |
|---|---|---|
| `StartWithWindows` | `true` | Start when you sign in. |
| `StartMinimized` | `true` | Start in the tray instead of opening the window. |
| `CloseToTray` | `true` | The window's X hides it to the tray and recording continues. Use *Exit* to quit. If `false`, X quits. |
| `CpuInTrayIcon` | `true` | Draw CPU and memory as two bars in the tray icon. |
| `Elevation` | `StandardUser` | `StandardUser`, `WhenNeeded` or `Always`; see [3.2](#administrator-rights). |
| `EfficiencyMode` | `true` | Below-normal priority plus Windows power throttling (EcoQoS). |
| `TrimMemoryWhenHidden` | `true` | Give unused memory back to Windows when the window closes. |

### Sampling

| Setting | Default | What it does |
|---|---|---|
| `VisibleIntervalSeconds` | `2` | Seconds between readings while the window is open (1–60). |
| `HiddenIntervalSeconds` | `15` | Seconds between readings while hidden (5–300). Higher is lighter; CPU and I/O averages stay exact. |
| `Memory` | `PrivateWorkingSet` | `PrivateWorkingSet` (like Task Manager), `WorkingSet` (includes shared DLL pages) or `PrivateBytes` (committed memory, in RAM or the page file). |
| `GroupByApp` | `true` | Add up all processes of the same program. `false` lists each process; the history gets much bigger. |
| `FriendlyNames` | `true` | "Google Chrome" instead of "chrome". |
| `TopAppsShown` | `20` | Rows in the live table. |
| `TrendMinutes` | `10` | Minutes shown by the live trend chart (1–120). |
| `ExcludeApps` | `[]` | Program names to ignore, without `.exe`, e.g. `["MsMpEng"]`. |

### Network

| Setting | Default | What it does |
|---|---|---|
| `PerAppNetwork` | `false` | Measure each app's network traffic. Needs administrator rights. |
| `ExcludeAdapters` | `Loopback, isatap, Teredo, Bluetooth` | Adapters left out of the network total (name contains). |

### History

| Setting | Default | What it does |
|---|---|---|
| `Enabled` | `true` | Keep the background history used by reports. |
| `DataFolder` | *(empty)* | Empty = `%LocalAppData%\VailITTopUsage`. Environment variables allowed. |
| `AppsPerMinute` | `15` | Top N by CPU, by memory, by I/O (and network) stored each minute; the rest become "(other apps)". |
| `MinuteKeepDays` | `14` | Per-minute history (~2–3 MB/day). 0 = forever. |
| `HourKeepDays` | `365` | Hourly summary (~30 MB/year). 0 = forever. |

### Reports

| Setting | Default | What it does |
|---|---|---|
| `Folder` | *(empty)* | Empty = `<DataFolder>\Reports`. |
| `DefaultFormats` | `All` | Formats ticked by default: `All`, or any of `Html`, `Pdf`, `Csv` comma-separated (e.g. `"Html, Pdf"`). |
| `TopApps` | `15` | Apps in the report charts (5–40). |
| `CompanyName` | `Vail IT` | Shown in the report header. |
| `PageSize` | `Letter` | `Letter` or `A4` for PDFs. |
| `OpenWhenDone` | `true` | Open the HTML (or PDF) report when it is created. |
| `AutoDailyReport` | `false` | Create yesterday's report automatically shortly after midnight. |
| `KeepDays` | `90` | Delete report files older than this. 0 = forever. |

### Alerts

| Setting | Default | What it does |
|---|---|---|
| `Enabled` | `false` | Master switch. |
| `Rules` | *(none)* | The rules; see [3.3](#alerts). |

## 3.2 Administrator rights

**Recommendation: leave `Elevation` at `StandardUser`.**

| | Standard user | Administrator |
|---|---|---|
| CPU, memory, I/O of **every** app, including services and other users' apps | ✅ | ✅ |
| Machine CPU, memory, disk, network | ✅ | ✅ |
| Friendly names of protected system processes | file name only | ✅ |
| "Open file location" for protected system processes | ❌ | ✅ |
| **Per-app network traffic** | ❌ | ✅ (with `PerAppNetwork`) |
| UAC prompt | never | at start-up (`WhenNeeded`/`Always`), except when started by the scheduled task |

Reasons for the recommendation:

* Windows gives a standard user everything except per-app network, so there's little to gain.
* A tool that runs all day and opens files and folders should run with the least privilege it needs.
* Per-app network uses ETW event tracing, which handles an event for every network send and receive.
  On a quiet PC that costs almost nothing; on a server moving gigabits it costs measurable CPU.

How the options behave:

* **`StandardUser`**: never asks. If `PerAppNetwork` is on, the status bar says it is unavailable.
* **`WhenNeeded`**: asks for admin rights (UAC) at start-up only while `PerAppNetwork` is on.
  If you decline, the app runs as a standard user without per-app network.
* **`Always`**: always starts as administrator. With `StartWithWindows`, the first elevated run
  replaces the *Run* registry value with a scheduled task ("VailITTopUsage", *run with highest
  privileges*, 30 s after sign-in), so there is **no UAC prompt at every sign-in**.

## 3.3 Alerts

Alerts are **off by default and there are no rules**. To add one, either:

* right-click an app in the window and choose **Alert me when this app is busy…** (this adds a rule
  for that app, turns alerts on and opens Settings so you can adjust it), or
* in *Settings › 6. Alerts › Rules* click **…** and **Add**.

| Rule field | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | |
| `Name` | `New rule` | Shown in the notification. |
| `Metric` | `AppCpuPercent` | `AppCpuPercent`, `AppMemoryMB`, `AppIoMBps`, `AppNetworkMBps`, `SystemCpuPercent`, `SystemMemoryPercent` |
| `App` | `*` | Program name without `.exe` (or its friendly name); `*` = any app. Ignored for `System*` metrics. |
| `Threshold` | `80` | Alert when the value is **above** this. |
| `ForSeconds` | `120` | …continuously for this long. |
| `CooldownMinutes` | `30` | Then stay quiet this long (per rule, per app). |
| `Notify` | `true` | Show a Windows notification. Alerts are always logged and listed in reports. |

Note: while the window is hidden, readings are 15 s apart, so `ForSeconds` is checked in 15-second steps.

Example `settings.json` section:

```jsonc
"Alerts": {
  "Enabled": true,
  "Rules": [
    { "Name": "Runaway app",  "Metric": "AppCpuPercent",       "App": "*",      "Threshold": 80,   "ForSeconds": 120, "CooldownMinutes": 30 },
    { "Name": "Chrome memory", "Metric": "AppMemoryMB",         "App": "chrome", "Threshold": 4096, "ForSeconds": 300, "CooldownMinutes": 60 },
    { "Name": "PC busy",      "Metric": "SystemCpuPercent",    "Threshold": 90, "ForSeconds": 300, "CooldownMinutes": 30 },
    { "Name": "Low memory",   "Metric": "SystemMemoryPercent", "Threshold": 90, "ForSeconds": 120, "CooldownMinutes": 30 }
  ]
}
```

## 3.4 Example settings.json

The file the app writes on first run, with every default:

```jsonc
{
  "General":  { "StartWithWindows": true, "StartMinimized": true, "CloseToTray": true, "CpuInTrayIcon": true,
                "Elevation": "StandardUser", "EfficiencyMode": true, "TrimMemoryWhenHidden": true },
  "Sampling": { "VisibleIntervalSeconds": 2, "HiddenIntervalSeconds": 15, "Memory": "PrivateWorkingSet",
                "GroupByApp": true, "FriendlyNames": true, "TopAppsShown": 20, "TrendMinutes": 10, "ExcludeApps": [] },
  "Network":  { "PerAppNetwork": false, "ExcludeAdapters": [ "Loopback", "isatap", "Teredo", "Bluetooth" ] },
  "History":  { "Enabled": true, "DataFolder": "", "AppsPerMinute": 15, "MinuteKeepDays": 14, "HourKeepDays": 365 },
  "Reports":  { "Folder": "", "DefaultFormats": "All", "TopApps": 15, "CompanyName": "Vail IT",
                "PageSize": "Letter", "OpenWhenDone": true, "AutoDailyReport": false, "KeepDays": 90 },
  "Alerts":   { "Enabled": false, "Rules": [] }
}
```
