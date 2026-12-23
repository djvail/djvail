# VailITVoice

A lightweight Windows app that listens to your **microphone**, your **system audio** (whatever your PC plays:
Teams, Zoom, Meet, a browser, a video), or **both**, and turns it into a live, timestamped transcript. You can drop
**screen captures** (a dragged region, a window or the whole screen) into the conversation at any moment.
It writes **summaries** (offline by default, or more detailed ones from a frontier AI model that also reads your
captures), lets you **search** every transcript and summary, and **exports PDFs** with the text and images.
Everything it stores is **encrypted** with your password.

![VailITVoice window layout (illustration)](docs/layout.png)

*Illustration of the main window: conversations on the left, the speaker timeline and live transcript in the middle, summaries on the right, the status bar at the bottom.*

## Highlights

| | |
|---|---|
| **Offline first** | Speech recognition runs on your PC with Whisper (whisper.cpp). Nothing leaves the computer unless you ask for an AI summary. |
| **Mic, system or both** | Each source is captured separately with WASAPI, so lines are labelled 🎤 *Me* or 🔊 *Others*, with no extra processing. |
| **Speakers 1, 2, 3…** | Optional, lightweight offline voice grouping splits remote audio into *Speaker 1, Speaker 2…* (and optionally the room). Click a name to rename it, e.g. "Speaker 2" → "Dana". |
| **Regular timestamps** | Every line has its time; a date-time stamp is placed every *N* minutes (default 5). Summaries are produced per interval too. |
| **Visual tracking** | A colour-coded conversation list, plus a timeline with one lane per speaker, bars where each person talked, 📷 markers for captures and interval ticks. Click the timeline to jump there. |
| **Status bar** | Recording state, conversation length, current interval, lines/words/captures, transcription queue, model, and the app's own CPU and RAM use. |
| **Screen captures** | ✂ Clip region (Ctrl+Shift+R), 🗔 Window (Ctrl+Shift+W = active window), 🖥 Screen (Ctrl+Shift+S). They appear inline at the moment they were taken. |
| **Summaries** | *Offline*: instant, picks the most informative sentences per interval, with speakers, topics and captures. *AI (optional)*: Claude reads the transcript **and the images** and writes key points, decisions, action items and per-interval notes. |
| **Search** | Full-text search (SQLite FTS5) over every transcript, every summary, or both. Prefix matching and "exact phrases". Click a result to jump to the line. |
| **PDF export** | Title, summary, then each interval with its summary, the timestamped transcript and the captures inline. Optional PDF password. |
| **Encryption** | One SQLCipher (AES-256) database holds the transcripts, audio, images, summaries and your AI key. Without the password it's unreadable. |
| **Re-processing** | Audio is kept (encrypted) by default, so you can **re-transcribe** with a bigger model or another language, or **reprocess with AI** later. Audio is deleted automatically after 30 days (configurable). |
| **Consent** | A recording reminder with a ready-to-paste notice, a ● REC indicator in the title bar and tray, and the time participants were informed stored with the conversation and printed in the PDF. |
| **Lightweight** | ~21 MB app. Whisper only runs while someone is speaking (voice detection), on one low-priority thread. It sits in the tray. |

Like VailITMonitor, it comes in **two editions built from one project**, so you can compare them:

| | .NET 10 edition | .NET Framework 4.8 edition |
|---|---|---|
| Target | `net10.0-windows` | `net48` |
| Runtime | .NET 10 Desktop Runtime (or bundled with `-SelfContained`) | Built into Windows 10/11 |
| Output | `publish\Net10` | `publish\Net48` |

Both editions use the same code, database, settings and features. The few places where they differ are explained in
[05 Framework vs modern .NET](docs/05-Framework-vs-Modern-NET.md).

## Ready-built packages

| Zip | Size | Needs |
|---|---|---|
| `VailITVoice-1.0.0-Net48.zip` | ~9 MB | nothing (Windows 10/11) |
| `VailITVoice-1.0.0-Net10.zip` | ~8 MB | .NET 10 Desktop Runtime (`winget install Microsoft.DotNet.DesktopRuntime.10`) |
| `VailITVoice-1.0.0-Net10-SelfContained.zip` | ~77 MB | nothing (runtime included) |

Unblock the zip (Properties → Unblock), extract it, and follow `INSTALL.txt`. If you use a package, skip step 1 below.
To make the zips yourself, run the build script.

## Quick start

```powershell
# 1. Build (needs the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10)
.\scripts\Build-VailITVoice.ps1

# 2. Install for your user (Start menu shortcut; no admin needed)
.\scripts\Install-VailITVoice.ps1 -Edition Net10 -DesktopShortcut
#    The .NET 10 edition needs:  winget install Microsoft.DotNet.DesktopRuntime.10
#    (or build with -SelfContained, or use the Net48 edition)

# 3. Start VailITVoice, choose a password, press ● Start.
#    The first start downloads the speech model once (base.en, about 142 MB).
```

Remove it with `.\scripts\Uninstall-VailITVoice.ps1`. Your data is kept unless you add `-RemoveData`.

## Documentation

| Guide | What's in it |
|---|---|
| [01 How it works](docs/01-How-It-Works.md) | Architecture, audio pipeline, speakers, intervals, summaries, storage and encryption |
| [02 Build & install](docs/02-Build-Install.md) | Building both editions, installing, first run, upgrading, uninstalling |
| [03 Using VailITVoice & settings](docs/03-Using-And-Settings.md) | The window, hotkeys, captures, search, export, every setting, privacy and consent |
| [04 Editing the code](docs/04-Editing-The-Code.md) | Project layout, where to change things, debugging tips |
| [05 Framework vs modern .NET](docs/05-Framework-vs-Modern-NET.md) | What multi-targeting is, and every place the two editions differ |

## Privacy at a glance

* Offline by default. The only network traffic is the one-time speech model download, plus AI summaries **if you
  turn them on, mark the conversation "Allow cloud AI", and confirm the request**. The confirmation shows how many
  lines and images will be sent.
* Everything is stored in one encrypted file: `%LOCALAPPDATA%\VailITVoice\VailITVoice.db`.
* There is **no password recovery**. Keep your password somewhere safe.
* Always follow the recording-consent laws and workplace policies that apply to you (see [03](docs/03-Using-And-Settings.md#consent)).
