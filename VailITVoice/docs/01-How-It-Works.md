# 01 · How VailITVoice works

## The big picture

```
 ┌──────────────┐   ┌──────────────┐
 │ Microphone   │   │ System audio │  WASAPI shared mode (mic) and WASAPI loopback (speakers)
 └──────┬───────┘   └──────┬───────┘
        │ 48 kHz float     │
        ▼                  ▼
   Decimator → 16 kHz mono (both sources separately)
        ▼                  ▼
   Voice activity detector (energy + adaptive noise floor) → cuts out each spoken phrase
        └────────┬─────────┘
                 ▼
         Queue (max 200 phrases)
                 ▼
   Whisper (whisper.cpp) on ONE background thread at below-normal priority
                 ▼
   Echo filter → Speaker tracker (Me / Others or Speaker 1, 2, 3…)
                 ▼
   Encrypted SQLite (SQLCipher): segment text + audio + speaker
                 ▼
   UI: transcript, timeline, status bar · Offline summary every interval
```

Source files: `Audio/SourceRecorder.cs`, `Audio/VoiceActivityDetector.cs`, `Transcription/RecordingSession.cs`,
`Transcription/WhisperEngine.cs`, `Speakers/*`, `Storage/Database.cs`.

## Why it stays light

* **No transcription during silence.** The voice-activity detector (VAD) only sends phrases that contain at least
  ~300 ms of speech, so Whisper is idle most of the time. Loopback capture delivers no data at all while nothing plays.
* **One model, one thread.** Phrases are transcribed one at a time on a single `BelowNormal` thread using at most
  4 CPU threads (half your cores by default), so the rest of the PC stays responsive.
* **Small model by default.** `base.en` (142 MB on disk, ~250 MB RAM while loaded) is a good balance of accuracy and speed.
  `tiny` is lighter, and `small` or `medium` are more accurate. You can re-transcribe later with a bigger one.
* **Cheap UI.** The transcript list is virtualized, and the timeline is drawn with one `OnRender` call instead of one element per bar.
* **Status bar** shows the app's own CPU % and RAM so you can see the cost.

## Audio sources

* **Microphone** uses `WasapiCapture` on the chosen (or default communications) microphone.
* **System audio** uses `WasapiLoopbackCapture` on the chosen (or default) output device. That is everything
  you hear: meeting apps, browsers and media players.
* Each source has its **own** VAD and speaker tracker, so "what I said" and "what they said" are always separated
  without any audio analysis.
* **Echo filter.** If you use speakers instead of headphones, your microphone also hears the call. A microphone line
  whose words mostly match (≥ 55 %) a system line within ±4 s is dropped, or removed if it arrived first.

## Speakers

* Without identification: microphone → **Me**, system audio → **Others**.
* With identification (Settings → Speakers), each phrase gets a small **voice print**: the mean and spread of
  12 MFCC coefficients over its voiced frames (`Speakers/VoiceFeatures.cs`). It is compared with each known speaker's
  running average (cosine similarity). If none is close enough (threshold 0.82 by default), a new **Speaker N** is created.
* It is deliberately lightweight: no neural network and no extra download. It works well for a handful of clearly
  different voices and can confuse similar ones. Fix mistakes with right-click → *Change speaker*, and rename speakers
  by clicking their chip.

## Intervals, timestamps and conversations

* The **interval** (default 5 minutes) is aligned to the clock: 14:00, 14:05, 14:10…
* The transcript shows a date-time stamp row at the start of every interval, and every line shows its own time.
* **Summaries are per interval**, plus one overall summary. While recording, the offline summary is regenerated
  at every interval boundary, so search finds it right away.
* A **conversation** starts when you press ● Start or ＋ New conversation. Optionally, a long silence (Settings →
  Conversations) starts a new one automatically. Each conversation has a colour, title, tags, consent time,
  an "Allow cloud AI" flag and a "Keep audio" flag.

## Summaries

| | Offline (default) | AI (optional) |
|---|---|---|
| Where | On your PC, instant | Claude via the Anthropic API, with your key |
| What | Length, speakers with talk-time %, key topics, the most informative sentences overall and per interval, and the captures taken in each interval | A short summary plus key points, decisions, action items, open questions and **what the screen captures show**, overall and per interval |
| How | Sentences are scored by how often their important words occur in the whole conversation (extractive summary) | The transcript and the images (resized to at most 1568 px, JPEG) go in one request. The reply comes back in marked sections and is stored per interval |
| When | Automatically each interval, on stop, or with ↻ Summarize | Only when you click ✨ AI summary and confirm |

The AI request turns on Anthropic's server-side fallback: if the model's safety filter declines, the API retries on its
recommended fallback model. If it still declines, VailITVoice shows a message.

## Storage and encryption

Everything is in **one file**, `%LOCALAPPDATA%\VailITVoice\VailITVoice.db`, encrypted with **SQLCipher**
(AES-256 page encryption, with the key derived from your password using PBKDF2). Without the password the file is
random bytes, with not even the "SQLite format" header.

| Table | Contents |
|---|---|
| `conversations` | title, colour, start/end, consent time, tags, notes, allow-cloud, keep-audio, language |
| `speakers` | label, colour, voice-print centroid, per conversation and source |
| `segments` | one transcript line: speaker, source, start/end, text, language |
| `audio` | the 16 kHz 16-bit audio of each line (≈ 115 MB per hour per source) |
| `captures` | screen captures as PNG blobs, with time, kind and caption |
| `summaries` | offline and AI summaries, overall and per interval |
| `settings` | secrets, currently just the AI API key |
| `segments_fts`, `summaries_fts` | FTS5 full-text indexes, kept in sync by triggers |

Non-secret preferences are in `%APPDATA%\VailITVoice\settings.json`. Speech models are in `%LOCALAPPDATA%\VailITVoice\models`.

**Retention.** At start-up, audio older than *Delete audio after* (default 30 days) is removed, and so are whole
conversations older than *Delete conversations after* (default never). The file is then compacted.
Transcripts, captures and summaries stay until you delete them.

## PDF export

`Export/PdfExporter.cs` builds the document with MigraDoc and PDFsharp: a header (title, date, length, speakers,
tags, consent), the chosen summary, then each interval with its summary, a transcript table (time · speaker in their
colour · text) and the captures inline, scaled to the page. You can set a PDF password, and the PDF is then
encrypted by PDFsharp.
