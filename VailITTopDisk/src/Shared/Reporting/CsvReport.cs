using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using VailITTopDisk.Core;

namespace VailITTopDisk.Reporting
{
    /// <summary>
    /// Plain CSV files for Excel, Power BI or scripts: one for files, one for folders, one for file types.
    /// UTF-8 with a byte-order mark (so Excel shows accented names correctly), comma-separated,
    /// sizes in bytes plus a readable column, dates as yyyy-MM-dd HH:mm.
    /// </summary>
    public static class CsvReport
    {
        /// <summary>Writes the three files and returns their paths. <paramref name="basePath"/> has no extension.</summary>
        public static List<string> Write(ReportModel m, string basePath)
        {
            var written = new List<string>();
            var inv = CultureInfo.InvariantCulture;

            string files = basePath + "_files.csv";
            using (var w = Open(files))
            {
                Row(w, "Rank", "Name", "Folder", "Full path", "Size (bytes)", "Size", "Share of total", "Modified", "Extension", "Type", "Attributes");
                int i = 0;
                foreach (var f in m.Files)
                {
                    i++;
                    Row(w, i.ToString(inv), f.Name, f.FolderPath, f.FullPath, f.Size.ToString(inv), Fmt.SizeInvariant(f.Size),
                        (m.Share(f.Size) * 100).ToString("0.000", inv) + "%", Fmt.Date(f.Modified), f.Extension,
                        FileCategories.Info(f.Category).Name, m.AttributeText(f.Attributes));
                }
            }
            written.Add(files);

            string folders = basePath + "_folders.csv";
            using (var w = Open(folders))
            {
                Row(w, "Rank", "Folder", "Size (bytes)", "Size", "Share of total", "Files", "Directly in folder (bytes)", "Depth");
                int i = 0;
                foreach (var f in m.Folders)
                {
                    i++;
                    Row(w, i.ToString(inv), f.FullPath, f.Size.ToString(inv), Fmt.SizeInvariant(f.Size),
                        (m.Share(f.Size) * 100).ToString("0.000", inv) + "%", f.FileCount.ToString(inv), f.DirectSize.ToString(inv), f.Depth.ToString(inv));
                }
            }
            written.Add(folders);

            string types = basePath + "_types.csv";
            using (var w = Open(types))
            {
                Row(w, "Extension", "Type", "Files", "Size (bytes)", "Size", "Share of total");
                foreach (var e in m.Result.Extensions)
                {
                    Row(w, e.Extension.Length == 0 ? "(none)" : e.Extension, FileCategories.Info(e.Category).Name, e.Count.ToString(inv),
                        e.Bytes.ToString(inv), Fmt.SizeInvariant(e.Bytes), (m.Share(e.Bytes) * 100).ToString("0.000", inv) + "%");
                }
            }
            written.Add(types);
            return written;
        }

        private static StreamWriter Open(string path)
        {
            return new StreamWriter(path, false, new UTF8Encoding(true));
        }

        private static void Row(TextWriter w, params string[] cells)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Escape(cells[i]));
            }
            w.WriteLine(sb.ToString());
        }

        /// <summary>Quotes when needed; also stops Excel treating a leading = + - @ as a formula.</summary>
        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s[0] == '=' || s[0] == '+' || s[0] == '@' || (s[0] == '-' && s.Length > 1 && !char.IsDigit(s[1]))) s = "'" + s;
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
