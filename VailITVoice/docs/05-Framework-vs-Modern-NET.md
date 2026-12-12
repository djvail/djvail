# 05 · .NET Framework 4.8 vs .NET 10 in VailITVoice

VailITMonitor uses **two projects** to show the two styles side by side. VailITVoice shows the other common
approach: **one project, multi-targeted**:

```xml
<TargetFrameworks>net10.0-windows;net48</TargetFrameworks>
```

The SDK compiles the same source twice and produces two programs. That's practical for a desktop app, because WPF
and almost all of its APIs exist in both. The cost is that the code must stick to what **both** support.

## What differs, and how the code handles it

| Topic | .NET 10 | .NET Framework 4.8 | What VailITVoice does |
|---|---|---|---|
| Runtime | Separate install (or bundled, self-contained) | Part of Windows | Build script offers both |
| C# version | C# 14 by default | C# 7.3 by default | `LangVersion=latest` for both. Most *syntax* (switch expressions, `using var`, `??=`, nullable annotations, collection expressions) is compiler-only and works on 4.8 |
| `await foreach` / `IAsyncEnumerable` | built in | needs `Microsoft.Bcl.AsyncInterfaces` | Pulled in automatically by Whisper.net |
| `Math.Clamp` | yes | **no** | Own `Clamp` helpers (`SettingsWindow.cs`) |
| `DateTime.UnixEpoch` | yes | **no** | Own `Epoch` constant (`Database.cs`) |
| `Dictionary.GetValueOrDefault`, `string.Contains(char)` | yes | **no** | Avoided (`TryGetValue`, string overloads) |
| `HttpClient` | built in | `System.Net.Http` reference | Conditional `<Reference>` in the csproj |
| `System.Text.Json` | built in | NuGet package | Comes with the Anthropic SDK |
| NuGet support | everything | `netstandard2.0` / `net4x` packages only | NAudio pinned to 2.2.1 (3.x is .NET 9+ only); Microsoft.Data.Sqlite 9.x (11.x is .NET 10 only) |
| Native DLLs (whisper, SQLCipher) | `runtimes/win-x64` resolved by the host | copied by package targets | `RuntimeIdentifier=win-x64` + `PlatformTarget=x64` give the same layout for both |
| Implicit usings | available | not available | Turned **off**. Every file lists its `using`s, so both editions compile the same text |
| Startup / memory | faster startup, tiered PGO, smaller working set | a little heavier | The status bar shows CPU/RAM, so you can compare |

If you need edition-specific code, the compiler defines symbols for you:

```csharp
#if NETFRAMEWORK
    // .NET Framework 4.8 only
#else
    // .NET 10 only
#endif
```

## Which should you use?

* **.NET 10**: the modern runtime, faster, supported until Nov 2028 (LTS) and where new libraries go. Choose it unless you
  have a reason not to.
* **.NET Framework 4.8**: no runtime to install, and handy on locked-down PCs. It still gets security fixes with Windows,
  but no new features, and newer NuGet packages increasingly drop it.

## Try it yourself

1. In Visual Studio, switch the framework dropdown and press F5 for each edition.
2. Add `var x = Math.Clamp(5, 0, 3);` anywhere and build. .NET 10 compiles it, but 4.8 fails with CS0117.
   That's the kind of difference multi-targeting catches for you.
