# 02 · Build & install

## Requirements

* Windows 10 (1903+) or Windows 11, x64.
* To build: the **.NET 10 SDK**, `winget install Microsoft.DotNet.SDK.10` (or Visual Studio 2022 17.14+ / 2026).
  The same SDK also builds the .NET Framework 4.8 edition.
* To run the .NET 10 edition: the **.NET 10 Desktop Runtime**, `winget install Microsoft.DotNet.DesktopRuntime.10`.
  You don't need it if you build with `-SelfContained`.
* To run the .NET Framework 4.8 edition: nothing, because 4.8 is part of Windows 10/11.

## Build

```powershell
cd VailITVoice
.\scripts\Build-VailITVoice.ps1                 # both editions -> publish\Net10, publish\Net48
.\scripts\Build-VailITVoice.ps1 -Edition Net48  # just one
.\scripts\Build-VailITVoice.ps1 -Edition Net10 -SelfContained   # bundle the runtime (~185 MB)
```

| Output | Size | Needs |
|---|---|---|
| `publish\Net10` | ~21 MB | .NET 10 Desktop Runtime |
| `publish\Net10` with `-SelfContained` | ~185 MB | nothing |
| `publish\Net48` | ~23 MB | nothing (Windows 10/11) |

From Visual Studio, open `VailITVoice.sln`. The toolbar's framework dropdown switches between `net10.0-windows` and `net48`.
From the command line: `dotnet build src\VailITVoice -f net48` or `-f net10.0-windows`.

## Install

```powershell
.\scripts\Install-VailITVoice.ps1 -Edition Net10 [-DesktopShortcut] [-StartWithWindows]
```

This copies the edition to `%LOCALAPPDATA%\Programs\VailITVoice` and adds a Start-menu shortcut. Administrator rights
are not needed. You can also run `publish\<Edition>\VailITVoice.exe` directly from any folder.

## First run

1. **Choose a password** (at least 8 characters). It encrypts everything. There is no recovery.
2. The first ● Start **downloads the speech model** once (`ggml-base.en.bin`, ~142 MB) from Hugging Face into
   `%LOCALAPPDATA%\VailITVoice\models`. Progress shows in the status bar. If the PC is offline or behind a strict proxy,
   download the file yourself from `huggingface.co/ggerganov/whisper.cpp` and put it in that folder.
   Model files are named `ggml-<size>[.en].bin`.
3. The **recording reminder** appears. Copy the notice into the meeting chat if you like, then start.
4. Windows may ask for **microphone permission**: Settings → Privacy & security → Microphone →
   "Let desktop apps access your microphone" must be on.

## Upgrade

Build again and run the install script again. Your data folder is never touched.

## Uninstall

```powershell
.\scripts\Uninstall-VailITVoice.ps1              # keeps your data
.\scripts\Uninstall-VailITVoice.ps1 -RemoveData  # also deletes the encrypted database, models and settings
```

## Troubleshooting

| Symptom | Fix |
|---|---|
| "The .NET 10 Desktop Runtime was not found" | `winget install Microsoft.DotNet.DesktopRuntime.10`, or use the Net48 edition |
| No microphone lines | Check the Windows microphone privacy setting and the device in Settings → Audio. Watch the green level bar |
| No system-audio lines | Choose the output device you actually listen on (headset vs speakers) in Settings → Audio |
| Lines appear slowly / "falling behind" | Use the `tiny` model or more threads, or close other heavy apps |
| Quiet speakers are missed | Lower *Speech sensitivity* (e.g. 6 dB) in Settings → Audio |
| Hotkey message in status bar | Another app owns that combination. Choose another in Settings → Capture |
| Model download fails | Download the model manually (see First run, step 2) |
