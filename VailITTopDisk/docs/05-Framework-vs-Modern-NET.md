# .NET Framework 4.8 vs .NET 10

The two editions behave the same: the same code, window, reports and settings file. They differ only in
how they are packaged and in the runtime underneath.

| | .NET Framework 4.8 edition | .NET 10 edition |
|---|---|---|
| Runtime | part of Windows 10 and 11, updated by Windows Update | inside the exe (self-contained), or the separately installed .NET 10 Desktop Runtime |
| Download | ~290 KB | ~47 MB self-contained / ~0.5 MB framework-dependent |
| Start-up | fast (the runtime is already on the PC and pre-compiled) | fast; the self-contained exe unpacks nothing to disk |
| Scan speed | good | a little faster (newer JIT and GC) |
| Memory | small | small; the GC is set to conserve memory (`System.GC.ConserveMemory=7`, no background GC thread) |
| High-DPI | Per-monitor V2 (App.config + manifest) | Per-monitor V2 (`Application.SetHighDpiMode`) |
| Settings file code | `JavaScriptSerializer` | `System.Text.Json` |
| Support | supported as long as the Windows version it runs on | .NET 10 is a long-term-support release (to November 2028) |

**Which should I use?**

- **Smallest footprint:** the 4.8 edition. It is a few hundred KB and uses the .NET Framework already on
  every Windows 10/11 PC.
- **Newest runtime:** the .NET 10 edition, either as one self-contained file you can copy anywhere, or as
  the small framework-dependent build if the Desktop Runtime is already installed.

## How one code base serves both

- **Shared code.** All code lives in `src/Shared` and is written in C# 7.3, which both compilers accept.
  Each edition's project includes it with
  `<Compile Include="..\Shared\**\*.cs" />` and adds only its start-up code and settings serializer.
- **APIs common to both.** The code uses only APIs that exist in both runtimes, including:
  - Windows Forms;
  - `System.IO.Compression` (for .xlsx and PDF compression);
  - `Microsoft.VisualBasic.FileIO` (Recycle Bin and Windows file-operation dialogs);
  - P/Invoke to `kernel32` for the scanners.
- **Shared settings file.** Both serializers read and write plain JSON with numeric enums, so either
  edition can open the other's file.
