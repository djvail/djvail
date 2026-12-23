using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VailITVoice.Models;

namespace VailITVoice.Views
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Base for everything shown in the transcript list.</summary>
    public abstract class TranscriptRow : Observable { public DateTime TimeUtc { get; set; } }

    /// <summary>The regular date-time stamp printed every interval (e.g. every 5 minutes).</summary>
    public sealed class IntervalRow : TranscriptRow
    {
        public string Label { get; set; } = "";
    }

    public sealed class LineRow : TranscriptRow
    {
        public Segment Segment { get; set; } = new Segment();
        string _speaker = "", _text = "";
        Brush _brush = Brushes.SlateGray;
        public string Speaker { get => _speaker; set { _speaker = value; Raise(nameof(Speaker)); } }
        public Brush SpeakerBrush { get => _brush; set { _brush = value; Raise(nameof(SpeakerBrush)); } }
        public string Text { get => _text; set { _text = value; Raise(nameof(Text)); } }
        public string Time => TimeUtc.ToLocalTime().ToString("HH:mm:ss");
        public string Glyph => Segment.Source == AudioSource.Microphone ? "🎤" : "🔊";
        public string SourceName => Segment.Source == AudioSource.Microphone ? "Microphone" : "System audio";
    }

    public sealed class CaptureRow : TranscriptRow
    {
        public CaptureImage Capture { get; set; } = new CaptureImage();
        public BitmapImage? Thumb { get; set; }
        string _caption = "";
        public string Caption { get => _caption; set { _caption = value; Raise(nameof(Caption)); Raise(nameof(Header)); } }
        public string Header => $"📷 {TimeUtc.ToLocalTime():HH:mm:ss} · {Capture.Kind}{(string.IsNullOrWhiteSpace(Caption) ? "" : " · " + Caption)}";
    }

    public sealed class ConversationItem : Observable
    {
        public Conversation Conversation { get; set; } = new Conversation();
        bool _live;
        public bool IsLive { get => _live; set { _live = value; Raise(nameof(IsLive)); Raise(nameof(Subtitle)); } }
        public string Title => Conversation.Title;
        public Brush Brush => Ui.Brush(Conversation.Color);
        public string Subtitle =>
            (IsLive ? "● recording · " : "") + Conversation.StartedUtc.ToLocalTime().ToString("ddd yyyy-MM-dd HH:mm") + " · " +
            Summaries.OfflineSummarizer.Fmt(Conversation.Duration) +
            (string.IsNullOrWhiteSpace(Conversation.Tags) ? "" : " · " + Conversation.Tags);
        public void Changed() { Raise(nameof(Title)); Raise(nameof(Brush)); Raise(nameof(Subtitle)); }
    }

    public sealed class SummaryBlock
    {
        public string Header { get; set; } = "";
        public string Text { get; set; } = "";
        public DateTime? TimeUtc { get; set; }
        public List<BitmapImage> Thumbs { get; set; } = new List<BitmapImage>();
    }

    public sealed class SpeakerChip
    {
        public Speaker Speaker { get; set; } = new Speaker();
        public string Label => Speaker.Label;
        public Brush Brush => Ui.Brush(Speaker.Color);
        public string Tip => (Speaker.Source == AudioSource.Microphone ? "Microphone" : "System audio") + " · click to rename";
    }
}
