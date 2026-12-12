using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VailITTopDisk.Reporting.Pdf
{
    public struct PdfColor
    {
        public readonly double R, G, B;
        public PdfColor(double r, double g, double b) { R = r; G = g; B = b; }

        public static PdfColor Hex(string hex)
        {
            string h = hex.TrimStart('#');
            return new PdfColor(Convert.ToInt32(h.Substring(0, 2), 16) / 255.0,
                                Convert.ToInt32(h.Substring(2, 2), 16) / 255.0,
                                Convert.ToInt32(h.Substring(4, 2), 16) / 255.0);
        }
    }

    /// <summary>
    /// One page. Coordinates are in points (1/72 inch) from the TOP-left corner, like a screen;
    /// they are flipped to PDF's bottom-left system when written.
    /// </summary>
    public sealed class PdfPage
    {
        internal readonly StringBuilder Content = new StringBuilder();
        public double Width { get; private set; }
        public double Height { get; private set; }

        internal PdfPage(double w, double h) { Width = w; Height = h; }

        private static string N(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        private double Y(double top) { return Height - top; }

        private void Fill(PdfColor c) { Content.Append(N(c.R)).Append(' ').Append(N(c.G)).Append(' ').Append(N(c.B)).Append(" rg\n"); }
        private void Stroke(PdfColor c) { Content.Append(N(c.R)).Append(' ').Append(N(c.G)).Append(' ').Append(N(c.B)).Append(" RG\n"); }

        public void FillRect(double x, double y, double w, double h, PdfColor c)
        {
            if (w <= 0 || h <= 0) return;
            Fill(c);
            Content.Append(N(x)).Append(' ').Append(N(Y(y + h))).Append(' ').Append(N(w)).Append(' ').Append(N(h)).Append(" re f\n");
        }

        public void StrokeRect(double x, double y, double w, double h, PdfColor c, double lineWidth)
        {
            Stroke(c);
            Content.Append(N(lineWidth)).Append(" w ");
            Content.Append(N(x)).Append(' ').Append(N(Y(y + h))).Append(' ').Append(N(w)).Append(' ').Append(N(h)).Append(" re S\n");
        }

        public void Line(double x1, double y1, double x2, double y2, PdfColor c, double lineWidth)
        {
            Stroke(c);
            Content.Append(N(lineWidth)).Append(" w ").Append(N(x1)).Append(' ').Append(N(Y(y1))).Append(" m ")
                   .Append(N(x2)).Append(' ').Append(N(Y(y2))).Append(" l S\n");
        }

        /// <summary>A horizontal bar whose right (data) end is rounded; the left end sits square on the baseline.</summary>
        public void Bar(double x, double y, double w, double h, PdfColor c)
        {
            if (w <= 0 || h <= 0) return;
            double r = Math.Min(2.5, Math.Min(w, h / 2));
            const double k = 0.5523;  // bezier circle constant
            double x2 = x + w, yt = Y(y), yb = Y(y + h);
            Fill(c);
            Content.Append(N(x)).Append(' ').Append(N(yb)).Append(" m ")
                   .Append(N(x2 - r)).Append(' ').Append(N(yb)).Append(" l ")
                   .Append(N(x2 - r + r * k)).Append(' ').Append(N(yb)).Append(' ').Append(N(x2)).Append(' ').Append(N(yb + r - r * k)).Append(' ').Append(N(x2)).Append(' ').Append(N(yb + r)).Append(" c ")
                   .Append(N(x2)).Append(' ').Append(N(yt - r)).Append(" l ")
                   .Append(N(x2)).Append(' ').Append(N(yt - r + r * k)).Append(' ').Append(N(x2 - r + r * k)).Append(' ').Append(N(yt)).Append(' ').Append(N(x2 - r)).Append(' ').Append(N(yt)).Append(" c ")
                   .Append(N(x)).Append(' ').Append(N(yt)).Append(" l h f\n");
        }

        /// <summary>Text with its baseline at <paramref name="y"/>.</summary>
        public void Text(double x, double y, string text, double size, bool bold, PdfColor c)
        {
            if (string.IsNullOrEmpty(text)) return;
            Fill(c);
            Content.Append("BT /").Append(bold ? "F2 " : "F1 ").Append(N(size)).Append(" Tf ")
                   .Append(N(x)).Append(' ').Append(N(Y(y))).Append(" Td ");
            AppendString(Content, text);
            Content.Append(" Tj ET\n");
        }

        public void TextRight(double right, double y, string text, double size, bool bold, PdfColor c)
        {
            Text(right - Measure(text, size, bold), y, text, size, bold, c);
        }

        /// <summary>Text cut to fit <paramref name="maxWidth"/>, ending in "…" when cut.</summary>
        public void TextFit(double x, double y, double maxWidth, string text, double size, bool bold, PdfColor c)
        {
            Text(x, y, Fit(text, maxWidth, size, bold), size, bold, c);
        }

        /// <summary>Text cut from the left ("…\folder\file.iso") so the end of a path stays visible.</summary>
        public void TextFitLeft(double x, double y, double maxWidth, string text, double size, bool bold, PdfColor c)
        {
            Text(x, y, FitLeft(text, maxWidth, size, bold), size, bold, c);
        }

        public void Clip(double x, double y, double w, double h)
        {
            Content.Append("q ").Append(N(x)).Append(' ').Append(N(Y(y + h))).Append(' ').Append(N(w)).Append(' ').Append(N(h)).Append(" re W n\n");
        }

        public void EndClip() { Content.Append("Q\n"); }

        // ---- text measurement & encoding ----

        public static double Measure(string text, double size, bool bold)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var widths = bold ? HelveticaMetrics.Bold : HelveticaMetrics.Regular;
            double sum = 0;
            foreach (char ch in text)
            {
                int code = WinAnsi(ch);
                sum += code >= 32 ? widths[code - 32] : 556;
            }
            return sum * size / 1000.0;
        }

        public static string Fit(string text, double maxWidth, double size, bool bold)
        {
            if (string.IsNullOrEmpty(text) || Measure(text, size, bold) <= maxWidth) return text;
            const string ell = "…";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(text.Substring(0, mid) + ell, size, bold) <= maxWidth) lo = mid; else hi = mid - 1;
            }
            return lo == 0 ? "" : text.Substring(0, lo).TrimEnd() + ell;
        }

        public static string FitLeft(string text, double maxWidth, double size, bool bold)
        {
            if (string.IsNullOrEmpty(text) || Measure(text, size, bold) <= maxWidth) return text;
            const string ell = "…";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(ell + text.Substring(text.Length - mid), size, bold) <= maxWidth) lo = mid; else hi = mid - 1;
            }
            return lo == 0 ? "" : ell + text.Substring(text.Length - lo);
        }

        private static readonly Dictionary<char, int> Cp1252High = new Dictionary<char, int>
        {
            { '€', 0x80 }, { '‚', 0x82 }, { 'ƒ', 0x83 }, { '„', 0x84 }, { '…', 0x85 },
            { '†', 0x86 }, { '‡', 0x87 }, { 'ˆ', 0x88 }, { '‰', 0x89 }, { 'Š', 0x8A },
            { '‹', 0x8B }, { 'Œ', 0x8C }, { 'Ž', 0x8E }, { '‘', 0x91 }, { '’', 0x92 },
            { '“', 0x93 }, { '”', 0x94 }, { '•', 0x95 }, { '–', 0x96 }, { '—', 0x97 },
            { '˜', 0x98 }, { '™', 0x99 }, { 'š', 0x9A }, { '›', 0x9B }, { 'œ', 0x9C },
            { 'ž', 0x9E }, { 'Ÿ', 0x9F }
        };

        /// <summary>
        /// Windows-1252 code for a character. The standard PDF fonts only cover Western European
        /// letters; anything else (e.g. Chinese file names) prints as "?".
        /// </summary>
        internal static int WinAnsi(char ch)
        {
            if (ch >= 32 && ch < 127) return ch;
            if (ch >= 0xA0 && ch <= 0xFF) return ch;
            int code;
            if (Cp1252High.TryGetValue(ch, out code)) return code;
            if (ch == '\t') return 32;
            return '?';
        }

        private static void AppendString(StringBuilder sb, string text)
        {
            sb.Append('(');
            foreach (char ch in text)
            {
                int code = WinAnsi(ch);
                if (code == '(' || code == ')' || code == '\\') sb.Append('\\').Append((char)code);
                else if (code < 127) sb.Append((char)code);
                else sb.Append('\\').Append(Convert.ToString(code, 8).PadLeft(3, '0'));
            }
            sb.Append(')');
        }
    }

    /// <summary>
    /// A small PDF 1.4 writer: pages of vector shapes and text in the built-in Helvetica fonts,
    /// compressed with Deflate. No third-party library, so reports add nothing to the program's size.
    /// </summary>
    public sealed class PdfDocument
    {
        private readonly List<PdfPage> _pages = new List<PdfPage>();
        public string Title { get; set; }
        public IList<PdfPage> Pages { get { return _pages; } }

        public PdfPage AddPage(double width, double height)
        {
            var p = new PdfPage(width, height);
            _pages.Add(p);
            return p;
        }

        public void Save(Stream output)
        {
            var objects = new List<byte[]>();
            // 1 catalog, 2 pages, 3 font, 4 bold font, 5 info, then page + content pairs.
            int pageBase = 6;
            var kids = new StringBuilder();
            for (int i = 0; i < _pages.Count; i++) kids.Append(pageBase + i * 2).Append(" 0 R ");

            objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R /ViewerPreferences << /DisplayDocTitle true >> >>"));
            objects.Add(Ascii("<< /Type /Pages /Kids [" + kids + "] /Count " + _pages.Count + " >>"));
            objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
            objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
            var info = new StringBuilder("<< /Producer ");
            AppendPdfString(info, "VailITTopDisk");
            info.Append(" /Title ");
            AppendPdfString(info, Title ?? "Report");
            info.Append(" /CreationDate (D:").Append(DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)).Append(") >>");
            objects.Add(Ascii(info.ToString()));

            for (int i = 0; i < _pages.Count; i++)
            {
                var p = _pages[i];
                int contentObj = pageBase + i * 2 + 1;
                objects.Add(Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " +
                    p.Width.ToString("0.##", CultureInfo.InvariantCulture) + " " + p.Height.ToString("0.##", CultureInfo.InvariantCulture) +
                    "] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + contentObj + " 0 R >>"));
                byte[] raw = Encoding.GetEncoding("ISO-8859-1").GetBytes(p.Content.ToString());
                byte[] z = Zlib(raw);
                var head = Ascii("<< /Length " + z.Length + " /Filter /FlateDecode >>\nstream\n");
                var tail = Ascii("\nendstream");
                var obj = new byte[head.Length + z.Length + tail.Length];
                Buffer.BlockCopy(head, 0, obj, 0, head.Length);
                Buffer.BlockCopy(z, 0, obj, head.Length, z.Length);
                Buffer.BlockCopy(tail, 0, obj, head.Length + z.Length, tail.Length);
                objects.Add(obj);
            }

            var offsets = new long[objects.Count];
            long pos = 0;
            Action<byte[]> write = b => { output.Write(b, 0, b.Length); pos += b.Length; };
            write(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }); // %PDF-1.4 + binary marker
            for (int i = 0; i < objects.Count; i++)
            {
                offsets[i] = pos;
                write(Ascii((i + 1) + " 0 obj\n"));
                write(objects[i]);
                write(Ascii("\nendobj\n"));
            }
            long xref = pos;
            var sb = new StringBuilder();
            sb.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
            foreach (var o in offsets) sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            sb.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R /Info 5 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
            write(Ascii(sb.ToString()));
        }

        private static void AppendPdfString(StringBuilder sb, string s)
        {
            sb.Append('(');
            foreach (char ch in s)
            {
                int c = PdfPage.WinAnsi(ch);
                if (c == '(' || c == ')' || c == '\\') sb.Append('\\');
                if (c < 127) sb.Append((char)c); else sb.Append('\\').Append(Convert.ToString(c, 8).PadLeft(3, '0'));
            }
            sb.Append(')');
        }

        private static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

        /// <summary>zlib format (what PDF's FlateDecode expects) = 2-byte header + raw deflate + Adler-32.</summary>
        private static byte[] Zlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); ms.WriteByte(0x9C);
                using (var d = new DeflateStream(ms, CompressionLevel.Optimal, true)) d.Write(data, 0, data.Length);
                uint a = 1, b = 0;
                foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
                uint adler = (b << 16) | a;
                ms.WriteByte((byte)(adler >> 24)); ms.WriteByte((byte)(adler >> 16)); ms.WriteByte((byte)(adler >> 8)); ms.WriteByte((byte)adler);
                return ms.ToArray();
            }
        }
    }
}
