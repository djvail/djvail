using System.Text.RegularExpressions;

namespace VailITNotes.Core;

public sealed record SearchOptions(bool MatchCase = false, bool WholeWord = false, bool UseRegex = false, bool WrapAround = true);

public readonly record struct TextMatch(int Index, int Length);

/// <summary>Find and replace logic for the editor (kept free of UI code so it can be tested).</summary>
public static class TextSearch
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <exception cref="ArgumentException">The regular expression is not valid.</exception>
    public static Regex BuildRegex(string pattern, SearchOptions options, bool rightToLeft = false)
    {
        string p = options.UseRegex ? pattern : Regex.Escape(pattern);
        if (options.WholeWord)
            p = $@"(?<!\w)(?:{p})(?!\w)";
        var ro = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!options.MatchCase)
            ro |= RegexOptions.IgnoreCase;
        if (rightToLeft)
            ro |= RegexOptions.RightToLeft;
        return new Regex(p, ro, Timeout);
    }

    /// <summary>
    /// Finds the next match after <paramref name="start"/> (or the previous one before it when
    /// <paramref name="backward"/> is true). Empty matches are skipped.
    /// </summary>
    public static TextMatch? Find(string text, string pattern, int start, SearchOptions options, bool backward = false)
    {
        if (pattern.Length == 0)
            return null;
        start = Math.Clamp(start, 0, text.Length);
        Regex rx = BuildRegex(pattern, options, backward);

        TextMatch? first = backward ? LastBefore(rx, text, start) : FirstFrom(rx, text, start);
        if (first is null && options.WrapAround)
            first = backward ? LastBefore(rx, text, text.Length) : FirstFrom(rx, text, 0);
        return first;
    }

    private static TextMatch? FirstFrom(Regex rx, string text, int start)
    {
        for (Match m = rx.Match(text, start); m.Success; m = m.NextMatch())
            if (m.Length > 0)
                return new TextMatch(m.Index, m.Length);
        return null;
    }

    private static TextMatch? LastBefore(Regex rx, string text, int end)
    {
        // Right-to-left regex: Match(text, 0, end) scans text[0..end) from the end.
        for (Match m = rx.Match(text, 0, end); m.Success; m = m.NextMatch())
            if (m.Length > 0)
                return new TextMatch(m.Index, m.Length);
        return null;
    }

    /// <summary>
    /// If <paramref name="selected"/> is exactly one match, returns the text to put in its place
    /// (with $1 etc. expanded in regex mode); otherwise null.
    /// </summary>
    public static string? ReplacementFor(string selected, string pattern, string replacement, SearchOptions options)
    {
        if (pattern.Length == 0 || selected.Length == 0)
            return null;
        Regex rx = BuildRegex(pattern, options);
        Match m = rx.Match(selected);
        if (!m.Success || m.Index != 0 || m.Length != selected.Length)
            return null;
        return options.UseRegex ? m.Result(replacement) : replacement;
    }

    public static string ReplaceAll(string text, string pattern, string replacement, SearchOptions options, out int count)
    {
        count = 0;
        if (pattern.Length == 0)
            return text;
        Regex rx = BuildRegex(pattern, options);
        int n = 0;
        string result = rx.Replace(text, m =>
        {
            if (m.Length == 0)
                return m.Value;
            n++;
            return options.UseRegex ? m.Result(replacement) : replacement;
        });
        count = n;
        return result;
    }

    /// <summary>1-based line and column of a character index (lines end with '\n').</summary>
    public static (int Line, int Column) LineAndColumn(string text, int index)
    {
        index = Math.Clamp(index, 0, text.Length);
        int line = 1;
        int lineStart = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return (line, index - lineStart + 1);
    }

    /// <summary>Character index of the start of a 1-based line (clamped to the last line).</summary>
    public static int IndexOfLine(string text, int line)
    {
        int index = 0;
        for (int l = 1; l < line; l++)
        {
            int nl = text.IndexOf('\n', index);
            if (nl < 0)
                break;
            index = nl + 1;
        }
        return index;
    }

    public static int CountLines(string text) => text.AsSpan().Count('\n') + 1;
}
