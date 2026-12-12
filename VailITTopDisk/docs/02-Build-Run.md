# Build and run

## Requirements

- **To build:** the .NET 10 SDK on Windows, macOS or Linux (`winget install Microsoft.DotNet.SDK.10`).
  It builds both editions; the .NET Framework reference assemblies are downloaded automatically from NuGet.
  Visual Studio 2022 17.14+ or 2026 also works: open `VailITTopDisk.sln`.
- **To run:** 64-bit Windows 10 or 11.

## Build

```powershell
.\scripts\Build-VailITTopDisk.ps1                       # both editions
.\scripts\Build-VailITTopDisk.ps1 -Edition Net48        # only the .NET Framework 4.8 edition
.\scripts\Build-VailITTopDisk.ps1 -Edition Net10 -FrameworkDependent
```

| Output | Size | Needs on the PC |
|---|---|---|
| `publish\Net10\VailITTopDisk.exe` (self-contained, default) | ~47 MB | nothing |
| `publish\Net10\` with `-FrameworkDependent` | ~0.5 MB | .NET 10 Desktop Runtime |
| `publish\Net48\VailITTopDisk.exe` + `.exe.config` | ~290 KB | nothing (.NET Framework 4.8 is part of Windows 10/11) |

Without the script:

```powershell
dotnet publish src\VailITTopDisk.Net10 -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish\Net10
dotnet build   src\VailITTopDisk.Net48 -c Release -o publish\Net48
```

## Run

Double-click `VailITTopDisk.exe`. There is nothing to install or uninstall. To remove it, delete the exe
and, if you like, the settings folder `%APPDATA%\VailITTopDisk`.

| Start with | Does |
|---|---|
| `VailITTopDisk.exe /demo` | opens with the demo data loaded |

### Administrator rights

The app starts as a normal user. **Run as administrator** on the toolbar (or **Tools > Restart as
administrator**) restarts it elevated, which:

- reads folders that normal users cannot, such as other users' profiles and parts of `C:\Windows`;
- enables the fast NTFS scan, if it is chosen in Settings.

### Portable use

Put a file named `VailITTopDisk.settings.json` next to the exe; an empty file is fine. The app then keeps
its settings there instead of in `%APPDATA%`, which suits a USB stick.

### Windows SmartScreen

The exe is not code-signed, so the first run may show "Windows protected your PC". Choose **More info >
Run anyway**, or sign the exe with your own certificate (`signtool sign /a /fd SHA256 ...`).

## Keyboard

| Key | Action |
|---|---|
| F5 | Scan |
| Esc | Stop the scan (keeps what was found) |
| Ctrl+E | Export report |
| Enter (file list) | Open the containing folder |
| Ctrl+C (file list) | Copy the selected paths |
| Ctrl+A (file list) | Select all |
| Delete (file list) | Move to Recycle Bin (if allowed in Settings) |
| Shift+Delete (file list) | Delete permanently (if Full mode is allowed) |
| Backspace, mouse back button (map) | Zoom out |
