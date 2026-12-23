using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net.Ggml;

namespace VailITVoice.Transcription
{
    /// <summary>
    /// Downloads and locates the Whisper speech models (one-time download, then fully offline).
    /// English-only models (".en") are smaller-for-accuracy; multilingual ones support ~99 languages.
    ///   tiny ≈ 75 MB · base ≈ 142 MB · small ≈ 466 MB · medium ≈ 1.5 GB
    /// </summary>
    public static class ModelManager
    {
        public static readonly string[] Sizes = { "tiny", "base", "small", "medium" };

        public static GgmlType TypeFor(string size, bool englishOnly)
        {
            switch ((size ?? "base").ToLowerInvariant())
            {
                case "tiny": return englishOnly ? GgmlType.TinyEn : GgmlType.Tiny;
                case "small": return englishOnly ? GgmlType.SmallEn : GgmlType.Small;
                case "medium": return englishOnly ? GgmlType.MediumEn : GgmlType.Medium;
                default: return englishOnly ? GgmlType.BaseEn : GgmlType.Base;
            }
        }

        public static string FileFor(string folder, string size, bool englishOnly) =>
            Path.Combine(folder, "ggml-" + (size ?? "base").ToLowerInvariant() + (englishOnly ? ".en" : "") + ".bin");

        public static async Task<string> EnsureAsync(string folder, string size, bool englishOnly,
            IProgress<string>? progress, CancellationToken ct)
        {
            Directory.CreateDirectory(folder);
            string path = FileFor(folder, size, englishOnly);
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) return path;

            progress?.Report($"Downloading speech model '{Path.GetFileName(path)}' (one time only)…");
            string tmp = path + ".part";
            using (var src = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(TypeFor(size, englishOnly), QuantizationType.NoQuantization, ct).ConfigureAwait(false))
            using (var dst = File.Create(tmp))
            {
                var buf = new byte[81920]; long total = 0; int n; var last = DateTime.MinValue;
                while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                    total += n;
                    if ((DateTime.UtcNow - last).TotalMilliseconds > 500)
                    {
                        progress?.Report($"Downloading speech model… {total / 1048576} MB");
                        last = DateTime.UtcNow;
                    }
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            progress?.Report("Speech model ready.");
            return path;
        }
    }
}
