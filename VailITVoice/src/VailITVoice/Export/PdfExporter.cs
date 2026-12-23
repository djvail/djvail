using System;
using System.Collections.Generic;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Security;
using VailITVoice.Models;
using VailITVoice.Summaries;

namespace VailITVoice.Export
{
    public sealed class PdfExportOptions
    {
        public bool IncludeSummary { get; set; } = true;
        public bool PreferAiSummary { get; set; } = true;
        public bool IncludeIntervalSummaries { get; set; } = true;
        public bool IncludeTranscript { get; set; } = true;
        public bool IncludeImages { get; set; } = true;
        public string? Password { get; set; }          // null/empty = not protected
    }

    /// <summary>Builds the PDF: cover + summary, then each interval with its summary, transcript lines and captures inline.</summary>
    public static class PdfExporter
    {
        static bool _fontsReady;

        public static void Export(ConversationData d, int intervalMinutes, string path, PdfExportOptions o)
        {
            if (!_fontsReady)
            {
                // PDFsharp 6 "Core" build: let it use the fonts installed in Windows.
                GlobalFontSettings.UseWindowsFontsUnderWindows = true;
                _fontsReady = true;
            }

            var doc = new Document();
            doc.Info.Title = d.Conversation.Title;
            doc.Info.Author = "VailITVoice";
            DefineStyles(doc);
            var sec = doc.AddSection();
            sec.PageSetup = doc.DefaultPageSetup.Clone();
            sec.PageSetup.TopMargin = Unit.FromCentimeter(2);
            sec.PageSetup.BottomMargin = Unit.FromCentimeter(2);
            sec.PageSetup.LeftMargin = Unit.FromCentimeter(2);
            sec.PageSetup.RightMargin = Unit.FromCentimeter(2);
            var footer = sec.Footers.Primary.AddParagraph();
            footer.Style = "Small";
            footer.Format.Alignment = ParagraphAlignment.Center;
            footer.AddText($"{d.Conversation.Title} · VailITVoice · page ");
            footer.AddPageField(); footer.AddText(" of "); footer.AddNumPagesField();

            // ---- header
            var c = d.Conversation;
            sec.AddParagraph(c.Title, "Heading1");
            var end = c.EndedUtc ?? (d.Segments.Count > 0 ? d.Segments.Max(s => s.EndUtc) : c.StartedUtc);
            var meta = sec.AddParagraph($"{c.StartedUtc.ToLocalTime():dddd, MMMM d, yyyy  HH:mm} – {end.ToLocalTime():HH:mm}  ·  {OfflineSummarizer.Fmt(end - c.StartedUtc)}", "Meta");
            var speakers = d.Speakers.Where(s => d.Segments.Any(g => g.SpeakerId == s.Id)).Select(s => s.Label).ToList();
            if (speakers.Count > 0) sec.AddParagraph("Speakers: " + string.Join(", ", speakers), "Meta");
            if (!string.IsNullOrWhiteSpace(c.Tags)) sec.AddParagraph("Tags: " + c.Tags, "Meta");
            if (c.ConsentUtc != null) sec.AddParagraph($"Participants informed of recording: {c.ConsentUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}", "Meta");
            if (!string.IsNullOrWhiteSpace(c.Notes)) { sec.AddParagraph("Notes", "Heading3"); sec.AddParagraph(c.Notes); }

            var ai = d.Summaries.Where(s => s.Kind == SummaryKind.AI).ToList();
            var off = d.Summaries.Where(s => s.Kind == SummaryKind.Offline).ToList();
            var useSummaries = (o.PreferAiSummary && ai.Count > 0) ? ai : (off.Count > 0 ? off : ai);
            if (useSummaries.Count == 0 && o.IncludeSummary) useSummaries = OfflineSummarizer.Summarize(d, intervalMinutes);

            if (o.IncludeSummary)
            {
                var overall = useSummaries.FirstOrDefault(s => s.IntervalStartUtc == null);
                if (overall != null)
                {
                    sec.AddParagraph(overall.Kind == SummaryKind.AI ? $"Summary (AI · {overall.Model})" : "Summary (offline)", "Heading2");
                    AddMultiline(sec, overall.Text, "Summary");
                }
            }

            // ---- intervals
            foreach (var slice in Intervals.Split(d, intervalMinutes))
            {
                var h = sec.AddParagraph(slice.StartUtc.ToLocalTime().ToString("yyyy-MM-dd  ") + slice.Label, "Heading2");
                h.Format.KeepWithNext = true;
                if (o.IncludeIntervalSummaries)
                {
                    var isum = useSummaries.FirstOrDefault(s => s.IntervalStartUtc == slice.StartUtc);
                    if (isum != null) AddMultiline(sec, isum.Text, "Summary");
                }
                if (!o.IncludeTranscript && !o.IncludeImages) continue;

                var items = slice.Segments.Select(s => (t: s.StartUtc, seg: (Segment?)s, cap: (CaptureImage?)null))
                    .Concat(o.IncludeImages ? slice.Captures.Select(x => (t: x.TakenUtc, seg: (Segment?)null, cap: (CaptureImage?)x)) : Enumerable.Empty<(DateTime t, Segment? seg, CaptureImage? cap)>())
                    .OrderBy(x => x.t).ToList();

                Table? table = null;
                foreach (var it in items)
                {
                    if (it.seg != null && o.IncludeTranscript)
                    {
                        if (table == null) table = NewTable(sec);
                        var sp = d.SpeakerFor(it.seg);
                        var row = table.AddRow();
                        row.Cells[0].AddParagraph(it.seg.StartUtc.ToLocalTime().ToString("HH:mm:ss")).Style = "Time";
                        var who = row.Cells[1].AddParagraph(sp?.Label ?? it.seg.Source.ToString());
                        who.Style = "Who";
                        who.Format.Font.Color = ToColor(sp?.Color ?? "#334155");
                        row.Cells[2].AddParagraph(it.seg.Text);
                    }
                    else if (it.cap != null)
                    {
                        table = null;   // images go between table blocks
                        var p = sec.AddParagraph();
                        p.Format.SpaceBefore = Unit.FromPoint(6);
                        p.Format.Alignment = ParagraphAlignment.Center;
                        var img = p.AddImage("base64:" + Convert.ToBase64String(it.cap.Png));
                        img.LockAspectRatio = true;
                        double maxW = 17.0, maxH = 15.0;   // cm
                        double ratio = it.cap.Height / (double)Math.Max(1, it.cap.Width);
                        if (maxW * ratio > maxH) img.Height = Unit.FromCentimeter(maxH); else img.Width = Unit.FromCentimeter(maxW);
                        var cap = sec.AddParagraph($"Screen capture · {it.cap.TakenUtc.ToLocalTime():HH:mm:ss} · {it.cap.Kind}{(string.IsNullOrWhiteSpace(it.cap.Caption) ? "" : " · " + it.cap.Caption)}", "Caption");
                        cap.Format.Alignment = ParagraphAlignment.Center;
                    }
                }
            }

            var renderer = new PdfDocumentRenderer { Document = doc };
            renderer.RenderDocument();
            if (!string.IsNullOrEmpty(o.Password))
            {
                var sec2 = renderer.PdfDocument.SecuritySettings;
                sec2.UserPassword = o.Password;
                sec2.OwnerPassword = o.Password + "#owner";
            }
            renderer.PdfDocument.Save(path);
        }

        static Table NewTable(Section sec)
        {
            var t = sec.AddTable();
            t.Borders.Visible = false;
            t.Format.SpaceAfter = Unit.FromPoint(1);
            t.AddColumn(Unit.FromCentimeter(1.7));
            t.AddColumn(Unit.FromCentimeter(2.6));
            t.AddColumn(Unit.FromCentimeter(12.7));
            return t;
        }

        static void AddMultiline(Section sec, string text, string style)
        {
            foreach (var line in text.Replace("\r", "").Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                var p = sec.AddParagraph(line.TrimEnd(), style);
                if (line.TrimStart().StartsWith("•")) p.Format.LeftIndent = Unit.FromCentimeter(0.4);
            }
        }

        static Color ToColor(string hex)
        {
            try
            {
                hex = hex.TrimStart('#');
                return new Color(Convert.ToByte(hex.Substring(0, 2), 16), Convert.ToByte(hex.Substring(2, 2), 16), Convert.ToByte(hex.Substring(4, 2), 16));
            }
            catch { return Colors.Black; }
        }

        static void DefineStyles(Document doc)
        {
            var n = doc.Styles["Normal"]!;
            n.Font.Name = "Segoe UI"; n.Font.Size = 9.5;
            var h1 = doc.Styles["Heading1"]!; h1.Font.Size = 18; h1.Font.Bold = true; h1.Font.Color = new Color(24, 90, 160); h1.ParagraphFormat.SpaceAfter = 4;
            var h2 = doc.Styles["Heading2"]!; h2.Font.Size = 12; h2.Font.Bold = true; h2.Font.Color = new Color(24, 90, 160);
            h2.ParagraphFormat.SpaceBefore = 12; h2.ParagraphFormat.SpaceAfter = 4;
            h2.ParagraphFormat.Borders.Bottom.Width = 0.5; h2.ParagraphFormat.Borders.Bottom.Color = new Color(200, 210, 225);
            var h3 = doc.Styles["Heading3"]!; h3.Font.Size = 10.5; h3.Font.Bold = true; h3.ParagraphFormat.SpaceBefore = 6;
            doc.Styles.AddStyle("Meta", "Normal").Font.Color = new Color(90, 100, 115);
            var sum = doc.Styles.AddStyle("Summary", "Normal"); sum.ParagraphFormat.SpaceAfter = 2; sum.Font.Color = new Color(30, 41, 59);
            var t = doc.Styles.AddStyle("Time", "Normal"); t.Font.Color = new Color(120, 130, 145); t.Font.Size = 8.5;
            var w = doc.Styles.AddStyle("Who", "Normal"); w.Font.Bold = true;
            var cap = doc.Styles.AddStyle("Caption", "Normal"); cap.Font.Size = 8; cap.Font.Italic = true; cap.ParagraphFormat.SpaceAfter = 8;
            var sm = doc.Styles.AddStyle("Small", "Normal"); sm.Font.Size = 7.5; sm.Font.Color = new Color(130, 140, 150);
        }
    }
}
