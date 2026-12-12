using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;

namespace VailITVoice.Transcription
{
    /// <summary>Wraps whisper.cpp. One model in memory, one phrase at a time (keeps RAM and CPU predictable).</summary>
    public sealed class WhisperEngine : IDisposable
    {
        readonly WhisperFactory _factory;
        readonly WhisperProcessor _processor;
        readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        public string ModelPath { get; }
        public string Language { get; }

        static readonly Regex Noise = new Regex(@"\[[^\]]*\]|\([^\)]*\)|♪+|\*[^*]*\*", RegexOptions.Compiled);
        static readonly HashSet<string> Hallucinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "you", "thank you.", "thanks for watching!", "thank you for watching.", "bye.", ".", "okay.", "so"
        };

        public WhisperEngine(string modelPath, string language, int threads)
        {
            ModelPath = modelPath; Language = string.IsNullOrWhiteSpace(language) ? "en" : language;
            if (threads <= 0) threads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
            _factory = WhisperFactory.FromPath(modelPath);
            var b = _factory.CreateBuilder().WithThreads(threads).WithNoContext().WithSingleSegment();
            b = Language == "auto" ? b.WithLanguageDetection() : b.WithLanguage(Language);
            _processor = b.Build();
        }

        public sealed class Result
        {
            public string Text { get; set; } = "";
            public string Language { get; set; } = "en";
        }

        public async Task<Result> TranscribeAsync(float[] samples16k, CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var sb = new StringBuilder(); string lang = Language;
                await foreach (var seg in _processor.ProcessAsync(samples16k, ct).ConfigureAwait(false))
                {
                    sb.Append(seg.Text);
                    if (!string.IsNullOrEmpty(seg.Language)) lang = seg.Language;
                }
                string text = Clean(sb.ToString(), samples16k.Length / 16000.0);
                return new Result { Text = text, Language = lang };
            }
            finally { _gate.Release(); }
        }

        static string Clean(string raw, double seconds)
        {
            string t = Noise.Replace(raw, " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            if (t.Length == 0) return "";
            if (seconds < 2.5 && Hallucinations.Contains(t)) return "";   // classic Whisper "silence" hallucinations
            return t;
        }

        public void Dispose()
        {
            _processor.Dispose();
            _factory.Dispose();
            _gate.Dispose();
        }
    }
}
