using System;
using System.Collections.Generic;
using VailITVoice.Models;

namespace VailITVoice.Audio
{
    /// <summary>One spoken phrase cut out of the audio stream, ready for transcription.</summary>
    public sealed class Utterance
    {
        public AudioSource Source { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public float[] Samples { get; set; } = Array.Empty<float>();   // 16 kHz mono
    }

    /// <summary>
    /// Energy-based voice-activity detection with an adaptive noise floor.
    /// Whisper only runs when somebody is talking, which is what keeps CPU use near zero in silence.
    /// </summary>
    public sealed class VoiceActivityDetector
    {
        const int Rate = 16000;
        const int Frame = 480;                       // 30 ms
        readonly AudioSource _source;
        readonly Action<Utterance> _onUtterance;
        readonly int _silenceFrames, _maxFrames, _preRollFrames, _minSpeechFrames;
        readonly double _thresholdDb;

        readonly float[] _frame = new float[Frame];
        int _frameFill;
        double _noiseDb = -60;
        readonly Queue<float[]> _preRoll = new Queue<float[]>();
        List<float[]>? _current;
        int _speechFrames, _silenceRun;
        DateTime _startUtc;
        readonly object _lock = new object();
        DateTime _lastSamplesUtc = DateTime.UtcNow;

        public VoiceActivityDetector(AudioSource source, AppSettings s, Action<Utterance> onUtterance)
        {
            _source = source; _onUtterance = onUtterance;
            _silenceFrames = Math.Max(5, s.SilenceMs / 30);
            _maxFrames = Math.Max(100, s.MaxUtteranceSeconds * 1000 / 30);
            _preRollFrames = 7;           // ~200 ms kept before speech starts
            _minSpeechFrames = 10;        // ~300 ms of real speech required
            _thresholdDb = s.VadSensitivityDb;
        }

        public bool IsSpeaking { get { lock (_lock) return _current != null; } }

        public void AddSamples(float[] data, int count)
        {
            lock (_lock)
            {
                _lastSamplesUtc = DateTime.UtcNow;
                for (int i = 0; i < count; i++)
                {
                    _frame[_frameFill++] = data[i];
                    if (_frameFill == Frame) { ProcessFrame(); _frameFill = 0; }
                }
            }
        }

        /// <summary>Called by a timer: loopback capture sends NO data while nothing plays, so close any open phrase.</summary>
        public void Tick()
        {
            lock (_lock)
            {
                if (_current != null && (DateTime.UtcNow - _lastSamplesUtc).TotalMilliseconds > 400) Emit();
            }
        }

        public void Flush() { lock (_lock) { if (_current != null) Emit(); } }

        void ProcessFrame()
        {
            double sum = 0;
            for (int i = 0; i < Frame; i++) sum += _frame[i] * _frame[i];
            double rms = Math.Sqrt(sum / Frame);
            double db = 20 * Math.Log10(rms + 1e-9);

            bool speech = db > _noiseDb + _thresholdDb && db > -55;

            // Noise floor: falls quickly, rises slowly (so speech doesn't become "noise").
            if (!speech || _current == null)
                _noiseDb = db < _noiseDb ? _noiseDb * 0.9 + db * 0.1 : _noiseDb * 0.995 + db * 0.005;
            if (_noiseDb < -75) _noiseDb = -75;

            var copy = (float[])_frame.Clone();
            if (_current == null)
            {
                _preRoll.Enqueue(copy);
                while (_preRoll.Count > _preRollFrames) _preRoll.Dequeue();
                if (speech)
                {
                    _current = new List<float[]>(_preRoll);
                    _startUtc = DateTime.UtcNow.AddMilliseconds(-30 * _preRoll.Count);
                    _preRoll.Clear();
                    _speechFrames = 1; _silenceRun = 0;
                }
            }
            else
            {
                _current.Add(copy);
                if (speech) { _speechFrames++; _silenceRun = 0; } else _silenceRun++;
                if (_silenceRun >= _silenceFrames || _current.Count >= _maxFrames) Emit();
            }
        }

        void Emit()
        {
            var frames = _current!;
            _current = null;
            int speech = _speechFrames;
            _speechFrames = 0; _silenceRun = 0;
            if (speech < _minSpeechFrames) return;

            var samples = new float[frames.Count * Frame];
            for (int i = 0; i < frames.Count; i++) Array.Copy(frames[i], 0, samples, i * Frame, Frame);
            var u = new Utterance
            {
                Source = _source, StartUtc = _startUtc,
                EndUtc = _startUtc.AddMilliseconds(samples.Length * 1000.0 / Rate), Samples = samples
            };
            _onUtterance(u);
        }
    }
}
