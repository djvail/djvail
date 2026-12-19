using System.Text;
using System.Text.RegularExpressions;

namespace VailITNetInfo.Reporting;

/// <summary>
/// Works out whether, and what, changed since the last saved report.
/// </summary>
/// <remarks>
/// Every report stores a fingerprint (a SHA-256 of its settings), so "did anything change?" is a
/// simple string compare that works for all three formats. To list *what* changed, the previous
/// text report is read back into "[Section] Name: value" lines and compared with the new ones.
/// </remarks>
public static partial class ChangeTracker
{
    // [GeneratedRegex] (.NET 7+) builds the regular expression at compile time.
    [GeneratedRegex(@"Fingerprint\W{0,40}?(?<hash>[0-9A-F]{64})", RegexOptions.IgnoreCase)]
    private static partial Regex FingerprintPattern();

    [GeneratedRegex(@"^  (?<name>\S.*?) \.{2,} : (?<value>.*)$")]
    private static partial Regex FieldPattern();

    /// <summary>The fingerprint stored in a saved report, or null if the file has none.</summary>
    public static string? ReadFingerprint(string path)
    {
        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[64 * 1024];
            var length = reader.ReadBlock(buffer, 0, buffer.Length);
            var match = FingerprintPattern().Match(new string(buffer, 0, length));
            return match.Success ? match.Groups["hash"].Value.ToUpperInvariant() : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Reads a text report back into setting lines (fields marked * are skipped).</summary>
    public static List<string> ReadSettingLines(string textReportPath)
    {
        var lines = new List<string>();
        string? section = null, field = null;
        foreach (var line in File.ReadLines(textReportPath))
        {
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                field = null;
            }
            else if (section is null)
            {
                continue;   // the header above the first section
            }
            else if (FieldPattern().Match(line) is { Success: true } m)
            {
                field = m.Groups["name"].Value;
                if (field.EndsWith('*'))
                    field = null;
                else
                    lines.Add(ReportDocument.SettingLine(section, field, m.Groups["value"].Value));
            }
            else if (field is not null && line.StartsWith("          ") && line.Trim().Length > 0)
            {
                lines.Add(ReportDocument.SettingLine(section, field, line.Trim()));   // another value
            }
        }
        return lines;
    }

    /// <summary>Lines only in <paramref name="before"/> (removed) and only in <paramref name="after"/> (added).</summary>
    public static (List<string> Removed, List<string> Added) Compare(IEnumerable<string> before, IEnumerable<string> after)
    {
        // Count each line, so a value that appears twice is still matched correctly.
        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var beforeList = before.ToList();
        foreach (var line in beforeList)
            remaining[line] = remaining.GetValueOrDefault(line) + 1;

        var added = new List<string>();
        foreach (var line in after)
        {
            if (remaining.TryGetValue(line, out var count) && count > 0)
                remaining[line] = count - 1;
            else
                added.Add(line);
        }

        var removed = new List<string>();
        foreach (var line in beforeList)
        {
            if (remaining.TryGetValue(line, out var count) && count > 0)
            {
                removed.Add(line);
                remaining[line] = count - 1;
            }
        }
        return (removed, added);
    }
}
