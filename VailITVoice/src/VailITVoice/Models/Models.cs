using System;
using System.Collections.Generic;

namespace VailITVoice.Models
{
    /// <summary>Where a piece of audio came from.</summary>
    public enum AudioSource
    {
        Microphone = 0,   // you (and anyone in the room)
        System = 1        // speaker / loopback: everything your PC plays (Teams, Zoom, browser...)
    }

    public sealed class Conversation
    {
        public long Id { get; set; }
        public string Title { get; set; } = "";
        public string Color { get; set; } = "#3B82F6";
        public DateTime StartedUtc { get; set; }
        public DateTime? EndedUtc { get; set; }
        public DateTime? ConsentUtc { get; set; }
        public string Tags { get; set; } = "";
        public string Notes { get; set; } = "";
        /// <summary>Per-conversation opt-in: may this conversation be sent to a cloud AI model?</summary>
        public bool AllowCloud { get; set; }
        public bool KeepAudio { get; set; } = true;
        public string Language { get; set; } = "en";

        public TimeSpan Duration => ((EndedUtc ?? DateTime.UtcNow) - StartedUtc);
        public override string ToString() => Title;
    }

    public sealed class Speaker
    {
        public long Id { get; set; }
        public long ConversationId { get; set; }
        public AudioSource Source { get; set; }
        public int ClusterIndex { get; set; }
        public string Label { get; set; } = "";
        public string Color { get; set; } = "#64748B";
        public float[]? Centroid { get; set; }
        public int SampleCount { get; set; }
    }

    public sealed class Segment
    {
        public long Id { get; set; }
        public long ConversationId { get; set; }
        public long? SpeakerId { get; set; }
        public AudioSource Source { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public string Text { get; set; } = "";
        public string Language { get; set; } = "en";
        public bool HasAudio { get; set; }
    }

    public sealed class CaptureImage
    {
        public long Id { get; set; }
        public long ConversationId { get; set; }
        public DateTime TakenUtc { get; set; }
        public string Kind { get; set; } = "Region";   // Region | Window | Screen
        public string Caption { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public byte[] Png { get; set; } = Array.Empty<byte>();
    }

    public enum SummaryKind { Offline = 0, AI = 1 }

    public sealed class Summary
    {
        public long Id { get; set; }
        public long ConversationId { get; set; }
        public SummaryKind Kind { get; set; }
        /// <summary>Null = summary of the whole conversation; otherwise the start of the interval.</summary>
        public DateTime? IntervalStartUtc { get; set; }
        public DateTime? IntervalEndUtc { get; set; }
        public string Text { get; set; } = "";
        public string Model { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
    }

    public sealed class SearchHit
    {
        public long ConversationId { get; set; }
        public string ConversationTitle { get; set; } = "";
        public string Color { get; set; } = "#3B82F6";
        public string Where { get; set; } = "";         // "Transcript" | "Summary"
        public long? SegmentId { get; set; }
        public DateTime TimeUtc { get; set; }
        public string Snippet { get; set; } = "";
        public string TimeLocal => TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    }

    /// <summary>A whole conversation loaded for display / export.</summary>
    public sealed class ConversationData
    {
        public Conversation Conversation { get; set; } = new Conversation();
        public List<Speaker> Speakers { get; set; } = new List<Speaker>();
        public List<Segment> Segments { get; set; } = new List<Segment>();
        public List<CaptureImage> Captures { get; set; } = new List<CaptureImage>();
        public List<Summary> Summaries { get; set; } = new List<Summary>();

        public Speaker? SpeakerFor(Segment s)
        {
            foreach (var sp in Speakers) if (sp.Id == s.SpeakerId) return sp;
            return null;
        }
    }
}
