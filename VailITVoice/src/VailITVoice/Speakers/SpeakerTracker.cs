using System;
using System.Collections.Generic;
using System.Linq;
using VailITVoice.Models;
using VailITVoice.Storage;

namespace VailITVoice.Speakers
{
    /// <summary>
    /// Assigns each phrase to a speaker for one conversation.
    ///  - Microphone  -> "Me"           (or Me / Room 1 / Room 2 when room identification is on)
    ///  - System      -> "Others"       (or Speaker 1 / Speaker 2 / ... when identification is on)
    /// Voices are grouped by comparing voice prints with each speaker's running average (online clustering).
    /// Labels can be renamed by the user, e.g. "Speaker 2" -> "Dana".
    /// </summary>
    public sealed class SpeakerTracker
    {
        static readonly string[] Palette =
            { "#2563EB", "#DC2626", "#16A34A", "#9333EA", "#EA580C", "#0891B2", "#DB2777", "#65A30D", "#CA8A04", "#4F46E5" };

        readonly Database _db;
        readonly AppSettings _s;
        readonly long _conversationId;
        readonly List<Speaker> _speakers;

        public SpeakerTracker(Database db, AppSettings s, long conversationId)
        {
            _db = db; _s = s; _conversationId = conversationId;
            _speakers = db.ListSpeakers(conversationId);
        }

        public Speaker Assign(AudioSource source, float[] samples)
        {
            bool identify = source == AudioSource.System ? _s.IdentifySystemSpeakers : _s.IdentifyRoomSpeakers;
            var mine = _speakers.Where(sp => sp.Source == source).ToList();

            if (!identify)
                return mine.FirstOrDefault(sp => sp.ClusterIndex == 0) ?? Create(source, 0, null);

            var print = VoiceFeatures.Extract(samples);
            if (print == null)   // too short to tell: give it to the most recent speaker of this source
                return mine.OrderByDescending(sp => sp.SampleCount).FirstOrDefault() ?? Create(source, 0, null);

            Speaker? best = null; double bestSim = -1;
            foreach (var sp in mine)
            {
                if (sp.Centroid == null) continue;
                double sim = VoiceFeatures.Cosine(sp.Centroid, print);
                if (sim > bestSim) { bestSim = sim; best = sp; }
            }
            // An empty cluster-0 speaker (created while identification was off) adopts the first voice print.
            var blank = mine.FirstOrDefault(sp => sp.Centroid == null);
            if (best == null && blank != null) best = blank;
            else if ((best == null || bestSim < _s.SpeakerSimilarity) && mine.Count < _s.MaxSpeakers)
                return Create(source, mine.Count == 0 ? 0 : mine.Max(sp => sp.ClusterIndex) + 1, print);

            best ??= mine[0];
            // update running average
            if (best.Centroid == null) best.Centroid = print;
            else
            {
                float w = 1f / Math.Min(best.SampleCount + 1, 20);
                for (int i = 0; i < print.Length; i++) best.Centroid[i] = best.Centroid[i] * (1 - w) + print[i] * w;
            }
            best.SampleCount++;
            _db.SaveSpeaker(best);
            return best;
        }

        Speaker Create(AudioSource source, int index, float[]? print)
        {
            string label = source == AudioSource.Microphone
                ? (index == 0 ? "Me" : "Room " + index)
                : (_s.IdentifySystemSpeakers ? "Speaker " + (index + 1) : "Others");
            string color = source == AudioSource.Microphone && index == 0 ? "#0F766E" : Palette[(_speakers.Count) % Palette.Length];
            var sp = new Speaker
            {
                ConversationId = _conversationId, Source = source, ClusterIndex = index,
                Label = label, Color = color, Centroid = print, SampleCount = print == null ? 0 : 1
            };
            _db.SaveSpeaker(sp);
            _speakers.Add(sp);
            return sp;
        }
    }
}
