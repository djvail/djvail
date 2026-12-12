using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using VailITVoice.Models;

namespace VailITVoice.Summaries
{
    /// <summary>
    /// Offline "extractive" summary: picks the most informative sentences (by how often their
    /// important words occur across the conversation), keeps them in time order, and adds who spoke,
    /// key topics and the screen captures taken in each interval. No network, no model, instant.
    /// </summary>
    public static class OfflineSummarizer
    {
        static readonly HashSet<string> Stop = new HashSet<string>(
            ("a an the and or but if then so to of in on at for with from by as is are was were be been being it its this that these those " +
             "i you he she we they me him her us them my your our their mine yours what which who whom when where why how not no yes do does did " +
             "have has had just like really very can could would should will shall may might must also there here about into over than too " +
             "okay ok um uh yeah gonna wanna kind sort thing things know think going get got one well right oh let lets i'm it's that's don't").Split(' '));

        static readonly Regex SentenceSplit = new Regex(@"(?<=[\.\!\?])\s+", RegexOptions.Compiled);
        static readonly Regex Word = new Regex(@"[\p{L}\p{N}']+", RegexOptions.Compiled);

        public static List<Summary> Summarize(ConversationData d, int intervalMinutes)
        {
            var result = new List<Summary>();
            if (d.Segments.Count == 0 && d.Captures.Count == 0) return result;

            // term frequencies over the whole conversation
            var tf = new Dictionary<string, int>();
            foreach (var s in d.Segments)
                foreach (Match m in Word.Matches(s.Text.ToLowerInvariant()))
                    if (m.Value.Length > 2 && !Stop.Contains(m.Value)) tf[m.Value] = (tf.TryGetValue(m.Value, out var n) ? n : 0) + 1;

            // ---- overall
            var all = Sentences(d, d.Segments);
            var sb = new StringBuilder();
            var dur = (d.Segments.Count > 0 ? d.Segments.Max(s => s.EndUtc) : d.Conversation.StartedUtc) - d.Conversation.StartedUtc;
            sb.AppendLine($"Length: {Fmt(dur)} · {d.Segments.Count} lines · {d.Segments.Sum(s => Word.Matches(s.Text).Count)} words · {d.Captures.Count} captures");
            var talk = d.Segments.GroupBy(s => d.SpeakerFor(s)?.Label ?? s.Source.ToString())
                .Select(g => new { g.Key, Sec = g.Sum(x => (x.EndUtc - x.StartUtc).TotalSeconds) }).OrderByDescending(x => x.Sec).ToList();
            double totalSec = Math.Max(1, talk.Sum(t => t.Sec));
            if (talk.Count > 0)
                sb.AppendLine("Speakers: " + string.Join(", ", talk.Select(t => $"{t.Key} ({t.Sec * 100 / totalSec:0}%)")));
            var topics = tf.OrderByDescending(kv => kv.Value).Take(10).Select(kv => kv.Key).ToList();
            if (topics.Count > 0) sb.AppendLine("Key topics: " + string.Join(", ", topics));
            sb.AppendLine();
            sb.AppendLine("Highlights:");
            foreach (var line in Pick(all, tf, Math.Max(4, Math.Min(10, all.Count / 12)))) sb.AppendLine("• " + line);
            result.Add(new Summary { Kind = SummaryKind.Offline, Text = sb.ToString().TrimEnd(), Model = "offline-extractive" });

            // ---- per interval
            foreach (var slice in Intervals.Split(d, intervalMinutes))
            {
                var isb = new StringBuilder();
                var sents = Sentences(d, slice.Segments);
                var who = slice.Segments.Select(s => d.SpeakerFor(s)?.Label ?? s.Source.ToString()).Distinct().ToList();
                if (who.Count > 0) isb.AppendLine("Speakers: " + string.Join(", ", who));
                foreach (var line in Pick(sents, tf, Math.Max(2, Math.Min(5, sents.Count / 6)))) isb.AppendLine("• " + line);
                foreach (var c in slice.Captures)
                    isb.AppendLine($"Screen capture {c.TakenUtc.ToLocalTime():HH:mm:ss} {c.Kind}{(string.IsNullOrWhiteSpace(c.Caption) ? "" : ": " + c.Caption)}");
                if (isb.Length == 0) continue;
                result.Add(new Summary
                {
                    Kind = SummaryKind.Offline, IntervalStartUtc = slice.StartUtc, IntervalEndUtc = slice.EndUtc,
                    Text = isb.ToString().TrimEnd(), Model = "offline-extractive"
                });
            }
            return result;
        }

        sealed class Sent { public int Order; public string Text = ""; public string Who = ""; public DateTime At; }

        static List<Sent> Sentences(ConversationData d, IEnumerable<Segment> segs)
        {
            var list = new List<Sent>(); int i = 0;
            foreach (var s in segs)
                foreach (var t in SentenceSplit.Split(s.Text))
                {
                    var x = t.Trim();
                    if (x.Length > 0) list.Add(new Sent { Order = i++, Text = x, Who = d.SpeakerFor(s)?.Label ?? "", At = s.StartUtc });
                }
            return list;
        }

        static IEnumerable<string> Pick(List<Sent> sents, Dictionary<string, int> tf, int count)
        {
            var scored = sents.Select(s =>
            {
                var words = Word.Matches(s.Text.ToLowerInvariant()).Cast<Match>().Select(m => m.Value).ToList();
                if (words.Count < 4) return new { s, score = 0.0 };
                double sc = words.Where(w => tf.ContainsKey(w)).Distinct().Sum(w => Math.Log(1 + tf[w]));
                return new { s, score = sc / Math.Sqrt(words.Count) };
            }).Where(x => x.score > 0).OrderByDescending(x => x.score).Take(count).Select(x => x.s).OrderBy(x => x.Order);
            foreach (var s in scored)
                yield return $"[{s.At.ToLocalTime():HH:mm}] {(s.Who.Length > 0 ? s.Who + ": " : "")}{s.Text}";
        }

        public static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";
    }
}
