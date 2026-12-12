using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using VailITVoice.Models;

namespace VailITVoice.Views
{
    /// <summary>
    /// Visual conversation tracker: one lane per speaker, a bar wherever they talked, a camera marker for
    /// each screen capture, and interval ticks. Click anywhere to jump the transcript to that moment.
    /// Drawn directly with OnRender (no element per bar) so it stays cheap even for long meetings.
    /// </summary>
    public sealed class TimelineControl : FrameworkElement
    {
        ConversationData? _data;
        int _interval = 5;
        const double LaneH = 16, LabelW = 92, Top = 18;
        public event Action<DateTime>? TimeClicked;

        public TimelineControl() { ClipToBounds = true; Cursor = Cursors.Hand; ToolTip = "Click to jump to that moment"; }

        public void SetData(ConversationData? d, int intervalMinutes)
        {
            _data = d; _interval = Math.Max(1, intervalMinutes);
            InvalidateMeasure(); InvalidateVisual();
        }

        public void Refresh() { InvalidateMeasure(); InvalidateVisual(); }

        List<Speaker> Lanes() => _data == null ? new List<Speaker>() :
            _data.Speakers.Where(s => _data.Segments.Any(g => g.SpeakerId == s.Id)).OrderBy(s => s.Source).ThenBy(s => s.ClusterIndex).ToList();

        (DateTime start, DateTime end) Range()
        {
            var d = _data!;
            var start = d.Conversation.StartedUtc;
            var end = new[] { d.Conversation.EndedUtc ?? DateTime.UtcNow, d.Segments.Count > 0 ? d.Segments.Max(s => s.EndUtc) : start }.Max();
            if ((end - start).TotalSeconds < 60) end = start.AddSeconds(60);
            return (start, end);
        }

        protected override Size MeasureOverride(Size available) =>
            new Size(0, Top + Math.Max(1, Lanes().Count) * LaneH + 6);

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)), null, new Rect(RenderSize));
            if (_data == null) return;
            var lanes = Lanes();
            var (start, end) = Range();
            double w = Math.Max(10, ActualWidth - LabelW - 8);
            double X(DateTime t) => LabelW + (t - start).TotalSeconds / (end - start).TotalSeconds * w;
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var typeface = new Typeface("Segoe UI");
            var grey = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            var tickPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)), 1);

            // interval ticks + labels (thinned to avoid overlap)
            var tick = Summaries.Intervals.Floor(start, _interval);
            double lastLabel = -100;
            while (tick <= end)
            {
                if (tick >= start)
                {
                    double x = X(tick);
                    dc.DrawLine(tickPen, new Point(x, Top - 4), new Point(x, ActualHeight));
                    if (x - lastLabel > 46)
                    {
                        var ft = new FormattedText(tick.ToLocalTime().ToString("HH:mm"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, grey, dpi);
                        dc.DrawText(ft, new Point(x + 2, 2)); lastLabel = x;
                    }
                }
                tick = tick.AddMinutes(_interval);
            }

            // speaker lanes
            for (int i = 0; i < lanes.Count; i++)
            {
                var sp = lanes[i];
                double y = Top + i * LaneH;
                var brush = Ui.Brush(sp.Color);
                var label = new FormattedText(sp.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, brush, dpi)
                { MaxTextWidth = LabelW - 8, Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = 1 };
                dc.DrawText(label, new Point(4, y));
                foreach (var seg in _data.Segments)
                {
                    if (seg.SpeakerId != sp.Id) continue;
                    double x1 = X(seg.StartUtc), x2 = Math.Max(x1 + 2, X(seg.EndUtc));
                    dc.DrawRoundedRectangle(brush, null, new Rect(x1, y + 3, x2 - x1, LaneH - 6), 2, 2);
                }
            }

            // captures
            var camBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            foreach (var c in _data.Captures)
            {
                double x = X(c.TakenUtc);
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(x, Top - 2), true, true);
                    ctx.LineTo(new Point(x - 5, Top - 10), true, false);
                    ctx.LineTo(new Point(x + 5, Top - 10), true, false);
                }
                dc.DrawGeometry(camBrush, null, g);
                dc.DrawLine(new Pen(camBrush, 1) { DashStyle = DashStyles.Dot }, new Point(x, Top), new Point(x, ActualHeight));
            }

            // "now" line while recording
            if (_data.Conversation.EndedUtc == null)
            {
                double x = X(DateTime.UtcNow);
                dc.DrawLine(new Pen(Brushes.Crimson, 1.5), new Point(x, Top - 4), new Point(x, ActualHeight));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (_data == null) return;
            var (start, end) = Range();
            double w = Math.Max(10, ActualWidth - LabelW - 8);
            double x = e.GetPosition(this).X - LabelW;
            if (x < 0) return;
            TimeClicked?.Invoke(start.AddSeconds(x / w * (end - start).TotalSeconds));
        }
    }
}
