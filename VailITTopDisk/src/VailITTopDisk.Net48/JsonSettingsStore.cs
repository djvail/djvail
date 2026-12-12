using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using VailITTopDisk.Core;

namespace VailITTopDisk
{
    /// <summary>
    /// Reads and writes the settings file with JavaScriptSerializer (part of .NET Framework).
    /// It creates the object with its constructor and only sets the values in the file, so settings
    /// missing from an older file keep their (safe) defaults. Same file format as the .NET 10 edition.
    /// </summary>
    internal sealed class JsonSettingsStore : ISettingsStore
    {
        public JsonSettingsStore(string path) { FilePath = path; }

        public string FilePath { get; private set; }

        public AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (s != null) { s.Normalise(); return s; }
                }
            }
            catch (Exception) { /* a damaged file falls back to the defaults */ }
            return new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string json = Indent(new JavaScriptSerializer().Serialize(settings));
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        /// <summary>JavaScriptSerializer writes one long line; this makes the file easy to read and edit.</summary>
        private static string Indent(string json)
        {
            var sb = new StringBuilder();
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) sb.Append(json[++i]);
                    else if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inString = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(json[++i]); break; }
                        depth++; NewLine(sb, depth); break;
                    case '}':
                    case ']': depth--; NewLine(sb, depth); sb.Append(c); break;
                    case ',': sb.Append(c); NewLine(sb, depth); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static void NewLine(StringBuilder sb, int depth)
        {
            sb.Append("\r\n").Append(' ', depth * 2);
        }
    }
}
