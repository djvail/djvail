# 04 · Editing the code

## Layout

```
VailITVoice/
├─ VailITVoice.sln
├─ scripts/                    Build / Install / Uninstall (PowerShell)
├─ docs/
└─ src/VailITVoice/
   ├─ VailITVoice.csproj       ONE project, TargetFrameworks = net10.0-windows;net48
   ├─ app.manifest             per-monitor DPI awareness (pixel-exact captures)
   ├─ App.xaml(.cs)            start-up: settings → unlock → retention clean-up → main window
   ├─ Models/                  Conversation, Segment, Speaker, CaptureImage, Summary, AppSettings (JSON)
   ├─ Storage/Database.cs      SQLCipher + FTS5: schema, queries, search, retention, password change
   ├─ Audio/                   SourceRecorder (WASAPI + resampling), VoiceActivityDetector, AudioDevices
   ├─ Transcription/           ModelManager (download), WhisperEngine, RecordingSession (the live pipeline)
   ├─ Speakers/                VoiceFeatures (MFCC voice prints), SpeakerTracker (online clustering)
   ├─ Capture/                 ScreenCapture (GDI/PrintWindow), RegionSelectorWindow, HotkeyManager, Native (P/Invoke)
   ├─ Summaries/               Intervals, OfflineSummarizer, ClaudeSummarizer
   ├─ Export/PdfExporter.cs    MigraDoc/PDFsharp
   └─ Views/                   MainWindow (XAML), SettingsWindow, UnlockWindow, Dialogs, TimelineControl, row view-models
```

## Libraries (NuGet)

| Package | Why |
|---|---|
| `Whisper.net` + `Whisper.net.Runtime` | whisper.cpp bindings + native CPU build (Windows x64) |
| `NAudio.Wasapi` / `NAudio.Core` 2.2.1 | microphone and loopback capture (2.2.1 is the last version supporting .NET Framework) |
| `Microsoft.Data.Sqlite.Core` + `SQLitePCLRaw.bundle_e_sqlcipher` | SQLite with SQLCipher encryption and FTS5 |
| `PDFsharp-MigraDoc` | PDF layout, images, password |
| `Anthropic` | official Claude SDK for the optional AI summaries |

## Common changes

| I want to… | Look at |
|---|---|
| Change a default setting | `Models/AppSettings.cs` (existing users keep their `settings.json`) |
| Add a setting to the UI | `Views/SettingsWindow.cs`: add a control in a tab and copy it back in the Save handler |
| Tune speech detection | `Audio/VoiceActivityDetector.cs` (`-55 dB` floor, pre-roll, minimum speech) |
| Filter more Whisper "hallucinations" | `Transcription/WhisperEngine.cs` → `Hallucinations` / `Clean` |
| Improve speaker grouping | `Speakers/VoiceFeatures.cs` (features) and `SpeakerTracker.cs` (matching). A neural speaker embedding (ONNX) could replace `Extract` |
| Change the AI prompt or model list | `Summaries/ClaudeSummarizer.cs` (`Instructions`), `Views/SettingsWindow.cs` |
| Change the PDF look | `Export/PdfExporter.cs` → `DefineStyles` |
| Add a table / column | `Storage/Database.cs` → `Migrate()`. Use `CREATE … IF NOT EXISTS` / `ALTER TABLE ADD COLUMN` so old databases upgrade |
| Change colours / layout | `App.xaml` (shared styles), `Views/MainWindow.xaml` |

## Threads, briefly

* WASAPI raises `DataAvailable` on its own thread → `Decimator` → `VoiceActivityDetector` (locked).
* Phrases go into a `BlockingCollection`. **One** worker thread (`RecordingSession.WorkLoop`) transcribes and saves them.
* The worker raises `SegmentAdded`, and `MainWindow` marshals it with `Dispatcher.BeginInvoke`.
* `Database` serializes all access with a lock, because SQLite connections are not thread-safe.

## Debugging tips

* Run from Visual Studio with the target framework you want selected (`net10.0-windows` or `net48`).
* Delete `%APPDATA%\VailITVoice\settings.json` to get the defaults back.
* For a fresh database, rename `%LOCALAPPDATA%\VailITVoice\VailITVoice.db` (keep it if it holds data you need).
* To inspect the database, use **DB Browser for SQLite (SQLCipher edition)** with your password
  (SQLCipher 4 defaults).
* Logic that doesn't need Windows (database, search, summaries, voice detection, voice prints) can be compiled into a
  plain `net10.0` console app and tested on any OS. That's how it was verified during development.
