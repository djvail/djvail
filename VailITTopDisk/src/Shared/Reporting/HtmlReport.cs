using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using VailITTopDisk.Core;

namespace VailITTopDisk.Reporting
{
    /// <summary>
    /// The interactive report: one self-contained .html file (no internet needed) with zoomable folder
    /// and file treemaps, a sunburst, bar charts and searchable, sortable tables. The page itself is
    /// Reporting/HtmlTemplate.html (embedded in the program); this class fills in the data as JSON.
    /// </summary>
    public static class HtmlReport
    {
        public const string ResourceName = "VailITTopDisk.HtmlTemplate.html";

        public static void Write(ReportModel m, string path)
        {
            string template = LoadTemplate();
            string json = BuildJson(m);
            string title = "VailITTopDisk - " + m.Title + " - " + m.TargetText;
            string html = template
                .Replace("__TITLE__", HtmlEscape(title))
                .Replace("/*__DATA__*/null", json);
            File.WriteAllText(path, html, new UTF8Encoding(false));
        }

        private static string LoadTemplate()
        {
            var asm = typeof(HtmlReport).Assembly;
            using (var s = asm.GetManifestResourceStream(ResourceName))
            {
                if (s == null) throw new InvalidOperationException("The HTML report template is missing from the program.");
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        private static string BuildJson(ReportModel m)
        {
            var r = m.Result;
            var j = new Json();
            j.Begin('{');

            j.Key("meta"); j.Begin('{');
            j.Prop("title", m.Title);
            j.Prop("targets", m.TargetText);
            j.Prop("subtitle", m.Subtitle);
            j.Prop("computer", r.ComputerName);
            j.Prop("generated", m.Generated.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            j.Prop("demo", r.IsDemo);
            j.Prop("cancelled", r.Cancelled);
            j.Prop("engine", r.EngineUsed ?? "");
            j.Prop("admin", r.RanAsAdministrator);
            j.Prop("duration", Fmt.Duration(r.Duration));
            j.Prop("total", r.BytesMatched);
            j.Prop("filesMatched", r.FilesMatched);
            j.Prop("filesSeen", r.FilesSeen);
            j.Prop("folders", r.FoldersScanned);
            j.Prop("skippedTotal", r.SkippedTotal);
            j.Prop("peakMemory", r.PeakMemoryBytes);
            j.Prop("version", m.AppVersion);
            j.Key("filters"); j.Begin('['); foreach (var f in m.Filters) j.Value(f); j.End(']');
            j.Key("notes"); j.Begin('['); foreach (var n in r.Notes) j.Value(n); j.End(']');
            j.End('}');

            j.Key("cats"); j.Begin('[');
            foreach (var c in FileCategories.All)
            {
                long count = 0, bytes = 0;
                foreach (var cs in r.Categories) if (cs.Category == c.Category) { count = cs.Count; bytes = cs.Bytes; }
                j.Begin('{');
                j.Prop("name", c.Name); j.Prop("light", c.LightHex); j.Prop("dark", c.DarkHex); j.Prop("ink", c.InkHex);
                j.Prop("count", count); j.Prop("bytes", bytes);
                j.End('}');
            }
            j.End(']');

            j.Key("drives"); j.Begin('[');
            foreach (var d in r.Drives)
            {
                long found = 0;
                foreach (var root in r.Roots) if (root.RootPath.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) found += root.Size;
                j.Begin('{');
                j.Prop("name", d.Name); j.Prop("label", d.Label ?? ""); j.Prop("format", d.Format ?? "");
                j.Prop("total", d.TotalBytes); j.Prop("free", d.FreeBytes); j.Prop("found", Math.Min(found, d.UsedBytes));
                j.End('}');
            }
            j.End(']');

            // Files: all of the kept top files (the HTML table pages through them).
            var dirIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var dirs = new List<string>();
            j.Key("files"); j.Begin('[');
            foreach (var f in r.TopFiles)
            {
                string dir = f.FolderPath;
                int di;
                if (!dirIndex.TryGetValue(dir, out di)) { di = dirs.Count; dirs.Add(dir); dirIndex[dir] = di; }
                j.Begin('[');
                j.Value(f.Name); j.Value(di); j.Value(f.Size);
                j.Value(f.Modified == DateTime.MinValue ? "" : Fmt.Date(f.Modified));
                j.Value(f.Extension); j.Value((int)f.Category); j.Value(m.AttributeText(f.Attributes));
                j.End(']');
            }
            j.End(']');
            j.Key("dirs"); j.Begin('['); foreach (var d in dirs) j.Value(d); j.End(']');

            j.Key("folders"); j.Begin('[');
            foreach (var f in ReportModel.LargestFolders(r, 500))
            {
                j.Begin('['); j.Value(f.FullPath); j.Value(f.Size); j.Value(f.FileCount); j.Value(f.DirectSize); j.End(']');
            }
            j.End(']');

            j.Key("exts"); j.Begin('[');
            foreach (var e in r.Extensions)
            {
                j.Begin('['); j.Value(e.Extension); j.Value((int)e.Category); j.Value(e.Count); j.Value(e.Bytes); j.End(']');
            }
            j.End(']');

            j.Key("skipped"); j.Begin('[');
            foreach (var s in r.Skipped) { j.Begin('['); j.Value(s.Path); j.Value(s.Reason); j.End(']'); }
            j.End(']');

            j.Key("folderMap"); MapJson(j, m.FolderMap);
            j.Key("fileMap"); MapJson(j, m.FileMap);
            j.End('}');
            return j.ToString();
        }

        /// <summary>Map nodes as {n: name, s: size, k: kind, c: category, p: path, f: file count, ch: [children]}.</summary>
        private static void MapJson(Json j, MapNode n)
        {
            j.Begin('{');
            j.Prop("n", n.Label);
            j.Prop("s", n.Size);
            j.Prop("k", (int)n.Kind);
            if (n.Kind == MapNodeKind.File || n.Kind == MapNodeKind.Group) j.Prop("c", (int)n.Category);
            if (!string.IsNullOrEmpty(n.Path)) j.Prop("p", n.Path);
            if (n.FileCount > 0) j.Prop("f", n.FileCount);
            if (n.Children.Count > 0)
            {
                j.Key("ch"); j.Begin('[');
                foreach (var c in n.Children) MapJson(j, c);
                j.End(']');
            }
            j.End('}');
        }

        private static string HtmlEscape(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        /// <summary>A minimal JSON writer (no library needed). Safe to embed inside a script tag.</summary>
        private sealed class Json
        {
            private readonly StringBuilder _sb = new StringBuilder(1 << 16);
            private bool _needComma;

            public void Begin(char c) { Comma(); _sb.Append(c); _needComma = false; }
            public void End(char c) { _sb.Append(c); _needComma = true; }
            public void Key(string k) { Comma(); Str(k); _sb.Append(':'); _needComma = false; }
            public void Prop(string k, string v) { Key(k); Value(v); }
            public void Prop(string k, long v) { Key(k); Value(v); }
            public void Prop(string k, bool v) { Key(k); Comma(); _sb.Append(v ? "true" : "false"); _needComma = true; }
            public void Value(string v) { Comma(); if (v == null) _sb.Append("null"); else Str(v); _needComma = true; }
            public void Value(long v) { Comma(); _sb.Append(v.ToString(CultureInfo.InvariantCulture)); _needComma = true; }

            private void Comma() { if (_needComma) _sb.Append(','); }

            private void Str(string s)
            {
                _sb.Append('"');
                foreach (char ch in s)
                {
                    switch (ch)
                    {
                        case '"': _sb.Append("\\\""); break;
                        case '\\': _sb.Append("\\\\"); break;
                        case '\n': _sb.Append("\\n"); break;
                        case '\r': _sb.Append("\\r"); break;
                        case '\t': _sb.Append("\\t"); break;
                        case '<': _sb.Append("\\u003c"); break;   // never close the <script> early
                        case '>': _sb.Append("\\u003e"); break;
                        case '&': _sb.Append("\\u0026"); break;
                        default:
                            // Control characters, and the two line separators JavaScript treats as newlines.
                            if (ch < 0x20 || ch == (char)0x2028 || ch == (char)0x2029) _sb.Append("\\u").Append(((int)ch).ToString("x4"));
                            else _sb.Append(ch);
                            break;
                    }
                }
                _sb.Append('"');
            }

            public override string ToString() { return _sb.ToString(); }
        }
    }
}
