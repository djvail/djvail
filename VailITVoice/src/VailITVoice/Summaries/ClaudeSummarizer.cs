using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using VailITVoice.Models;

namespace VailITVoice.Summaries
{
    /// <summary>
    /// Optional "frontier model" summary using Claude. Sends the transcript AND the screen captures, so
    /// the summary can describe what was on screen. Only runs when you click it, only for conversations
    /// you have allowed, and only with your own API key.
    /// </summary>
    public sealed class ClaudeSummarizer
    {
        readonly string _apiKey;
        readonly AppSettings _s;

        public ClaudeSummarizer(string apiKey, AppSettings s) { _apiKey = apiKey; _s = s; }

        const string Instructions =
@"You summarize recorded conversations for the person who recorded them. You receive a timestamped transcript
(speaker labels come from automatic voice grouping and may be imperfect) and screen captures taken during the
conversation, each labelled with the time it was taken. Use the captures: describe what they show when it matters
to the discussion (slides, documents, dashboards, code, errors) and connect them to what was being said.

Reply in plain text using exactly these section markers on their own lines:

=== OVERALL ===
A concise summary (one short paragraph), then lines starting with '• ' for: key points, decisions,
action items (with owner if known), open questions, and notable content from the screen captures.

=== INTERVAL HH:mm ===
(one section per interval listed in the transcript, using its start time) 2-5 '• ' bullets for that interval,
including any capture taken in it.

Do not invent facts that are not in the transcript or images. If transcription errors are obvious, quietly use the likely meaning.";

        public async Task<List<Summary>> SummarizeAsync(ConversationData d, int intervalMinutes, IProgress<string>? progress, CancellationToken ct)
        {
            var slices = Intervals.Split(d, intervalMinutes);
            var content = new List<BetaContentBlockParam>();
            var sb = new StringBuilder();
            sb.AppendLine($"Conversation: {d.Conversation.Title}");
            sb.AppendLine($"Started: {d.Conversation.StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm}");
            sb.AppendLine();

            int imagesLeft = Math.Max(0, _s.AiMaxImages), capNo = 0;
            foreach (var slice in slices)
            {
                sb.AppendLine($"--- INTERVAL {slice.StartUtc.ToLocalTime():HH:mm} ({slice.Label}) ---");
                // merge lines and captures in time order
                var items = slice.Segments.Select(s => (t: s.StartUtc, seg: (Segment?)s, cap: (CaptureImage?)null))
                    .Concat(slice.Captures.Select(c => (t: c.TakenUtc, seg: (Segment?)null, cap: (CaptureImage?)c)))
                    .OrderBy(x => x.t);
                foreach (var it in items)
                {
                    if (it.seg != null)
                    {
                        sb.AppendLine($"[{it.seg.StartUtc.ToLocalTime():HH:mm:ss}] {d.SpeakerFor(it.seg)?.Label ?? it.seg.Source.ToString()}: {it.seg.Text}");
                    }
                    else if (it.cap != null)
                    {
                        capNo++;
                        string label = $"[{it.cap.TakenUtc.ToLocalTime():HH:mm:ss}] SCREEN CAPTURE #{capNo} ({it.cap.Kind}{(string.IsNullOrWhiteSpace(it.cap.Caption) ? "" : ": " + it.cap.Caption)})";
                        sb.AppendLine(label + (imagesLeft > 0 ? " — image attached below" : " — image not sent (limit reached)"));
                        if (imagesLeft > 0)
                        {
                            imagesLeft--;
                            content.Add(new BetaTextBlockParam { Text = sb.ToString() });
                            sb.Clear();
                            content.Add(new BetaImageBlockParam
                            {
                                Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(Shrink(it.cap.Png)), MediaType = MediaType.ImageJpeg }
                            });
                        }
                    }
                }
                sb.AppendLine();
            }
            sb.AppendLine("Summarize this conversation using the required section markers.");
            content.Add(new BetaTextBlockParam { Text = sb.ToString() });

            progress?.Report($"Sending to {_s.AiModel}…");
            var client = new AnthropicClient { ApiKey = _apiKey };
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = _s.AiModel,
                MaxTokens = 16000,
                System = Instructions,
                OutputConfig = new BetaOutputConfig { Effort = ParseEffort(_s.AiEffort) },
                // If a safety classifier declines, let the API retry on its recommended fallback model.
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                Messages = [new BetaUserMessageParam { Content = content }],
            }, cancellationToken: ct).ConfigureAwait(false);

            if (response.StopReason == "refusal")
                throw new InvalidOperationException("The AI model declined to summarize this conversation.");

            var text = string.Join("\n", response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
            return Parse(text, slices, response.Model.ToString());
        }

        static Effort ParseEffort(string e) => (e ?? "").ToLowerInvariant() switch
        {
            "low" => Effort.Low,
            "high" => Effort.High,
            _ => Effort.Medium
        };

        static List<Summary> Parse(string text, List<IntervalSlice> slices, string model)
        {
            var list = new List<Summary>();
            var parts = Regex.Split(text, @"^===\s*(.+?)\s*===\s*$", RegexOptions.Multiline);
            // parts: [preamble, header1, body1, header2, body2, ...]
            for (int i = 1; i + 1 < parts.Length; i += 2)
            {
                string header = parts[i].Trim(), body = parts[i + 1].Trim();
                if (body.Length == 0) continue;
                if (header.StartsWith("OVERALL", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new Summary { Kind = SummaryKind.AI, Text = body, Model = model });
                    continue;
                }
                var m = Regex.Match(header, @"(\d{1,2}):(\d{2})");
                if (!m.Success) continue;
                var slice = slices.FirstOrDefault(s => s.StartUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ==
                                                       $"{int.Parse(m.Groups[1].Value):00}:{m.Groups[2].Value}");
                if (slice == null) continue;
                list.Add(new Summary
                {
                    Kind = SummaryKind.AI, Text = body, Model = model,
                    IntervalStartUtc = slice.StartUtc, IntervalEndUtc = slice.EndUtc
                });
            }
            if (list.Count == 0) list.Add(new Summary { Kind = SummaryKind.AI, Text = text.Trim(), Model = model });
            return list;
        }

        /// <summary>Resize to at most 1568 px on the long side and re-encode as JPEG (keeps requests small and fast).</summary>
        static byte[] Shrink(byte[] png)
        {
            var src = Capture.ScreenCapture.FromPng(png);
            double scale = Math.Min(1.0, 1568.0 / Math.Max(src.PixelWidth, src.PixelHeight));
            BitmapSource bmp = scale < 1.0 ? new TransformedBitmap(src, new ScaleTransform(scale, scale)) : (BitmapSource)src;
            var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
    }
}
