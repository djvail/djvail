using System;
using System.Collections.Generic;
using System.IO;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting.Pdf;

namespace VailITTopDisk.Reporting
{
    /// <summary>
    /// The printable report: a summary page, the folder map, the file map, bar charts of the largest
    /// files and folders, then tables. Landscape Letter or A4, vector graphics throughout.
    /// </summary>
    public static class PdfReport
    {
        private static readonly PdfColor Ink = PdfColor.Hex("#191919");
        private static readonly PdfColor Ink2 = PdfColor.Hex("#666666");
        private static readonly PdfColor Grid = PdfColor.Hex("#e7e7e7");
        private static readonly PdfColor Axis = PdfColor.Hex("#c2c2c2");
        private static readonly PdfColor Plane = PdfColor.Hex("#f4f4f4");
        private static readonly PdfColor White = PdfColor.Hex("#ffffff");
        private static readonly PdfColor Blue = PdfColor.Hex("#257de0");
        private static readonly PdfColor FolderLeaf = PdfColor.Hex("#b6d5f8");
        private static readonly PdfColor OtherFill = PdfColor.Hex("#dcdcdc");
        private const double M = 36;   // page margin

        public static void Write(ReportModel m, string path, bool a4)
        {
            var doc = new PdfDocument { Title = "VailITTopDisk - " + m.Title + " - " + m.TargetText };
            double w = a4 ? 841.89 : 792, h = a4 ? 595.28 : 612;

            SummaryPage(doc, m, w, h);
            MapPage(doc, m, w, h, m.FolderMap, "Folder map",
                "Each box is a folder or one of the largest files; area is size. Coloured boxes are files (by type), blue boxes are folders too small to open up, grey is everything else in that folder.");
            MapPage(doc, m, w, h, m.FileMap, "File map",
                "The largest files, grouped by type. Area is size.");
            ChartsPage(doc, m, w, h);
            FilesTable(doc, m, w, h);
            FoldersTable(doc, m, w, h);
            TypesTable(doc, m, w, h);
            if (m.Result.SkippedTotal > 0) SkippedTable(doc, m, w, h);

            for (int i = 0; i < doc.Pages.Count; i++)
            {
                var p = doc.Pages[i];
                p.Line(M, h - 26, w - M, h - 26, Grid, 0.5);
                p.Text(M, h - 15, "VailITTopDisk  ·  " + m.Subtitle, 7, false, Ink2);
                p.TextRight(w - M, h - 15, "Page " + (i + 1) + " of " + doc.Pages.Count, 7, false, Ink2);
            }

            using (var fs = File.Create(path)) doc.Save(fs);
        }

        private static double Heading(PdfPage p, string title, string sub, double w)
        {
            p.Text(M, M + 14, title, 16, true, Ink);
            double y = M + 30;
            if (!string.IsNullOrEmpty(sub))
            {
                foreach (var line in Wrap(sub, w - 2 * M, 8.5, false)) { p.Text(M, y, line, 8.5, false, Ink2); y += 11; }
            }
            return y + 4;
        }

        // ---------------------------------------------------------------- summary

        private static void SummaryPage(PdfDocument doc, ReportModel m, double w, double h)
        {
            var p = doc.AddPage(w, h);
            p.Text(M, M + 8, "VAILITTOPDISK", 8, true, Blue);
            p.TextFit(M, M + 32, w - 2 * M, "Disk space report: " + m.TargetText, 20, true, Ink);
            p.Text(M, M + 48, m.Subtitle, 9, false, Ink2);

            // Stat tiles
            var r = m.Result;
            string[] labels = { "Size of matching files", "Matching files", "Files looked at", "Folders scanned", "Scan time" };
            string[] values = { Fmt.Size(r.BytesMatched), Fmt.Count(r.FilesMatched), Fmt.Count(r.FilesSeen), Fmt.Count(r.FoldersScanned), Fmt.Duration(r.Duration) };
            double tileW = (w - 2 * M - 4 * 10) / 5, ty = M + 62;
            for (int i = 0; i < 5; i++)
            {
                double x = M + i * (tileW + 10);
                p.FillRect(x, ty, tileW, 48, Plane);
                p.Text(x + 10, ty + 16, labels[i], 7.5, false, Ink2);
                p.TextFit(x + 10, ty + 38, tileW - 20, values[i], 16, true, Ink);
            }

            double colW = (w - 2 * M - 24) / 2;
            double lx = M, rx = M + colW + 24;
            double y = ty + 72;

            // Drives (left column)
            p.Text(lx, y, "Drives", 11, true, Ink);
            double ly = y + 16;
            if (r.Drives.Count == 0) { p.Text(lx, ly + 4, "No drive details (folder or network scan).", 8, false, Ink2); ly += 16; }
            foreach (var d in r.Drives)
            {
                long found = 0;
                foreach (var root in r.Roots)
                    if (root.RootPath.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) found += root.Size;
                found = Math.Min(found, d.UsedBytes);
                string name = d.Name + (string.IsNullOrEmpty(d.Label) ? "" : "  " + d.Label) + "  (" + d.Format + ")";
                p.TextFit(lx, ly + 8, colW * 0.6, name, 8.5, true, Ink);
                p.TextRight(lx + colW, ly + 8, Fmt.Size(d.FreeBytes) + " free of " + Fmt.Size(d.TotalBytes), 8, false, Ink2);
                double bw = colW, bx = lx, by = ly + 13, bh = 12;
                double f1 = d.TotalBytes > 0 ? bw * found / d.TotalBytes : 0;
                double f2 = d.TotalBytes > 0 ? bw * (d.UsedBytes - found) / d.TotalBytes : 0;
                p.FillRect(bx, by, bw, bh, PdfColor.Hex("#efefef"));
                p.FillRect(bx, by, f1, bh, Blue);
                if (f2 > 2) p.FillRect(bx + f1 + (f1 > 0 ? 1.5 : 0), by, f2 - (f1 > 0 ? 1.5 : 0), bh, Axis);
                ly += 34;
            }
            // Legend for the drive bars
            Swatch(p, lx, ly, Blue, "Found by this scan");
            Swatch(p, lx + 105, ly, Axis, "Other used space");
            Swatch(p, lx + 205, ly, PdfColor.Hex("#efefef"), "Free");
            ly += 30;

            // Filters and notes
            p.Text(lx, ly, "Scan settings", 11, true, Ink);
            ly += 14;
            var lines = new List<string>();
            lines.Add("Engine: " + (r.EngineUsed ?? "") + (r.RanAsAdministrator ? "  (run as administrator)" : ""));
            lines.AddRange(m.Filters);
            if (r.SkippedTotal > 0) lines.Add(Fmt.Count(r.SkippedTotal) + " folders could not be read (listed at the end).");
            foreach (var n in r.Notes) lines.Add(n);
            if (r.PeakMemoryBytes > 0) lines.Add("Memory used by VailITTopDisk: " + Fmt.Size(r.PeakMemoryBytes) + " at peak.");
            foreach (var l in lines)
            {
                foreach (var wl in Wrap(l, colW, 8, false))
                {
                    if (ly > h - 50) break;
                    p.Text(lx, ly, wl, 8, false, Ink2);
                    ly += 10.5;
                }
            }

            // Space by file type (right column)
            p.Text(rx, y, "Space by file type", 11, true, Ink);
            double cy = y + 16;
            long max = r.Categories.Count > 0 ? r.Categories[0].Bytes : 1;
            double labelW = 120, valueW = 90, barMax = colW - labelW - valueW;
            foreach (var c in r.Categories)
            {
                var info = FileCategories.Info(c.Category);
                p.TextFit(rx, cy + 8, labelW - 6, info.Name, 8, false, Ink);
                double bw = Math.Max(1, barMax * c.Bytes / Math.Max(1, max));
                p.Bar(rx + labelW, cy, bw, 10, PdfColor.Hex(info.LightHex));
                p.Text(rx + labelW + bw + 5, cy + 8, Fmt.Size(c.Bytes) + "  ·  " + Fmt.Percent(m.Share(c.Bytes)), 7.5, false, Ink2);
                cy += 18;
            }
            p.Line(rx + labelW, y + 12, rx + labelW, cy - 4, Axis, 0.5);

            // Top 8 files (right column, under the types)
            cy += 12;
            p.Text(rx, cy, "Largest files", 11, true, Ink);
            cy += 14;
            for (int i = 0; i < Math.Min(8, m.Files.Count) && cy < h - 50; i++)
            {
                var f = m.Files[i];
                p.Text(rx, cy + 8, (i + 1) + ".", 8, false, Ink2);
                p.FillRect(rx + 14, cy + 2, 7, 7, PdfColor.Hex(FileCategories.Info(f.Category).LightHex));
                p.TextFit(rx + 26, cy + 8, colW - 26 - 60, f.Name, 8, true, Ink);
                p.TextRight(rx + colW, cy + 8, Fmt.Size(f.Size), 8, false, Ink);
                p.TextFitLeft(rx + 26, cy + 17, colW - 26, f.FolderPath, 6.5, false, Ink2);
                cy += 22;
            }
        }

        private static void Swatch(PdfPage p, double x, double y, PdfColor c, string label)
        {
            p.FillRect(x, y, 8, 8, c);
            p.Text(x + 12, y + 7, label, 7.5, false, Ink2);
        }

        // ---------------------------------------------------------------- maps

        private static void MapPage(PdfDocument doc, ReportModel m, double w, double h, MapNode root, string title, string sub)
        {
            var p = doc.AddPage(w, h);
            double y = Heading(p, title + ": " + root.Label + "  (" + Fmt.Size(root.Size) + ")", sub, w);

            // Legend of categories present
            double lx = M;
            foreach (var c in m.Result.Categories)
            {
                var info = FileCategories.Info(c.Category);
                double tw = PdfPage.Measure(info.Name, 7.5, false) + 22;
                if (lx + tw > w - M) break;
                Swatch(p, lx, y, PdfColor.Hex(info.LightHex), info.Name);
                lx += tw;
            }
            if (root.Kind != MapNodeKind.Group || root.Children.Count == 0 || root.Children[0].Kind != MapNodeKind.Group)
            {
                if (lx + 80 < w - M) { Swatch(p, lx, y, FolderLeaf, "Folder"); lx += 50; }
                if (lx + 80 < w - M) Swatch(p, lx, y, OtherFill, "Other files");
            }
            y += 16;

            var area = new RectD(M, y, w - 2 * M, h - y - 34);
            if (root.Size <= 0) { p.Text(M, y + 20, "Nothing to show.", 10, false, Ink2); return; }
            var boxes = TreemapLayout.Layout(root, area, 11, 2, 26, 12);
            foreach (var b in boxes) DrawBox(p, b);
        }

        private static void DrawBox(PdfPage p, PlacedBox b)
        {
            var r = b.Rect;
            var n = b.Node;
            if (b.Depth == 0) { p.FillRect(r.X, r.Y, r.W, r.H, Plane); return; }

            PdfColor fill, ink;
            switch (n.Kind)
            {
                case MapNodeKind.File:
                    var info = FileCategories.Info(n.Category);
                    fill = PdfColor.Hex(info.LightHex); ink = PdfColor.Hex(info.InkHex);
                    break;
                case MapNodeKind.OtherFiles:
                    fill = OtherFill; ink = Ink2;
                    break;
                case MapNodeKind.Group:
                    fill = b.HasChildren ? PdfColor.Hex("#ececec") : PdfColor.Hex(FileCategories.Info(n.Category).LightHex);
                    ink = Ink;
                    break;
                default:
                    fill = b.HasChildren ? (b.Depth % 2 == 1 ? PdfColor.Hex("#e9e9e9") : PdfColor.Hex("#f6f6f6")) : FolderLeaf;
                    ink = Ink;
                    break;
            }
            p.FillRect(r.X, r.Y, r.W, r.H, fill);

            if (b.HasHeader)
            {
                if (r.W > 30)
                {
                    p.Clip(r.X, r.Y, r.W, 11);
                    string s = n.Label + "  " + Fmt.Size(n.Size);
                    p.TextFit(r.X + 3, r.Y + 8, r.W - 6, s, 6.5, true, Ink);
                    p.EndClip();
                }
                return;
            }
            if (r.W < 26 || r.H < 12) return;
            double size = r.W > 120 && r.H > 40 ? 8 : 6.5;
            p.Clip(r.X, r.Y, r.W, r.H);
            p.TextFit(r.X + 3, r.Y + size + 2, r.W - 6, n.Label, size, n.Kind != MapNodeKind.OtherFiles, ink);
            if (r.H > size * 2 + 6) p.TextFit(r.X + 3, r.Y + size * 2 + 4, r.W - 6, Fmt.Size(n.Size), size - 0.5, false, ink);
            p.EndClip();
        }

        // ---------------------------------------------------------------- bar charts

        private static void ChartsPage(PdfDocument doc, ReportModel m, double w, double h)
        {
            var p = doc.AddPage(w, h);
            double y = Heading(p, "Largest files and folders", "Bars show size; file bars are coloured by type (see the summary page).", w);
            double colW = (w - 2 * M - 30) / 2;
            int rows = (int)Math.Min(25, (h - y - 60) / 17);

            p.Text(M, y + 8, "Largest files", 11, true, Ink);
            BarList(p, M, y + 20, colW, rows, m.Files.Count, i => m.Files[i].Name, i => m.Files[i].Size,
                i => PdfColor.Hex(FileCategories.Info(m.Files[i].Category).LightHex));

            double rx = M + colW + 30;
            p.Text(rx, y + 8, "Largest folders (including sub-folders)", 11, true, Ink);
            BarList(p, rx, y + 20, colW, rows, m.Folders.Count, i => m.Folders[i].FullPath, i => m.Folders[i].Size, i => Blue);
            p.Text(rx, h - 44, "Folders that only hold one big sub-folder are left out, so each bar points at a different place.", 7.5, false, Ink2);
        }

        private static void BarList(PdfPage p, double x, double y, double w, int rows, int available,
            Func<int, string> label, Func<int, long> value, Func<int, PdfColor> color)
        {
            int n = Math.Min(rows, available);
            if (n == 0) { p.Text(x, y + 10, "None.", 8, false, Ink2); return; }
            long max = Math.Max(1, value(0));
            double labelW = w * 0.42, valueW = 52, barMax = w - labelW - valueW;
            for (int i = 0; i < n; i++)
            {
                double ry = y + i * 17;
                p.TextFitLeft(x, ry + 9, labelW - 6, label(i), 7.5, false, Ink);
                double bw = Math.Max(1, barMax * value(i) / max);
                p.Bar(x + labelW, ry + 2, bw, 9, color(i));
                p.Text(x + labelW + bw + 4, ry + 9, Fmt.Size(value(i)), 7, false, Ink2);
            }
            p.Line(x + labelW, y, x + labelW, y + n * 17, Axis, 0.5);
        }

        // ---------------------------------------------------------------- tables

        private sealed class Col
        {
            public string Head; public double Width; public bool Right; public bool FitLeft;
            public Col(string head, double width, bool right, bool fitLeft) { Head = head; Width = width; Right = right; FitLeft = fitLeft; }
        }

        private static void Table(PdfDocument doc, double w, double h, string title, string sub, Col[] cols, int rowCount, Func<int, int, string> cell, Func<int, PdfColor?> swatch)
        {
            // The last column takes the remaining width.
            double fixedW = 0;
            for (int i = 0; i < cols.Length - 1; i++) fixedW += cols[i].Width;
            cols[cols.Length - 1].Width = w - 2 * M - fixedW;

            int row = 0;
            bool first = true;
            while (row < rowCount || first)
            {
                var p = doc.AddPage(w, h);
                double y = Heading(p, first ? title : title + " (continued)", first ? sub : null, w);
                first = false;
                double x = M;
                foreach (var c in cols)
                {
                    if (c.Right) p.TextRight(x + c.Width - 4, y + 8, c.Head, 7.5, true, Ink2);
                    else p.Text(x + 2, y + 8, c.Head, 7.5, true, Ink2);
                    x += c.Width;
                }
                y += 12;
                p.Line(M, y, w - M, y, Axis, 0.6);
                const double rh = 12.5;
                while (row < rowCount && y + rh < h - 34)
                {
                    x = M;
                    for (int ci = 0; ci < cols.Length; ci++)
                    {
                        var c = cols[ci];
                        string s = cell(row, ci) ?? "";
                        double tx = x + 2, tw = c.Width - 6;
                        if (ci == 1 && swatch != null)
                        {
                            var sc = swatch(row);
                            if (sc.HasValue) { p.FillRect(x + 2, y + 3.5, 6, 6, sc.Value); tx += 9; tw -= 9; }
                        }
                        if (c.Right) p.TextRight(x + c.Width - 4, y + 9, PdfDocumentFit(s, c.Width - 6), 7.5, false, Ink);
                        else if (c.FitLeft) p.TextFitLeft(tx, y + 9, tw, s, 7.5, false, Ink);
                        else p.TextFit(tx, y + 9, tw, s, 7.5, ci == 1 && swatch != null, Ink);
                        x += c.Width;
                    }
                    y += rh;
                    p.Line(M, y, w - M, y, Grid, 0.4);
                    row++;
                }
                if (rowCount == 0) { p.Text(M, y + 12, "None.", 8, false, Ink2); break; }
            }
        }

        private static string PdfDocumentFit(string s, double width) { return PdfPage.Fit(s, width, 7.5, false); }

        private static void FilesTable(PdfDocument doc, ReportModel m, double w, double h)
        {
            var cols = new[]
            {
                new Col("#", 26, true, false), new Col("Name", 190, false, false), new Col("Size", 62, true, false),
                new Col("Share", 42, true, false), new Col("Modified", 74, false, false), new Col("Type", 112, false, false),
                new Col("Folder", 0, false, true)
            };
            Table(doc, w, h, "Largest files", "The " + Fmt.Count(m.Files.Count) + " largest matching files. Share is of all matching files (" + Fmt.Size(m.Total) + ").",
                cols, m.Files.Count, (r, c) =>
                {
                    var f = m.Files[r];
                    switch (c)
                    {
                        case 0: return (r + 1).ToString();
                        case 1: return f.Name;
                        case 2: return Fmt.Size(f.Size);
                        case 3: return Fmt.Percent(m.Share(f.Size));
                        case 4: return Fmt.Date(f.Modified);
                        case 5: return FileCategories.Info(f.Category).Name;
                        default: return f.FolderPath;
                    }
                }, r => PdfColor.Hex(FileCategories.Info(m.Files[r].Category).LightHex));
        }

        private static void FoldersTable(PdfDocument doc, ReportModel m, double w, double h)
        {
            var cols = new[]
            {
                new Col("#", 26, true, false), new Col("Folder", 430, false, true), new Col("Size", 66, true, false),
                new Col("Share", 44, true, false), new Col("Files", 66, true, false), new Col("Directly in folder", 0, true, false)
            };
            Table(doc, w, h, "Largest folders", "Sizes include sub-folders. Only folders of at least the map-detail size are listed.",
                cols, m.Folders.Count, (r, c) =>
                {
                    var f = m.Folders[r];
                    switch (c)
                    {
                        case 0: return (r + 1).ToString();
                        case 1: return f.FullPath;
                        case 2: return Fmt.Size(f.Size);
                        case 3: return Fmt.Percent(m.Share(f.Size));
                        case 4: return Fmt.Count(f.FileCount);
                        default: return Fmt.Size(f.DirectSize);
                    }
                }, null);
        }

        private static void TypesTable(PdfDocument doc, ReportModel m, double w, double h)
        {
            var list = m.Result.Extensions;
            int n = Math.Min(list.Count, 60);
            var cols = new[]
            {
                new Col("#", 26, true, false), new Col("Extension", 120, false, false), new Col("Type", 170, false, false),
                new Col("Files", 80, true, false), new Col("Size", 80, true, false), new Col("Share", 0, false, false)
            };
            Table(doc, w, h, "File extensions", "The " + n + " extensions using the most space.", cols, n, (r, c) =>
            {
                var e = list[r];
                switch (c)
                {
                    case 0: return (r + 1).ToString();
                    case 1: return e.Extension.Length == 0 ? "(none)" : "." + e.Extension;
                    case 2: return FileCategories.Info(e.Category).Name;
                    case 3: return Fmt.Count(e.Count);
                    case 4: return Fmt.Size(e.Bytes);
                    default: return "      " + Fmt.Percent(m.Share(e.Bytes));
                }
            }, r => PdfColor.Hex(FileCategories.Info(list[r].Category).LightHex));
        }

        private static void SkippedTable(PdfDocument doc, ReportModel m, double w, double h)
        {
            var list = m.Result.Skipped;
            int n = Math.Min(list.Count, 300);
            var cols = new[] { new Col("Folder", 520, false, true), new Col("Reason", 0, false, false) };
            string sub = Fmt.Count(m.Result.SkippedTotal) + " folders could not be read" +
                (m.Result.RanAsAdministrator ? "." : ". Running as administrator reaches most of them.") +
                (m.Result.SkippedTotal > n ? " The first " + n + " are listed." : "");
            Table(doc, w, h, "Folders not read", sub, cols, n, (r, c) => c == 0 ? list[r].Path : list[r].Reason, null);
        }

        private static List<string> Wrap(string text, double width, double size, bool bold)
        {
            var lines = new List<string>();
            var words = text.Split(' ');
            string cur = "";
            foreach (var word in words)
            {
                string t = cur.Length == 0 ? word : cur + " " + word;
                if (PdfPage.Measure(t, size, bold) <= width || cur.Length == 0) cur = t;
                else { lines.Add(cur); cur = word; }
            }
            if (cur.Length > 0) lines.Add(cur);
            return lines;
        }
    }
}
