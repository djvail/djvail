using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace VailITTopDisk.Core
{
    /// <summary>Case-insensitive * and ? wildcards, compiled once to a regular expression.</summary>
    public sealed class Wildcard
    {
        private readonly Regex _regex;
        public string Pattern { get; private set; }

        public Wildcard(string pattern)
        {
            Pattern = pattern;
            var sb = new StringBuilder("^");
            foreach (char ch in pattern)
            {
                if (ch == '*') sb.Append(".*");
                else if (ch == '?') sb.Append('.');
                else sb.Append(Regex.Escape(ch.ToString()));
            }
            sb.Append('$');
            _regex = new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
        }

        public bool IsMatch(string text) { return _regex.IsMatch(text); }

        public static bool HasWildcards(string s) { return s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0; }

        /// <summary>Splits "a; b, c" or one-per-line text into trimmed, non-empty items.</summary>
        public static List<string> SplitList(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (var part in text.Split(new[] { ';', ',', '\r', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }

        /// <summary>Normalises "*.MP4", ".mp4" or "mp4" to "mp4".</summary>
        public static string NormaliseExtension(string ext)
        {
            string e = ext.Trim();
            if (e.StartsWith("*", StringComparison.Ordinal)) e = e.Substring(1);
            if (e.StartsWith(".", StringComparison.Ordinal)) e = e.Substring(1);
            return e.ToLowerInvariant();
        }
    }
}
