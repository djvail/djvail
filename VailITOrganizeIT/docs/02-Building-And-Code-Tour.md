# 2. Building, and a tour of the code

## 2.1 Build and test

You need the **.NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`), or Visual Studio 2026 /
2022 17.14+ with the *.NET desktop development* workload.

```powershell
.\scripts\Build-VailITOrganizeIT.ps1        # tests, then both builds into .\publish
dotnet test                                 # the tests alone
```

The script runs:

```powershell
dotnet publish src\VailITOrganizeIT\VailITOrganizeIT.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o publish\Net10
dotnet publish src\VailITOrganizeIT\VailITOrganizeIT.csproj -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish\Net10-SelfContained
```

Everything builds on Linux and macOS too (`EnableWindowsTargeting`), and the Core tests run there,
because the Core has no Windows-only code. In Visual Studio, open `VailITOrganizeIT.sln`, set
`VailITOrganizeIT` as the start-up project and press F5.

## 2.2 Source tour

```
src/VailITOrganizeIT.Core/         net10.0: all the logic, no UI
  Categories.cs     Category, CategoryCatalog: extension -> type folder (longest extension wins: .tar.gz before .gz)
  Scanning.cs       FolderScanner (lists the files it is safe to touch), SafetyGuard (refuses protected folders), FileItem
  Organizing.cs     OrganizePlanner (where each file goes, unique names), OrganizeExecutor (moves, Undo)
  History.cs        OrganizeJournal + HistoryStore (the undo records), AppSettings, source-generated JSON
  Duplicates.cs     DuplicateFinder (size -> 64 KB hash -> SHA-256), KeepRule, IFileRemover, FileRemoval
  Suggestions.cs    SuggestionEngine (the clean-up ideas), Format (sizes for people)

src/VailITOrganizeIT/              net10.0-windows: the app
  Program.cs        no arguments -> window; /organize, /duplicates, /suggest -> command line
  NativeMethods.cs  AttachConsole, and SHFileOperation for RecycleBinRemover
  Cli/              CommandLine (parsing, help text), CliRunner (runs and prints)
  Gui/MainForm.cs   the window and its four tabs
  Gui/ReviewForm.cs a suggestion's files with tick boxes
  Gui/CategoriesForm.cs  the category editor

tests/VailITOrganizeIT.Tests/      xUnit tests against real temporary folders
```

### How a scan becomes a move

1. `FolderScanner.Scan` lists the files (`FileItem`) and the ones it leaves alone (`SkippedFile`, with a reason).
2. `OrganizePlanner.CreatePlan` gives each file a `PlannedMove` with its destination. The oldest file
   gets the plain name; later ones with the same name get `(2)`, `(3)`.
3. The window shows the plan; ticking sets `PlannedMove.Selected`.
4. `OrganizeExecutor.Execute` re-checks each destination (a file could have appeared since), moves it with
   `File.Move(..., overwrite: false)` and records it in an `OrganizeJournal`, saved by `HistoryStore` even if
   the run is cancelled or fails part-way.
5. `OrganizeExecutor.Undo` plays the journal backwards.

### Design choices

* **The window never touches files directly.** Every change goes through the Core, which is tested.
* **`IFileRemover`** keeps the Recycle Bin (a Windows shell call) out of the Core: the app passes in
  `RecycleBinRemover`, the tests use `PermanentRemover`.
* **Long work runs on a background thread** (`MainForm.RunAsync`), with the controls disabled, a progress bar
  and a working Cancel.
* **No designer files.** The forms are built in code, top to bottom, like the other VailIT tools.

## 2.3 Common changes

| To... | Change |
|---|---|
| Add a built-in type folder or extension | `CategoryCatalog.DefaultCategories()` in `Categories.cs` (users can also do it in **Categories...**) |
| Skip another kind of file | `FolderScanner.WhySkip` in `Scanning.cs` |
| Add a suggestion | a `SuggestionKind` value and a block in `SuggestionEngine.Analyze`, plus a test |
| Recognize another "copy" name | the `NumberedCopy` / `CopyWord` regexes in `Duplicates.cs` |
| Add a command-line option | `CommandLine.Parse` and `HelpText`, then `CliRunner` |
