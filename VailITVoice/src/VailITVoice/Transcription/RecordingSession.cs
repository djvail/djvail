using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VailITVoice.Audio;
using VailITVoice.Models;
using VailITVoice.Speakers;
using VailITVoice.Storage;

namespace VailITVoice.Transcription
{
    /// <summary>
    /// The live pipeline:
    ///   WASAPI (mic / loopback) -> 16 kHz mono -> voice detector -> queue -> Whisper (1 background thread, low priority)
    ///   -> speaker tracker -> encrypted database -> UI event.
    /// </summary>
    public sealed class RecordingSession : IDisposable
    {
        readonly Database _db;
        readonly AppSettings _s;
        readonly WhisperEngine _engine;
        readonly List<SourceRecorder> _recorders = new List<SourceRecorder>();
        readonly BlockingCollection<Utterance> _queue = new BlockingCollection<Utterance>(new ConcurrentQueue<Utterance>(), 200);
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        readonly Thread _worker;
        readonly Timer _tick;
        readonly Func<Conversation> _newConversation;
        SpeakerTracker _speakers;
        DateTime _lastSpeechUtc = DateTime.UtcNow;
        readonly LinkedList<Segment> _recent = new LinkedList<Segment>();   // for echo suppression

        public Conversation Conversation { get; private set; }
        public int QueueLength => _queue.Count;
        public IReadOnlyList<SourceRecorder> Recorders => _recorders;
        public bool Busy { get; private set; }

        public event Action<Segment, Speaker>? SegmentAdded;
        public event Action<long>? SegmentRemoved;
        public event Action<Conversation>? ConversationChanged;
        public event Action<string>? Error;

        public RecordingSession(Database db, AppSettings s, WhisperEngine engine, Conversation conversation, Func<Conversation> newConversation)
        {
            _db = db; _s = s; _engine = engine; Conversation = conversation; _newConversation = newConversation;
            _speakers = new SpeakerTracker(db, s, conversation.Id);

            if (s.CaptureMicrophone)
                _recorders.Add(new SourceRecorder(AudioSource.Microphone, s.MicrophoneDeviceId,
                    new VoiceActivityDetector(AudioSource.Microphone, s, Enqueue)));
            if (s.CaptureSystem)
                _recorders.Add(new SourceRecorder(AudioSource.System, s.SystemDeviceId,
                    new VoiceActivityDetector(AudioSource.System, s, Enqueue)));
            if (_recorders.Count == 0) throw new InvalidOperationException("Select at least one audio source (microphone and/or system audio).");

            _worker = new Thread(WorkLoop) { IsBackground = true, Name = "VailITVoice transcription", Priority = ThreadPriority.BelowNormal };
            _tick = new Timer(_ => { foreach (var r in _recorders) r.Vad.Tick(); }, null, 250, 250);
        }

        public void Start()
        {
            _worker.Start();
            foreach (var r in _recorders) r.Start();
        }

        /// <summary>Stops recording, then finishes transcribing whatever is still queued.</summary>
        public async Task StopAsync()
        {
            _tick.Change(Timeout.Infinite, Timeout.Infinite);
            foreach (var r in _recorders) r.Stop();
            _queue.CompleteAdding();
            await Task.Run(() => _worker.Join(TimeSpan.FromMinutes(2))).ConfigureAwait(false);
        }

        /// <summary>Begin a new conversation without stopping the microphones.</summary>
        public void SwitchTo(Conversation c)
        {
            Conversation = c;
            _speakers = new SpeakerTracker(_db, _s, c.Id);
            lock (_recent) _recent.Clear();
        }

        void Enqueue(Utterance u)
        {
            if (!_queue.IsAddingCompleted && !_queue.TryAdd(u))
                Error?.Invoke("Transcription is falling behind; a phrase was skipped. Try a smaller model.");
        }

        void WorkLoop()
        {
            try
            {
                foreach (var u in _queue.GetConsumingEnumerable())
                {
                    Busy = true;
                    try { Handle(u); }
                    catch (Exception ex) { Error?.Invoke("Transcription error: " + ex.Message); }
                    finally { Busy = false; }
                }
            }
            catch (Exception ex) { Error?.Invoke(ex.Message); }
        }

        void Handle(Utterance u)
        {
            var result = _engine.TranscribeAsync(u.Samples, _cts.Token).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(result.Text)) return;

            // Auto-split conversations after a long silence.
            if (_s.AutoNewConversationAfterMinutes > 0 &&
                (u.StartUtc - _lastSpeechUtc).TotalMinutes >= _s.AutoNewConversationAfterMinutes)
            {
                var old = Conversation;
                old.EndedUtc = _lastSpeechUtc; _db.UpdateConversation(old);
                SwitchTo(_newConversation());
                ConversationChanged?.Invoke(Conversation);
            }
            _lastSpeechUtc = u.EndUtc;

            if (_s.SuppressEcho && IsEcho(u, result.Text)) return;

            var speaker = _speakers.Assign(u.Source, u.Samples);
            var seg = new Segment
            {
                ConversationId = Conversation.Id, SpeakerId = speaker.Id, Source = u.Source,
                StartUtc = u.StartUtc, EndUtc = u.EndUtc, Text = result.Text, Language = result.Language
            };
            bool keep = _s.KeepAudio && Conversation.KeepAudio;
            _db.AddSegment(seg, keep ? u.Samples : null);
            lock (_recent)
            {
                _recent.AddLast(seg);
                while (_recent.Count > 30) _recent.RemoveFirst();
            }
            SegmentAdded?.Invoke(seg, speaker);
        }

        /// <summary>
        /// If you use speakers (not headphones) the microphone also hears the call.
        /// A mic phrase whose words mostly match a system phrase at the same time is an echo: drop it.
        /// </summary>
        bool IsEcho(Utterance u, string text)
        {
            List<Segment> near;
            lock (_recent)
                near = _recent.Where(s => s.Source != u.Source &&
                                          s.StartUtc < u.EndUtc.AddSeconds(4) && s.EndUtc > u.StartUtc.AddSeconds(-4)).ToList();
            foreach (var other in near)
            {
                if (Similarity(other.Text, text) < 0.55) continue;
                if (u.Source == AudioSource.Microphone) return true;
                // system phrase arrived after its mic echo: remove the echo instead
                _db.DeleteSegment(other.Id);
                lock (_recent) _recent.Remove(other);
                SegmentRemoved?.Invoke(other.Id);
            }
            return false;
        }

        static double Similarity(string a, string b)
        {
            var wa = Words(a); var wb = Words(b);
            if (wa.Count == 0 || wb.Count == 0) return 0;
            int inter = wa.Count(wb.Contains);
            return (double)inter / Math.Min(wa.Count, wb.Count);
        }

        static HashSet<string> Words(string s) => new HashSet<string>(
            new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        public void Dispose()
        {
            _cts.Cancel();
            _tick.Dispose();
            foreach (var r in _recorders) { try { r.Dispose(); } catch { } }
            _queue.Dispose();
        }
    }
}
