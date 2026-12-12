using System;
using System.Collections.Generic;
using System.Linq;
using VailITVoice.Models;

namespace VailITVoice.Summaries
{
    /// <summary>One time slice of a conversation (the "interval" setting, e.g. every 5 minutes).</summary>
    public sealed class IntervalSlice
    {
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public List<Segment> Segments { get; } = new List<Segment>();
        public List<CaptureImage> Captures { get; } = new List<CaptureImage>();
        public string Label => $"{StartUtc.ToLocalTime():HH:mm} – {EndUtc.ToLocalTime():HH:mm}";
    }

    public static class Intervals
    {
        /// <summary>Interval boundaries are aligned to the clock (e.g. 14:00, 14:05 …) so stamps read naturally.</summary>
        public static DateTime Floor(DateTime utc, int minutes)
        {
            minutes = Math.Max(1, minutes);
            var local = utc.ToLocalTime();
            var floored = new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, DateTimeKind.Local)
                .AddMinutes(local.Minute / minutes * minutes);
            return floored.ToUniversalTime();
        }

        public static List<IntervalSlice> Split(ConversationData d, int minutes)
        {
            var map = new SortedDictionary<DateTime, IntervalSlice>();
            IntervalSlice Get(DateTime t)
            {
                var k = Floor(t, minutes);
                if (!map.TryGetValue(k, out var s)) map[k] = s = new IntervalSlice { StartUtc = k, EndUtc = k.AddMinutes(minutes) };
                return s;
            }
            foreach (var s in d.Segments) Get(s.StartUtc).Segments.Add(s);
            foreach (var c in d.Captures) Get(c.TakenUtc).Captures.Add(c);
            return map.Values.ToList();
        }
    }
}
