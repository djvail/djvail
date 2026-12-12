using System.Globalization;

namespace VailITTopUsage.Reporting;

/// <summary>Number formatting shared by the GUI and every report format.</summary>
public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(double b)
    {
        if (double.IsNaN(b)) return "–";
        int i = 0;
        while (Math.Abs(b) >= 1024 && i < Units.Length - 1) { b /= 1024; i++; }
        return i == 0 ? $"{b:N0} {Units[i]}" : $"{b:N1} {Units[i]}";
    }

    public static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";

    public static string Percent(double p) => double.IsNaN(p) ? "–" : p < 10 ? $"{p:N1} %" : $"{p:N0} %";

    public static string Duration(double minutes)
    {
        if (minutes < 60) return $"{minutes:N0} min";
        if (minutes < 48 * 60) return $"{minutes / 60:N1} h";
        return $"{minutes / 1440:N1} days";
    }

    /// <summary>The axis/label format for times given how long a bucket is.</summary>
    public static string TimeLabel(DateTime t, TimeSpan bucket, TimeSpan range) =>
        range.TotalHours <= 26 && bucket.TotalHours < 24 ? t.ToString("HH:mm", CultureInfo.CurrentCulture)
        : bucket.TotalHours < 24 ? t.ToString("MMM d HH:mm", CultureInfo.CurrentCulture)
        : t.ToString("MMM d", CultureInfo.CurrentCulture);

    public static string Range(DateTime from, DateTime to)
    {
        var end = to.AddSeconds(-1);
        return from.Date == end.Date
            ? $"{from:dddd d MMMM yyyy}, {from:HH:mm} – {to:HH:mm}"
            : $"{from:d MMM yyyy HH:mm} – {to:d MMM yyyy HH:mm}";
    }
}
