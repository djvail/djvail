// Shared by both editions. Written in C# 7.3 so the .NET Framework 4.8 edition can compile it too.
using System;
using System.Globalization;

namespace VailITTopDisk.Core
{
    /// <summary>Formatting helpers for sizes, counts and dates (binary units, like Windows Explorer).</summary>
    public static class Fmt
    {
        private static readonly string[] Units = { "bytes", "KB", "MB", "GB", "TB", "PB" };

        /// <summary>1536 -> "1.50 KB". Uses 1024-based units, labelled KB/MB/GB as Explorer does.</summary>
        public static string Size(long bytes)
        {
            if (bytes < 1024) return bytes.ToString("N0", CultureInfo.CurrentCulture) + (bytes == 1 ? " byte" : " bytes");
            double v = bytes;
            int u = 0;
            while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
            string f = v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
            return v.ToString(f, CultureInfo.CurrentCulture) + " " + Units[u];
        }

        /// <summary>Same as <see cref="Size"/> but always with invariant culture (for reports read by scripts).</summary>
        public static string SizeInvariant(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
            double v = bytes;
            int u = 0;
            while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
            string f = v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
            return v.ToString(f, CultureInfo.InvariantCulture) + " " + Units[u];
        }

        public static string Count(long n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

        public static string Percent(double fraction)
        {
            if (double.IsNaN(fraction) || double.IsInfinity(fraction)) return "";
            double p = fraction * 100;
            return (p >= 10 ? p.ToString("0", CultureInfo.CurrentCulture) : p.ToString("0.0", CultureInfo.CurrentCulture)) + "%";
        }

        public static string Date(DateTime local)
        {
            if (local == DateTime.MinValue) return "";
            return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public static string Duration(TimeSpan t)
        {
            if (t.TotalSeconds < 60) return t.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s";
            if (t.TotalMinutes < 60) return ((int)t.TotalMinutes) + " min " + t.Seconds + " s";
            return ((int)t.TotalHours) + " h " + t.Minutes + " min";
        }

        /// <summary>FILETIME (100 ns ticks since 1601 UTC) to local DateTime; MinValue if out of range.</summary>
        public static DateTime FromFileTime(long fileTime)
        {
            if (fileTime <= 0 || fileTime > 2650467743999999999L) return DateTime.MinValue;
            try { return DateTime.FromFileTimeUtc(fileTime).ToLocalTime(); }
            catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }

        /// <summary>Parses "500", "500 MB", "1.5GB", "200k" into bytes. Returns false on rubbish.</summary>
        public static bool TryParseSize(string text, out long bytes)
        {
            bytes = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim().ToUpperInvariant().Replace(" ", "");
            long mult = 1;
            string[] suffixes = { "PB", "TB", "GB", "MB", "KB", "B", "P", "T", "G", "M", "K" };
            long[] mults = { 1L << 50, 1L << 40, 1L << 30, 1L << 20, 1L << 10, 1, 1L << 50, 1L << 40, 1L << 30, 1L << 20, 1L << 10 };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (s.EndsWith(suffixes[i], StringComparison.Ordinal))
                {
                    mult = mults[i];
                    s = s.Substring(0, s.Length - suffixes[i].Length);
                    break;
                }
            }
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) &&
                !double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out v)) return false;
            if (v < 0) return false;
            bytes = (long)(v * mult);
            return true;
        }
    }
}
