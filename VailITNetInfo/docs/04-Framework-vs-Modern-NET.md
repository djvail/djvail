# 4. .NET Framework 4.8 vs .NET 10: a side-by-side comparison

VailITNetInfo is written twice with the same behaviour, file names and class names, and output
that matches line for line. Every difference you see is therefore a difference between the
platforms (and C# 7.3 vs C# 14), not between programs.

**How to use this guide:** open `VailITNetInfo.sln`, then open the two files named in each section
side by side (right-click a tab → *New Vertical Document Group*).

---

## 4.1 At a glance

| | .NET Framework 4.8 | .NET 10 |
|---|---|---|
| C# version | 7.3 (Framework default) | 14 |
| Ships as | `VailITNetInfo.exe` (126 KB) + `.exe.config` | one `.exe`: 0.7 MB framework-dependent, or 49 MB self-contained |
| Needs on the PC | nothing (built into Windows 10/11) | .NET 10 Desktop Runtime, or nothing with the self-contained build |
| NuGet packages | none | `System.Management` (WMI) |
| Start-up settings | `App.config` + `app.manifest` | `.csproj` properties |
| Lines of C# (with comments) | about 3,000 | about 2,500 |

The modern edition is about a sixth shorter for identical behaviour. Most of the saving comes from records,
switch expressions, collection expressions and `using var`.

---

## 4.2 The project file and start-up settings

📂 `VailITNetInfo.Net48.csproj` + `App.config` + `app.manifest` vs `VailITNetInfo.Net10.csproj`

| Setting | Framework | Modern |
|---|---|---|
| High DPI | `App.config`: `<add key="DpiAwareness" value="PerMonitorV2"/>` | `.csproj`: `<ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>` |
| Visual styles, text rendering | `Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);` in `Main` | `<ApplicationVisualStyles>` etc., turned by the compiler into `ApplicationConfiguration.Initialize()` |
| GC settings | `<gcConcurrent enabled="false"/>` in `App.config` | `<ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>` (written to `runtimeconfig.json`, embedded in the .exe) |
| Windows version | `app.manifest` `<supportedOS>` is **required**, or `Environment.OSVersion` reports Windows 8 | added automatically |
| Framework libraries | `<Reference Include="System.Management" />` (from the GAC) | `<PackageReference Include="System.Management" .../>` (from NuGet) |

Both projects use the **SDK-style** format, which works for .NET Framework too. The old
Framework format listed every file:

```xml
<Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  ...
  <ItemGroup>
    <Compile Include="Program.cs" />
    <Compile Include="Collection\Models.cs" />
    <!-- one line per file... -->
  </ItemGroup>
  <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
</Project>
```

---

## 4.3 Data classes: records vs classes

📂 `Collection/Models.cs`

```csharp
// .NET 10
public sealed record RouteInfo(string Destination, string Gateway, string Interface, string Protocol);

public sealed record NetworkSnapshot
{
    public required string ComputerName { get; init; }   // must be set; can't change afterwards
    public List<string> Warnings { get; init; } = [];     // collection expression
}
```

```csharp
// .NET Framework 4.8
[DataContract]
public sealed class RouteInfo
{
    public RouteInfo(string destination, string gateway, string networkInterface, string protocol) { ... }
    [DataMember(Name = "destination", Order = 1)] public string Destination { get; private set; }
    ...
}
```

* A **record** gets a constructor, properties, value equality and `ToString()` from one line.
* **`required`** makes the compiler check that every `new NetworkSnapshot { ... }` sets it.
* **`init`** allows setting a property only while the object is being created.
* The `with` expression copies a record and changes one value:
  `F(name, value) with { Volatile = true }` in `ReportDocument.cs`. The Framework version needs a
  helper method that builds a new object.
* **Nullable reference types** (`string?`): the .NET 10 compiler warns when you might use null.
  The Framework edition has no such checks, so every null check is up to you.

---

## 4.4 JSON

📂 `Reporting/ReportWriters.cs` → `JsonReport`

| | Framework: `DataContractJsonSerializer` | Modern: `System.Text.Json` + source generator |
|---|---|---|
| Built in? | Yes (`System.Runtime.Serialization`) | Yes |
| Choosing properties | `[DataContract]` + `[DataMember(Name, Order)]` on every property | all public properties, named by a policy (`CamelCase`) |
| Dates | `DateTimeOffset` becomes `{"DateTime":"\/Date(...)\/", ...}`, so the edition stores a string | ISO 8601 automatically |
| How it works | reflection at run time | code generated at compile time by `[JsonSerializable]` (faster start, less memory, trim/AOT safe) |

Most real Framework projects use the **Newtonsoft.Json** package instead. It is the standard,
but it is a dependency. This edition stays at zero packages.

---

## 4.5 Calling Windows APIs

📂 `Collection/NativeMethods.cs`

```csharp
// .NET Framework: marshalling code generated at run time, on first call
[DllImport("mpr.dll", EntryPoint = "WNetGetConnectionW", CharSet = CharSet.Unicode)]
internal static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);
```

```csharp
// .NET 10: marshalling code generated at compile time (see it under Dependencies → Analyzers)
[LibraryImport("mpr.dll", EntryPoint = "WNetGetConnectionW", StringMarshalling = StringMarshalling.Utf16)]
internal static partial int WNetGetConnection(string localName, [Out] char[] remoteName, ref int length);
```

`LibraryImport` needs `partial` and does not support `StringBuilder`. A `char[]` buffer
is used instead, which is also the faster choice.

---

## 4.6 Regular expressions

📂 `Reporting/ChangeTracker.cs`

```csharp
// Framework: compiled to IL at run time, the first time it is used
private static readonly Regex FieldPattern = new Regex(@"^  (?<name>\S.*?) \.{2,} : (?<value>.*)$", RegexOptions.Compiled);

// .NET 10: generated as C# at compile time; no start-up cost, and you can step into it
[GeneratedRegex(@"^  (?<name>\S.*?) \.{2,} : (?<value>.*)$")]
private static partial Regex FieldPattern();
```

---

## 4.7 Smaller API differences you will meet

| Task | .NET Framework 4.8 | .NET 10 | File |
|---|---|---|---|
| Path of the running .exe | `Process.GetCurrentProcess().MainModule.FileName` | `Environment.ProcessPath` | `ScheduledTask.cs` |
| Replace a file | `File.Delete` then `File.Move` | `File.Move(src, dst, overwrite: true)` | `ReportSaver.cs` |
| Case-insensitive replace | `Regex.Replace(..., RegexOptions.IgnoreCase)` | `string.Replace(a, b, StringComparison.OrdinalIgnoreCase)` | `ReportSaver.cs` |
| Hash to hex | `BitConverter.ToString(hash).Replace("-", "")` | `Convert.ToHexString(SHA256.HashData(bytes))` | `ReportDocument.cs` |
| Count bits in a mask | a loop | `BitOperations.PopCount` | `NetworkCollector.cs` |
| Dictionary helpers | `TryGetValue` + `ContainsKey` | `GetValueOrDefault`, `TryAdd` | `ChangeTracker.cs`, `NetworkCollector.cs` |
| Time of day | `TimeSpan` | `TimeOnly` | `ScheduledTask.cs` |
| Enum values | `(T[])Enum.GetValues(typeof(T))` | `Enum.GetValues<T>()` | several |
| Split and trim | `Split(...)` then `.Select(s => s.Trim())` | `StringSplitOptions.TrimEntries` | `CommandLine.cs` |
| Line endings | `Replace("\r\n", " ")...` | `ReplaceLineEndings(" ")` | `ReportDocument.cs` |
| Long help text | verbatim string `@"..."` with `""` for quotes | raw string literal `$"""..."""` | `HelpText.cs` |
| Folder picker | old tree dialog, no `InitialDirectory` | modern Explorer dialog, `UseDescriptionForTitle`, `InitialDirectory` | `MainForm.cs` |
| Text box hint | not available | `PlaceholderText` | `ScheduleForm.cs` |

---

## 4.8 C# language features, by file

| Feature (C# version) | Example in the .NET 10 edition | Framework equivalent |
|---|---|---|
| File-scoped namespace (10) | `namespace VailITNetInfo.Reporting;` | `namespace ... { }` around the whole file |
| Implicit usings (10) | no `using System;` lines | every `using` written out |
| `using var` (8) | `using var key = root.OpenSubKey(path);` | `using (var key = ...) { }` |
| Switch expression (8) | `ProtocolName(int proto) => proto switch { 2 => "Local", ... }` | `switch` statement with `return`s |
| Property patterns (8) | `blob is { Length: >= 16 }`, `s.Formats is not [ReportFormat.Text]` (list pattern, 11) | `blob != null && blob.Length >= 16` |
| Collection expressions (12) | `List<string> ipv6 = [], ipv6Auto = [];` and `[.. a, .. b]` | `new List<string>()` |
| Target-typed `new` (9) | `private readonly TextBox _name = new() { Width = 180 };` | `new TextBox { ... }` |
| Ranges (8) | `line[1..^1]` | `line.Substring(1, line.Length - 2)` |
| Tuples with names (7) | `(string? Proxy, string? Bypass)` return | `out` parameters (tuples exist in 7.3, but `out` is the typical Framework style) |
| Static lambdas / local functions (9) | `static string E(string v) => ...` inside a method | a private static method |
| Primary-constructor records (9) | `record ReportField(string Name, ...)` | a full class |

---

## 4.9 Size and speed

| | Framework 4.8 | .NET 10 (framework-dependent) | .NET 10 (self-contained) |
|---|---|---|---|
| Files | 2 | 1 | 1 |
| Size | 0.13 MB | 0.7 MB | 49 MB |
| Runtime | in Windows | installed separately, shared by all apps | inside the .exe (unpacked into memory at start) |
| Start-up | fast: Framework assemblies are pre-compiled (NGEN) | fast: the runtime is pre-compiled (ReadyToRun) | a little slower: decompresses first |

Run each with `/save` and look at *Peak working set* in Task Manager (add the column under
*Details*), or in PowerShell:

```powershell
$p = Start-Process .\VailITNetInfo.exe '/save /log:none' -PassThru -Wait; $p.PeakWorkingSet64 / 1MB
```

---

## 4.10 Exercises

1. **Add the interface metric.** Follow guide 3, section 3.3, in both editions. `MSFT_NetIPInterface`
   (WMI, `root\StandardCimv2`) has `InterfaceIndex`, `AddressFamily` and `InterfaceMetric`.
   Should it be a `V(...)` (volatile) field? (Hint: automatic metrics depend on link speed.)
2. **Make the Framework edition use C# 12.** Set `<LangVersion>12</LangVersion>` in the 4.8 project.
   Which modern features now compile on .NET Framework, and which still fail? (Records need an
   `IsExternalInit` class you add yourself; `required` needs two more attribute classes; ranges need
   `System.Index`/`System.Range`. Many other features just work.)
3. **Replace DataContractJsonSerializer** with the `System.Text.Json` NuGet package in the 4.8
   edition. What do you gain, and what does it cost in size?
4. **Native AOT.** Add `<PublishAot>true</PublishAot>` to a copy of the .NET 10 project without
   the window (Windows Forms is not AOT-compatible) and publish on Windows. Compare the size,
   start-up time and memory with the other builds.
