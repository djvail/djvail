# Editing the code

## Where things are

All program code is in `src/Shared` and is compiled into both editions. The two edition folders only hold
`Program.cs` (start-up) and `JsonSettingsStore.cs` (reading and writing the settings file).

| To change... | Look in |
|---|---|
| File-type groups, their extensions and colours | `Core/FileCategories.cs` |
| Filters (what a file must match) | `Core/ScanOptions.cs` (`CompiledFilter`) |
| Settings and their defaults | `Core/AppSettings.cs` (plus `UI/SettingsForm.cs` for the dialog) |
| How folders are listed | `Scanning/DirectoryLister.cs`, `Scanning/StandardScanner.cs` |
| The fast NTFS scan | `Scanning/Ntfs/MftParser.cs` (reading the MFT), `Scanning/Ntfs/MftScanner.cs` (building results) |
| Which engine scans which target | `Scanning/ScanCoordinator.cs` |
| What is kept in memory (top N, folder merging) | `Scanning/ScanBuilder.cs` |
| Map contents and layout | `Reporting/MapModel.cs`, `Reporting/TreemapLayout.cs` |
| HTML report | `Reporting/HtmlTemplate.html` (page, CSS, JavaScript) + `Reporting/HtmlReport.cs` (data) |
| PDF report | `Reporting/PdfReport.cs` (pages) + `Reporting/Pdf/PdfDocument.cs` (PDF writer) |
| Excel report | `Reporting/XlsxReport.cs` (sheets) + `Reporting/Xlsx/XlsxWorkbook.cs` (file format) |
| CSV report | `Reporting/CsvReport.cs` |
| Main window | `UI/MainForm.cs` (layout, filters, scanning) + `UI/MainForm.Views.cs` (result tabs, menus) |
| Map control | `UI/TreemapControl.cs` |
| File actions and protection rules | `UI/FileActions.cs` |
| Demo data | `Core/DemoData.cs` |

The window is built in code; there are no designer files. Open `VailITTopDisk.sln` in Visual Studio, or
use any editor with `dotnet build`.

## Rules for the shared code

- **C# 7.3 only.** The .NET Framework 4.8 edition compiles with C# 7.3, so these are not available:
  - switch expressions, `??=`, `using var`, target-typed `new()`, ranges and indices;
  - `string.Contains(char)`, `Math.Clamp`, `Dictionary.GetValueOrDefault`.

  All three projects pin `LangVersion` to 7.3, so a newer feature fails the build in every edition.
- **No NuGet packages** in the app. Everything it needs is in .NET (Framework) itself. That keeps the
  4.8 edition to a single small exe.
- **Long scans run off the UI thread.** `ScanCoordinator.Run` runs inside `Task.Run`, reports through
  `IProgress<ScanProgress>`, and stops through a `CancellationToken`.

## Trying changes without Windows

`tools/VailITTopDisk.SampleBuilder` compiles the Core, Scanning and Reporting code for plain .NET 10, so
it runs on Windows, macOS and Linux:

```powershell
dotnet build tools\VailITTopDisk.SampleBuilder -c Release
$sb = "tools\VailITTopDisk.SampleBuilder\bin\Release\net10.0\VailITTopDisk.SampleBuilder.dll"
dotnet $sb demo samples                      # rebuild the sample reports from demo data
dotnet $sb scan C:\Users\me\Downloads out    # standard scan of a folder, then write all reports
dotnet $sb mft ntfs.img out                  # fast-scan engine against an NTFS image file
```

The `mft` command takes any raw NTFS image, for example one made on Linux with `mkntfs`. It is how the
fast scanner was checked against a known file set, including hard links, fragmented files, very small
files stored inside the MFT, and Unicode names.

## Releasing a new version

1. Change `<Version>` in both `.csproj` files.
2. Run `.\scripts\Build-VailITTopDisk.ps1`.
3. Optionally rebuild the samples (`... demo samples`).
