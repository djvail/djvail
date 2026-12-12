using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VailITVoice.Models;

namespace VailITVoice.Audio
{
    /// <summary>
    /// Records ONE source (microphone or system loopback) with WASAPI, converts it to
    /// 16 kHz mono float (what Whisper wants) and feeds the voice-activity detector.
    /// WASAPI shared mode is the lightest way to capture audio on Windows: no drivers, no mixing.
    /// </summary>
    public sealed class SourceRecorder : IDisposable
    {
        public AudioSource Source { get; }
        public VoiceActivityDetector Vad { get; }
        /// <summary>Latest input level 0..1 for the UI meters.</summary>
        public float Level { get; private set; }
        public string DeviceName { get; private set; } = "";

        readonly WasapiCapture _capture;
        readonly Decimator _decimator;
        readonly WaveFormat _fmt;
        float[] _mono = new float[0];

        public SourceRecorder(AudioSource source, string? deviceId, VoiceActivityDetector vad)
        {
            Source = source; Vad = vad;
            if (source == AudioSource.Microphone)
            {
                var dev = AudioDevices.Get(DataFlow.Capture, deviceId);
                DeviceName = dev.FriendlyName;
                _capture = new WasapiCapture(dev, true, 100);
            }
            else
            {
                var dev = AudioDevices.Get(DataFlow.Render, deviceId);
                DeviceName = dev.FriendlyName;
                _capture = new WasapiLoopbackCapture(dev);
            }
            _fmt = _capture.WaveFormat;
            _decimator = new Decimator(_fmt.SampleRate, 16000);
            _capture.DataAvailable += OnData;
        }

        public void Start() => _capture.StartRecording();
        public void Stop() { try { _capture.StopRecording(); } catch { } Vad.Flush(); }

        void OnData(object? sender, WaveInEventArgs e)
        {
            int ch = _fmt.Channels;
            int bytesPerSample = _fmt.BitsPerSample / 8;
            int frames = e.BytesRecorded / (bytesPerSample * ch);
            if (frames <= 0) return;
            if (_mono.Length < frames) _mono = new float[frames];

            bool isFloat = _fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                           (_fmt.Encoding == WaveFormatEncoding.Extensible && _fmt.BitsPerSample == 32);
            float peak = 0;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++)
                {
                    int o = (f * ch + c) * bytesPerSample;
                    float v;
                    if (isFloat) v = BitConverter.ToSingle(e.Buffer, o);
                    else if (bytesPerSample == 2) v = BitConverter.ToInt16(e.Buffer, o) / 32768f;
                    else if (bytesPerSample == 3) v = ((e.Buffer[o] << 8 | e.Buffer[o + 1] << 16 | e.Buffer[o + 2] << 24) >> 8) / 8388608f;
                    else v = BitConverter.ToInt32(e.Buffer, o) / 2147483648f;
                    sum += v;
                }
                float m = sum / ch;
                _mono[f] = m;
                float a = m < 0 ? -m : m;
                if (a > peak) peak = a;
            }
            Level = Level * 0.6f + peak * 0.4f;
            _decimator.Process(_mono, frames, Vad.AddSamples);
        }

        public void Dispose()
        {
            _capture.DataAvailable -= OnData;
            _capture.Dispose();
        }
    }

    /// <summary>
    /// Very small streaming resampler: averages the input samples that fall into each output sample
    /// (a box low-pass + decimation). Good enough for speech at 48k/44.1k -> 16k and nearly free on CPU.
    /// </summary>
    public sealed class Decimator
    {
        readonly double _step;      // input samples per output sample
        double _pos;                // fractional position within the current output sample
        double _acc; int _accN;
        float[] _out = new float[4096];

        public Decimator(int inRate, int outRate) { _step = (double)inRate / outRate; }

        public void Process(float[] input, int count, Action<float[], int> sink)
        {
            int needed = (int)(count / _step) + 2;
            if (_out.Length < needed) _out = new float[needed];
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                _acc += input[i]; _accN++;
                _pos += 1.0;
                if (_pos >= _step)
                {
                    _out[n++] = (float)(_acc / _accN);
                    _acc = 0; _accN = 0; _pos -= _step;
                }
            }
            if (n > 0) sink(_out, n);
        }
    }
}
