# 4. Editing the code

Two projects plus tests:

* **`src/VailITTopUsage.Core`** (`net10.0`): everything that isn't Windows-specific, so it builds
  and is tested on any OS: settings, the per-minute aggregator, the SQLite store, alerts and the
  three report writers.
* **`src/VailITTopUsage`** (`net10.0-windows`, WinForms): Windows readings, the engine, the tray
  icon and the windows.
* **`tests/VailITTopUsage.Tests`**: xUnit tests for the Core.

## 4.1 Tour of the source

| File | What it does |
|---|---|
| `VailITTopUsage/Program.cs` | Command line, single-instance lock, restart as administrator, starts the tray app |
| `VailITTopUsage/Native/NativeMethods.cs` | Every Windows API call, including the byte offsets inside `SYSTEM_PROCESS_INFORMATION` |
| `VailITTopUsage/Collection/ProcessReader.cs` | Reads every process in one call into a reused buffer; works out CPU/I/O since the last reading |
| `VailITTopUsage/Collection/SystemReader.cs` | Machine CPU, memory, disk (PDH) and network totals |
| `VailITTopUsage/Collection/AppNames.cs` | Friendly names from program descriptions, cached |
| `VailITTopUsage/Collection/NetworkTracer.cs` | Optional per-app network via ETW (TraceEvent) |
| `VailITTopUsage/Collection/Sampler.cs` | One reading: combines the above and adds processes up into apps → `Snapshot` |
| `VailITTopUsage/Services/MonitorEngine.cs` | The timer, adaptive interval, history writes, alerts, hourly maintenance, auto daily report |
| `VailITTopUsage/Platform/*.cs` | Administrator check/restart, Start with Windows, efficiency mode and memory trim |
| `VailITTopUsage/UI/TrayAppContext.cs` | Tray icon and menu; opens/closes the window and dialogs; applies settings |
| `VailITTopUsage/UI/MainForm.cs` | The status window |
| `VailITTopUsage/UI/StatTile.cs`, `TrendChart.cs`, `AppList.cs` | The tiles, the live chart and the app table (custom-drawn, double-buffered) |
| `VailITTopUsage/UI/SettingsForm.cs`, `ReportForm.cs` | The Settings and Generate Report dialogs |
| `Core/Configuration/AppSettings.cs` | **Every setting**: default value, range, help text shown in the Settings window |
| `Core/Configuration/SettingsStore.cs` | Load/save `settings.json` |
| `Core/Processing/MinuteAggregator.cs` | Readings → one record per minute (time-weighted; top N + "(other apps)") |
| `Core/Storage/UsageStore.cs` | All SQL: schema, writes, hourly summary, cleanup, report queries |
| `Core/Alerts/AlertEngine.cs` | Alert rules: threshold, duration, cooldown |
| `Core/Reporting/ReportBuilder.cs` | Reads the history for a period and works out every figure and series |
| `Core/Reporting/SvgCharts.cs` | Treemap, bars, lines, heatmap, drawn as SVG; the colour palette |
| `Core/Reporting/ReportCharts.cs` | Which data goes into which chart (shared by HTML and PDF) |
| `Core/Reporting/HtmlReport.cs`, `PdfReport.cs`, `CsvReport.cs` | The three formats |
| `Core/Reporting/ReportService.cs` | Report periods, file names, writes the chosen formats, deletes old reports |
| `Core/Tools/DemoData.cs` | The simulated week used by the `demo` command and the tests |

## 4.2 Edit → build → test

```powershell
dotnet test                                                    # Core unit tests (also run on Linux/macOS)
cd src\VailITTopUsage
dotnet run                                                     # start the app
dotnet run -- --settings C:\Temp\dev.json                      # with a separate settings file
dotnet run -- demo C:\Temp\Demo                                # sample reports from simulated data
```

To keep a development copy apart from your installed one, point it at its own settings file and,
in that file, set `History.DataFolder` to another folder. Only one copy runs per user, so close the
installed copy first.

In Visual Studio: open `VailITTopUsage.sln`, set **VailITTopUsage** as the startup project and
press F5. There are no designer files; the windows are built in code (`MainForm` constructor), so
read the constructor to see the layout.

## 4.3 Common changes

### Change a default
Change the `= value` and the matching `[DefaultValue(...)]` in `AppSettings.cs`. Existing
`settings.json` files keep their saved value; delete the line from the file to pick up the new default.

### Add a setting
1. Add a property to the right class in `AppSettings.cs`, with `[DefaultValue]` and `[Description]`.
   It appears in the Settings window and in `settings.json` automatically.
2. If it has a range, clamp it in `AppSettings.Normalize()`.
3. Use it, e.g. `_engine.Settings.Sampling.MySetting`. If it must take effect without a restart,
   handle it in `MonitorEngine.ApplySettings` / `Sampler.ApplySettings`.

### Add a per-app measure (e.g. handle count)
1. `NativeMethods.Spi`: the offset (`HandleCount` = 96 is already listed).
2. `ProcessReader`: read it into `ProcessDelta`.
3. `Sampler`: add it up in `Acc` and pass it to `AppUsage` (`Core/Model/Usage.cs`).
4. To show it live: a column in `AppList`. To keep it in the history: a field in `AppPeriodRow`, the
   `MinuteAggregator` accumulator, and a column in the `app_minute`/`app_hour` tables
   (`UsageStore`). Bump `SchemaVersion` and add an `ALTER TABLE` for existing databases.

### Add a chart to the reports
1. Work out the data in `ReportBuilder` and add it to `ReportData`.
2. Turn it into `ChartItem`s or `Series` in `ReportCharts` (or use `SvgCharts` directly).
3. Add a `Card(...)` in `HtmlReport.Render` and a `Chart(...)` in `PdfReport.Write`.

The chart colours are the eight in `SvgCharts.Palette`, used in a fixed order. A colour belongs to
an app, not to a rank: the report gives each app one colour (`ColorSlot`) used in every chart, and
apps beyond the eighth are grey. Keep it that way so readers can follow an app from chart to chart.

### Change how often readings are taken
That's the `Sampling` settings; no code change is needed. The timer logic is in
`MonitorEngine.Tick` / `SetVisible`.

### Add an alert metric
Add a value to `AlertMetric` (`AppSettings.cs`) and handle it in `AlertEngine.Values` and `AlertEngine.Label`.

## 4.4 Notes on the Windows-specific parts

* `NtQuerySystemInformation` is officially "may change" but its process layout has been stable since
  Windows 7, and Task Manager and Process Explorer depend on it. The offsets are for **64-bit**
  Windows (x64 and ARM64), which is all this app builds for.
* `ProcessReader` uses `unsafe` pointer reads on purpose. It avoids copying 300 structs every reading.
* `NetworkTracer` keeps TraceEvent in a separate, non-inlined method, so the library isn't even
  loaded unless per-app network is turned on.
* The project builds on Linux/macOS (`EnableWindowsTargeting`), but the app itself only runs on Windows.
