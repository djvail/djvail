using System;
using System.Collections.Generic;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting.Xlsx;

namespace VailITTopDisk.Reporting
{
    /// <summary>
    /// The Excel workbook: Summary (with two live bar charts), Largest files, Largest folders,
    /// File types, Not read, and - when the app supplies pictures - a Maps sheet with the treemaps.
    /// </summary>
    public static class XlsxReport
    {
        private const double GB = 1024.0 * 1024 * 1024;

        /// <param name="mapPictures">Optional PNG treemaps (title, png bytes, width px, height px) drawn by the Windows app.</param>
        public static void Write(ReportModel m, string path, IList<Tuple<string, byte[], int, int>> mapPictures)
        {
            var r = m.Result;
            var wb = new XlsxWorkbook { Title = "VailITTopDisk - " + m.Title + " - " + m.TargetText };

            var sum = wb.AddSheet("Summary");
            var files = wb.AddSheet("Largest files");
            var folders = wb.AddSheet("Largest folders");
            var types = wb.AddSheet("File types");

            // ---------------- Largest files
            string[] fh = { "#", "Name", "Size", "Size (bytes)", "Share", "Modified", "Type", "Extension", "Folder", "Full path", "Attributes" };
            double[] fw = { 6, 42, 12, 16, 8, 17, 24, 10, 60, 80, 18 };
            for (int c = 0; c < fh.Length; c++) { files.Set(0, c, fh[c], XStyle.Header); files.Width(c, fw[c]); }
            for (int i = 0; i < m.Files.Count; i++)
            {
                var f = m.Files[i];
                int row = i + 1;
                files.Set(row, 0, i + 1, XStyle.Integer);
                files.Set(row, 1, f.Name);
                files.Set(row, 2, f.Size / GB, XStyle.Gigabytes);
                files.Set(row, 3, f.Size, XStyle.Integer);
                files.Set(row, 4, m.Share(f.Size), XStyle.Percent);
                files.Set(row, 5, f.Modified, XStyle.DateTime);
                files.Set(row, 6, FileCategories.Info(f.Category).Name);
                files.Set(row, 7, f.Extension);
                files.Set(row, 8, f.FolderPath);
                files.Set(row, 9, f.FullPath);
                files.Set(row, 10, m.AttributeText(f.Attributes));
            }
            files.FreezeRows = 1;
            files.AutoFilter = "A1:K" + (m.Files.Count + 1);

            // ---------------- Largest folders
            string[] dh = { "#", "Folder", "Size", "Size (bytes)", "Share", "Files", "Directly in folder", "Depth" };
            double[] dw = { 6, 90, 12, 16, 8, 12, 18, 7 };
            for (int c = 0; c < dh.Length; c++) { folders.Set(0, c, dh[c], XStyle.Header); folders.Width(c, dw[c]); }
            for (int i = 0; i < m.Folders.Count; i++)
            {
                var f = m.Folders[i];
                int row = i + 1;
                folders.Set(row, 0, i + 1, XStyle.Integer);
                folders.Set(row, 1, f.FullPath);
                folders.Set(row, 2, f.Size / GB, XStyle.Gigabytes);
                folders.Set(row, 3, f.Size, XStyle.Integer);
                folders.Set(row, 4, m.Share(f.Size), XStyle.Percent);
                folders.Set(row, 5, f.FileCount, XStyle.Integer);
                folders.Set(row, 6, f.DirectSize / GB, XStyle.Gigabytes);
                folders.Set(row, 7, f.Depth, XStyle.Integer);
            }
            folders.FreezeRows = 1;
            folders.AutoFilter = "A1:H" + (m.Folders.Count + 1);

            // ---------------- File types (extensions)
            string[] th = { "Extension", "Type", "Files", "Size", "Size (bytes)", "Share" };
            double[] tw = { 14, 28, 12, 12, 16, 8 };
            for (int c = 0; c < th.Length; c++) { types.Set(0, c, th[c], XStyle.Header); types.Width(c, tw[c]); }
            for (int i = 0; i < r.Extensions.Count; i++)
            {
                var e = r.Extensions[i];
                int row = i + 1;
                types.Set(row, 0, e.Extension.Length == 0 ? "(none)" : "." + e.Extension);
                types.Set(row, 1, FileCategories.Info(e.Category).Name);
                types.Set(row, 2, e.Count, XStyle.Integer);
                types.Set(row, 3, e.Bytes / GB, XStyle.Gigabytes);
                types.Set(row, 4, e.Bytes, XStyle.Integer);
                types.Set(row, 5, m.Share(e.Bytes), XStyle.Percent);
            }
            types.FreezeRows = 1;
            types.AutoFilter = "A1:F" + (r.Extensions.Count + 1);

            // ---------------- Summary
            sum.Width(0, 28); sum.Width(1, 22); sum.Width(2, 14); sum.Width(3, 12); sum.Width(4, 3);
            sum.Set(0, 0, "Disk space report: " + m.TargetText, XStyle.Title);
            sum.Set(1, 0, "VailITTopDisk  ·  " + m.Subtitle, XStyle.Muted);
            int y = 3;
            sum.Set(y++, 0, "Size of matching files", XStyle.Bold); sum.Set(y - 1, 1, r.BytesMatched / GB, XStyle.Gigabytes);
            sum.Set(y++, 0, "Matching files", XStyle.Bold); sum.Set(y - 1, 1, r.FilesMatched, XStyle.Integer);
            sum.Set(y++, 0, "Files looked at", XStyle.Bold); sum.Set(y - 1, 1, r.FilesSeen, XStyle.Integer);
            sum.Set(y++, 0, "Folders scanned", XStyle.Bold); sum.Set(y - 1, 1, r.FoldersScanned, XStyle.Integer);
            sum.Set(y++, 0, "Folders not read", XStyle.Bold); sum.Set(y - 1, 1, r.SkippedTotal, XStyle.Integer);
            sum.Set(y++, 0, "Scan time", XStyle.Bold); sum.Set(y - 1, 1, Fmt.Duration(r.Duration));
            sum.Set(y++, 0, "Scanned at", XStyle.Bold); sum.Set(y - 1, 1, r.StartedLocal, XStyle.DateTime);
            sum.Set(y++, 0, "Engine", XStyle.Bold); sum.Set(y - 1, 1, (r.EngineUsed ?? "") + (r.RanAsAdministrator ? " (administrator)" : ""));
            foreach (var f in m.Filters) sum.Set(y++, 0, f, XStyle.Muted);
            foreach (var n in r.Notes) sum.Set(y++, 0, n, XStyle.Muted);

            y++;
            if (r.Drives.Count > 0)
            {
                sum.Set(y, 0, "Drive", XStyle.Header); sum.Set(y, 1, "Label / format", XStyle.Header);
                sum.Set(y, 2, "Used", XStyle.Header); sum.Set(y, 3, "Free", XStyle.Header);
                y++;
                foreach (var d in r.Drives)
                {
                    sum.Set(y, 0, d.Name);
                    sum.Set(y, 1, (string.IsNullOrEmpty(d.Label) ? "" : d.Label + " ") + "(" + d.Format + ")");
                    sum.Set(y, 2, d.UsedBytes / GB, XStyle.Gigabytes);
                    sum.Set(y, 3, d.TotalBytes > 0 ? (double)d.FreeBytes / d.TotalBytes : 0, XStyle.Percent);
                    y++;
                }
                y++;
            }

            // Space by type: the table the first chart reads.
            int catTop = y;
            sum.Set(y, 0, "File type", XStyle.Header); sum.Set(y, 1, "Files", XStyle.Header);
            sum.Set(y, 2, "Size", XStyle.Header); sum.Set(y, 3, "Share", XStyle.Header);
            y++;
            var catNames = new List<string>(); var catValues = new List<double>(); var catColors = new List<string>();
            foreach (var c in r.Categories)
            {
                var info = FileCategories.Info(c.Category);
                sum.Set(y, 0, info.Name);
                sum.Set(y, 1, c.Count, XStyle.Integer);
                sum.Set(y, 2, c.Bytes / GB, XStyle.Gigabytes);
                sum.Set(y, 3, m.Share(c.Bytes), XStyle.Percent);
                catNames.Add(info.Name); catValues.Add(Math.Round(c.Bytes / GB, 2)); catColors.Add(info.LightHex);
                y++;
            }
            if (catNames.Count > 0)
            {
                sum.Charts.Add(new XlsxBarChart
                {
                    Title = "Space by file type (GB)",
                    SeriesName = "Size (GB)",
                    CategoryRange = sum.Ref + "!$A$" + (catTop + 2) + ":$A$" + (catTop + 1 + catNames.Count),
                    ValueRange = sum.Ref + "!$C$" + (catTop + 2) + ":$C$" + (catTop + 1 + catNames.Count),
                    Categories = catNames.ToArray(),
                    Values = catValues.ToArray(),
                    PointColors = catColors.ToArray(),
                    FromCol = 5, FromRow = 2, ToCol = 14, ToRow = 20
                });
            }

            int topN = Math.Min(15, m.Files.Count);
            if (topN > 0)
            {
                var names = new string[topN]; var vals = new double[topN]; var cols = new string[topN];
                for (int i = 0; i < topN; i++)
                {
                    names[i] = m.Files[i].Name;
                    vals[i] = Math.Round(m.Files[i].Size / GB, 2);
                    cols[i] = FileCategories.Info(m.Files[i].Category).LightHex;
                }
                sum.Charts.Add(new XlsxBarChart
                {
                    Title = "Largest " + topN + " files (GB)",
                    SeriesName = "Size (GB)",
                    CategoryRange = files.Ref + "!$B$2:$B$" + (topN + 1),
                    ValueRange = files.Ref + "!$C$2:$C$" + (topN + 1),
                    Categories = names, Values = vals, PointColors = cols,
                    FromCol = 5, FromRow = 21, ToCol = 14, ToRow = 44
                });
            }

            // ---------------- Not read
            if (r.SkippedTotal > 0)
            {
                var sk = wb.AddSheet("Not read");
                sk.Set(0, 0, "Folder", XStyle.Header); sk.Set(0, 1, "Reason", XStyle.Header);
                sk.Width(0, 100); sk.Width(1, 40);
                for (int i = 0; i < r.Skipped.Count; i++) { sk.Set(i + 1, 0, r.Skipped[i].Path); sk.Set(i + 1, 1, r.Skipped[i].Reason); }
                if (r.SkippedTotal > r.Skipped.Count)
                    sk.Set(r.Skipped.Count + 2, 0, "... and " + Fmt.Count(r.SkippedTotal - r.Skipped.Count) + " more", XStyle.Muted);
                sk.FreezeRows = 1;
            }

            // ---------------- Maps (pictures drawn by the Windows app)
            if (mapPictures != null && mapPictures.Count > 0)
            {
                var maps = wb.AddSheet("Maps");
                int row = 0;
                foreach (var pic in mapPictures)
                {
                    maps.Set(row, 0, pic.Item1, XStyle.Title);
                    maps.Images.Add(new XlsxImage { Png = pic.Item2, Col = 0, Row = row + 1, WidthPx = pic.Item3, HeightPx = pic.Item4, Name = pic.Item1 });
                    row += 3 + (int)Math.Ceiling(pic.Item4 / 20.0);
                }
            }

            wb.Save(path);
        }
    }
}
