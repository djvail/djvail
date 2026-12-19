using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VailITNetInfo.Reporting
{
    /// <summary>
    /// Works out whether, and what, changed since the last saved report.
    /// </summary>
    /// <remarks>
    /// Every report stores a fingerprint (a SHA-256 of its settings), so "did anything change?" is a
    /// simple string compare that works for all three formats. To list *what* changed, the previous
    /// text report is read back into "[Section] Name: value" lines and compared with the new ones.
    /// </remarks>
    public static class ChangeTracker
    {
        // RegexOptions.Compiled builds the expression into IL the first time it is used (at run time).
        // The .NET 10 edition uses [GeneratedRegex], which does that at compile time.
        private static readonly Regex FingerprintPattern =
            new Regex(@"Fingerprint\W{0,40}?(?<hash>[0-9A-F]{64})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex FieldPattern =
            new Regex(@"^  (?<name>\S.*?) \.{2,} : (?<value>.*)$", RegexOptions.Compiled);

        /// <summary>The fingerprint stored in a saved report, or null if the file has none.</summary>
        public static string ReadFingerprint(string path)
        {
            try
            {
                using (var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    var buffer = new char[64 * 1024];
                    var length = reader.ReadBlock(buffer, 0, buffer.Length);
                    var match = FingerprintPattern.Match(new string(buffer, 0, length));
                    return match.Success ? match.Groups["hash"].Value.ToUpperInvariant() : null;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>Reads a text report back into setting lines (fields marked * are skipped).</summary>
        public static List<string> ReadSettingLines(string textReportPath)
        {
            var lines = new List<string>();
            string section = null, field = null;
            foreach (var line in File.ReadLines(textReportPath))
            {
                Match m;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2);
                    field = null;
                }
                else if (section == null)
                {
                    continue;   // the header above the first section
                }
                else if ((m = FieldPattern.Match(line)).Success)
                {
                    field = m.Groups["name"].Value;
                    if (field.EndsWith("*"))
                        field = null;
                    else
                        lines.Add(ReportDocument.SettingLine(section, field, m.Groups["value"].Value));
                }
                else if (field != null && line.StartsWith("          ") && line.Trim().Length > 0)
                {
                    lines.Add(ReportDocument.SettingLine(section, field, line.Trim()));   // another value
                }
            }
            return lines;
        }

        /// <summary>Lines only in <paramref name="before"/> (removed) and only in <paramref name="after"/> (added).</summary>
        public static void Compare(IEnumerable<string> before, IEnumerable<string> after, out List<string> removed, out List<string> added)
        {
            // Count each line, so a value that appears twice is still matched correctly.
            var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
            var beforeList = before.ToList();
            foreach (var line in beforeList)
            {
                int n;
                remaining.TryGetValue(line, out n);
                remaining[line] = n + 1;
            }

            added = new List<string>();
            foreach (var line in after)
            {
                int count;
                if (remaining.TryGetValue(line, out count) && count > 0)
                    remaining[line] = count - 1;
                else
                    added.Add(line);
            }

            removed = new List<string>();
            foreach (var line in beforeList)
            {
                int count;
                if (remaining.TryGetValue(line, out count) && count > 0)
                {
                    removed.Add(line);
                    remaining[line] = count - 1;
                }
            }
        }
    }
}
