# 03 · Using VailITVoice & settings

## The window

```
┌ Toolbar: ● Start  ＋ New conversation │ 🎤 Mic ▮▮  🔊 System ▮▮ │ ✂ Clip region  🗔 Window  🖥 Screen │ 📄 Export PDF  ⚙ Settings ┐
├──────────────────────┬──────────────────────────────────────────────────┬─────────────────────────┤
│ 🔍 Search…           │ ■ Title of conversation                    🗑     │ ↻ Summarize ✨ AI  ⟲ Re- │
│ [Search everything ▾]│ Tags: …            ☐ Keep audio ☐ Allow cloud AI │ ┌ Offline │ AI ┐        │
│ CONVERSATIONS        │ [Me] [Speaker 1] [Speaker 2]   ← click to rename │ Overall                 │
│ ▌Weekly sync         │ ┌ timeline: 14:00  14:05  14:10  ▼📷 ──────────┐ │ • …                     │
│ ▌Client call         │ │ Me        ▬ ▬▬   ▬                          │ │ 14:00 – 14:05           │
│ ▌…                   │ │ Speaker 1   ▬▬▬    ▬▬ ▬                     │ │ • …  [thumb][thumb]     │
│                      │ └──────────────────────────────────────────────┘ │                         │
│                      │ ── Friday, 2026-12-11 14:05 – 14:10 ──           │                         │
│                      │ 14:05:12 🔊 Speaker 1  Let's look at the numbers │                         │
│                      │ ┌ 📷 14:05:40 · Region · Budget slide ┐          │                         │
│                      │ └ [image] ─────────────────────────────┘          │                         │
├──────────────────────┴──────────────────────────────────────────────────┴─────────────────────────┤
│ ● REC │ ⏱ 00:12:41 │ Interval 14:10–14:15 (3 × 5 min) │ 84 lines · 1 203 words · 2 captures │ Queue 0 │ Whisper base · en · offline │ CPU 3% · RAM 310 MB │
└───────────────────────────────────────────────────────────────────────────────────────────────────┘
```

* **Left**: conversations, newest first, each with its colour, date, length and tags. Type in the search box to switch
  the list to search results.
* **Middle**: the selected conversation. Its title, tags and colour (the square button) are editable, and you can click
  a speaker chip to rename that speaker. The **timeline** shows who spoke when; click it to jump. Then the transcript,
  with a date-time stamp every interval.
* **Right**: offline and AI summaries, overall and per interval, with thumbnails of the captures in each interval.
* **Status bar**: recording state, conversation length, current interval, counts, transcription queue, model, the app's
  CPU and RAM use, and messages.

Right-click (or double-click) a transcript line to **copy**, **edit** the text, **change speaker** or **delete** it.
On a capture you can edit its **caption** (used in summaries and the PDF), copy, open full size or delete it.

## Hotkeys (work system-wide, even from the tray)

| Default | Action |
|---|---|
| Ctrl+Shift+Space | Start / stop recording |
| Ctrl+Shift+R | Clip a region (drag a rectangle; Esc cancels) |
| Ctrl+Shift+W | Capture the **active** window (or opens a window picker when VailITVoice itself is active) |
| Ctrl+Shift+S | Capture all screens |

Captures go to the conversation being recorded. When nothing is recording they go to the selected conversation,
or to a new one if none is selected.

## Search

* Searches **everything**, **full transcripts only** or **summaries only** (offline and AI).
* Every word must appear, and words match as prefixes: `budg q3` finds "budget … Q3 numbers".
* Use quotes for exact phrases: `"action item"`.
* Click a result to open the conversation at that line, or at the matching summary.

## Export

📄 **Export PDF** lets you choose: summary (AI if available, else offline), interval summaries, full transcript,
screen captures, and an optional **PDF password**.

## Re-processing

* **⟲ Re-transcribe** runs Whisper again on the saved audio, offline, with a model and language you choose.
  For example, use `small` or `medium` for a hard-to-hear call, or switch the language.
* **✨ AI summary** (optional) sends the transcript and captures to the AI model. Run it again any time, for example
  after renaming speakers or fixing lines. It replaces the previous AI summary.

## Settings

| Tab | Setting | Default | Notes |
|---|---|---|---|
| Audio | Microphone / System audio, devices | both on, Windows defaults | Any combination |
| | Remove echo | on | Use headphones to avoid echo entirely |
| | Pause that ends a line | 700 ms | Longer = fewer, longer lines |
| | Speech sensitivity | 9 dB | Lower picks up quieter speech |
| | Longest line | 25 s | Whisper works on ≤ 30 s chunks |
| Transcription | Model size | base | tiny / base / small / medium |
| | Language | en | `auto` detects; other languages use the multilingual model |
| | CPU threads | 0 (auto) | Auto = half the cores, max 4 |
| Speakers | Identify remote speakers | on | Speaker 1, 2, 3… for system audio |
| | Identify in-room speakers | off | Me / Room 1 / Room 2 for the microphone |
| | Voice match threshold | 0.82 | Higher = more speakers |
| | Maximum speakers | 8 | Per source |
| Conversations | Interval | 5 min | Timestamps and interval summaries |
| | New conversation after silence | off | e.g. 10 minutes |
| Capture | Hide while capturing, hotkeys | on | See above |
| Privacy & retention | Keep audio | on | Needed to re-transcribe |
| | Delete audio after | 30 days | Transcripts are kept |
| | Delete conversations after | never | |
| | Recording reminder & notice text | on | See Consent |
| | Change database password | | Re-encrypts the database |
| AI (optional) | Enable, API key, model, effort, max images | off, Claude Opus 5.5, medium, 20 | The key is stored inside the encrypted database |
| Window | Minimize to tray, start minimized | on, off | |

### Using the AI option

1. Get an API key at **console.anthropic.com** → API Keys.
2. Settings → AI (optional): tick *Enable AI summaries* and paste the key.
3. On a conversation, tick **Allow cloud AI** (per conversation; off by default), then click **✨ AI summary**.
   A confirmation shows how many lines and images will be sent.

Model choice: **Opus** is the most detailed, **Sonnet** is faster and cheaper, and **Haiku** is the cheapest.
Costs depend on transcript length and the number of images. A 1-hour meeting is roughly 15–20k words of text.

## Consent

Recording or transcribing people without their knowledge is illegal in many places. Some require **everyone's**
consent (for example several US states, and many countries under privacy laws such as the GDPR), and many employers
have their own rules. VailITVoice helps you stay on the right side of that:

* **Reminder when you start** (on by default), with a ready-to-paste notice and a *Copy notice* button.
* "All participants have been informed" is stored with the conversation and printed in the PDF.
* A visible **● REC** in the title bar, status bar and tray tooltip while recording.
* Recommendations:
  * Say or post the notice at the start of each call. Many meeting apps also show their own recording banner,
    but VailITVoice records locally and doesn't trigger it.
  * Keep only what you need. The defaults delete audio after 30 days, and you can untick *Keep audio* per conversation.
  * Only use **Allow cloud AI** for conversations where sending the content to a third-party service is acceptable.

This is general information, not legal advice.
