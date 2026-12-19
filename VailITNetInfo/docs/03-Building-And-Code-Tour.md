# 3. Building, and a tour of the code

## 3.1 Build

You need the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`), or Visual Studio 2026,
or Visual Studio 2022 17.14+ with the *.NET desktop development* workload. The SDK builds the
.NET Framework 4.8 edition too: the project pulls the 4.8 reference assemblies from NuGet, so no
Developer Pack is needed. It even builds on Linux or macOS. These downloads were built that way.

```powershell
.\scripts\Build-VailITNetInfo.ps1                 # all three builds into .\publish
.\scripts\Build-VailITNetInfo.ps1 -Edition Net48  # just one
```

What the script runs:

```powershell
# .NET 10, small single file (needs the .NET 10 Desktop Runtime on the PC)
dotnet publish src\VailITNetInfo.Net10\VailITNetInfo.Net10.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o publish\Net10

# .NET 10 with the runtime inside, compressed
dotnet publish src\VailITNetInfo.Net10\VailITNetInfo.Net10.csproj -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish\Net10-SelfContained

# .NET Framework 4.8
dotnet build src\VailITNetInfo.Net48\VailITNetInfo.Net48.csproj -c Release -p:DebugType=none -o publish\Net48
```

In Visual Studio, open `VailITNetInfo.sln`, pick a project as the start-up project and press F5.
To debug command-line mode, set arguments under *Project → Properties → Debug → Command line
arguments*, e.g. `/save /path:C:\Temp\Net /format:all /changesonly /changelog`.

---

## 3.2 Source tour

Both editions have the same folders, files and class names:

```
Program.cs                 entry point: no arguments -> window, otherwise command line
Log.cs                     the run log (C:\ProgramData\VailITNetInfo\VailITNetInfo.log)

Collection/
  Models.cs                NetworkSnapshot, ComputerInfo, AdapterInfo, RouteInfo, ProxyInfo
  NetworkCollector.cs      reads everything: System.Net.NetworkInformation, registry, WMI, iphlpapi
  NativeMethods.cs         the three Windows API calls (routing table, mapped drives, console)

Reporting/
  ReportDocument.cs        turns a snapshot into titled sections of "Name: value(s)" fields;
                           the fingerprint and change lines come from here
  ReportWriters.cs         TextReport, HtmlReport, JsonReport
  ChangeTracker.cs         reads a saved report's fingerprint; reads an old .txt back; compares
  ReportSaver.cs           SaveOptions, file names, /changesonly, /history, change log, retries

Cli/
  CommandLine.cs           parses /option:value arguments into an Options object
  CliRunner.cs             runs /show, /save and /task:..., returns the exit code
  HelpText.cs              the /? text

Scheduling/
  ScheduledTask.cs         TaskOptions; builds the task XML and runs schtasks.exe

Gui/
  MainForm.cs              the main window (built in code, no designer file)
  ScheduleForm.cs          the Scheduled task window
  GuiSettings.cs           remembers the window's choices
```

### How a run flows

```
Main ── no args ──► MainForm ──► NetworkCollector.Collect() ─► ReportDocument.Create() ─► TextReport (on screen)
  │                                                                    └─► ReportSaver.Save()  (Save button)
  └─ args ──► CommandLine.Parse ──► CliRunner.Run
                                       ├─ /show, /save ──► Collect ─► ReportDocument ─► ReportWriters / ReportSaver
                                       └─ /task:...    ──► ScheduledTask.BuildXml ─► schtasks.exe /Create /XML
```

### Keeping it light

* **Command-line runs never load Windows Forms.** `Program.RunWindow` is marked
  `[MethodImpl(NoInlining)]`, so the WinForms assembly is only loaded if that method runs.
* **No network traffic and almost no WMI.** Nearly everything comes from in-process APIs.
  The one WMI query (network profiles) is the slowest step, and is easy to remove if you don't need it.
* **No background threads, no timers, no service.** The program reads, writes and exits.
  The scheduled task does the "keeping up".
* .NET 10: workstation non-concurrent GC, `ConserveMemory`, invariant globalization (no ICU
  data loaded), no tiered PGO. .NET Framework: `<gcConcurrent enabled="false"/>` in App.config.

---

## 3.3 Making common changes

Make the same change in both editions if you want them to stay identical. Each step below names
the file, which is the same in both.

### Add a value to the report

Example: the adapter's IPv4 interface metric.

1. `Collection/Models.cs`: add a property to `AdapterInfo` (in the 4.8 edition also give it a
   `[DataMember(Name = "...", Order = ...)]` attribute so it appears in the JSON).
2. `Collection/NetworkCollector.cs`: fill it in `ReadAdapter`. Wrap the read in `Try(...)` so a
   failure can't stop the report.
3. `Reporting/ReportDocument.cs`: add a line to the adapter's field list, e.g.
   `F("IPv4 metric", a.IPv4Metric)`. Use `V(...)` instead of `F(...)` if the value changes on its
   own and should not count as a change.

The text, HTML and JSON reports, the fingerprint and the change log all pick it up.

### Add a whole section

Add a property to `NetworkSnapshot`, a `Read...` method to `NetworkCollector`, and a
`sections.Add(new ReportSection("Title", ...))` in `ReportDocument.Create`. Ideas: Wi-Fi profiles
(`netsh wlan show profiles`), firewall profile state, DNS cache settings, NIC advanced properties
(WMI `MSFT_NetAdapterAdvancedPropertySettingData`).

### Add a command-line option

1. `Reporting/ReportSaver.cs` (`SaveOptions`) or `Scheduling/ScheduledTask.cs` (`TaskOptions`):
   add the property.
2. `Cli/CommandLine.cs`: add a `case` in `Apply`.
3. If the task should pass it on: `ScheduledTask.SaveArguments`.
4. `Cli/HelpText.cs`: document it.

### Change the default folder or file name

`SaveOptions.DefaultFolder` and `SaveOptions.DefaultName` in `Reporting/ReportSaver.cs`.

### Change the task's triggers or settings

`ScheduledTask.BuildXml`. The XML follows Microsoft's Task Scheduler schema
(`http://schemas.microsoft.com/windows/2004/02/mit/task`). To see what a setting looks like,
create a task by hand in Task Scheduler, export it, and copy the element. Use `/task:xml` to check
your output without creating anything.
