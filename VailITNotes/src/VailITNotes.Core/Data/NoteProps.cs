using System.Globalization;
using System.Text.Json.Serialization;

namespace VailITNotes.Core.Data;

/// <summary>
/// A note's tags and flags. Stored encrypted with the note, and synced with it.
/// Tags can be nested with "/", for example "work/clients/acme".
/// </summary>
public sealed class NoteProps : IEquatable<NoteProps>
{
    public const int MaxTagLength = 60;
    public static readonly NoteProps Empty = new([], false, false);

    [JsonConstructor]
    public NoteProps(IReadOnlyList<string> tags, bool pinned, bool archived)
    {
        Tags = NormalizeTags(tags ?? []);
        Pinned = pinned;
        Archived = archived;
    }

    /// <summary>Sorted, without duplicates (ignoring case).</summary>
    public IReadOnlyList<string> Tags { get; }
    /// <summary>Shown at the top of lists.</summary>
    public bool Pinned { get; }
    /// <summary>Hidden from normal lists, still found by searches.</summary>
    public bool Archived { get; }

    public NoteProps WithTags(IEnumerable<string> tags) => new(tags.ToList(), Pinned, Archived);
    public NoteProps WithPinned(bool pinned) => new(Tags, pinned, Archived);
    public NoteProps WithArchived(bool archived) => new(Tags, Pinned, archived);

    /// <summary>True if the note has <paramref name="tag"/> or a tag inside it ("work" matches "work/acme").</summary>
    public bool HasTag(string tag) => Tags.Any(t => TagIsWithin(t, tag));

    public static bool TagIsWithin(string tag, string parent) =>
        tag.Equals(parent, StringComparison.OrdinalIgnoreCase)
        || (tag.Length > parent.Length && tag[parent.Length] == '/' && tag.StartsWith(parent, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cleans a tag name: trims each "/" part and drops empty parts. Returns "" if nothing is left.</summary>
    public static string NormalizeTag(string tag)
    {
        string[] parts = tag.Replace(',', ' ').Replace('\\', '/').Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string result = string.Join('/', parts.Select(p => string.Join(' ', p.Split(' ', StringSplitOptions.RemoveEmptyEntries))));
        if (result.StartsWith('#'))
            result = result.TrimStart('#');
        return result.Length > MaxTagLength ? result[..MaxTagLength].TrimEnd('/', ' ') : result;
    }

    public static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (string raw in tags)
        {
            string t = NormalizeTag(raw ?? "");
            if (t.Length > 0 && seen.Add(t))
                list.Add(t);
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>Splits text typed by the user ("work, ideas  home/garden") into tags. Commas or semicolons separate tags.</summary>
    public static IReadOnlyList<string> ParseTagList(string text) =>
        NormalizeTags(text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries));

    public static string FormatTagList(IEnumerable<string> tags) => string.Join(", ", tags);

    /// <summary>
    /// Three-way merge for sync: each tag and flag takes the value of whichever side changed it.
    /// Never conflicts (a tag added on one PC and another tag added on another PC are both kept).
    /// </summary>
    public static NoteProps Merge(NoteProps? baseProps, NoteProps local, NoteProps remote)
    {
        baseProps ??= local;
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        all.UnionWith(baseProps.Tags);
        all.UnionWith(local.Tags);
        all.UnionWith(remote.Tags);
        var tags = new List<string>();
        foreach (string t in all)
        {
            bool b = Contains(baseProps, t), l = Contains(local, t), r = Contains(remote, t);
            if (Pick(b, l, r))
                tags.Add(local.Tags.FirstOrDefault(x => x.Equals(t, StringComparison.OrdinalIgnoreCase))
                         ?? remote.Tags.FirstOrDefault(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)) ?? t);
        }
        return new NoteProps(tags,
            Pick(baseProps.Pinned, local.Pinned, remote.Pinned),
            Pick(baseProps.Archived, local.Archived, remote.Archived));

        static bool Contains(NoteProps p, string t) => p.Tags.Contains(t, StringComparer.OrdinalIgnoreCase);
        static bool Pick(bool b, bool l, bool r) => l == r ? l : l != b ? l : r;
    }

    public bool Equals(NoteProps? other) =>
        other is not null && Pinned == other.Pinned && Archived == other.Archived
        && Tags.SequenceEqual(other.Tags, StringComparer.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as NoteProps);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Pinned);
        h.Add(Archived);
        foreach (string t in Tags)
            h.Add(t, StringComparer.OrdinalIgnoreCase);
        return h.ToHashCode();
    }
}

/// <summary>Names for notes without a title.</summary>
public static class NoteTitles
{
    public const string Untitled = "Untitled";
    public const int MaxLength = 60;

    /// <summary>The note's title, or (if it has none) its first line of text.</summary>
    public static string Display(string title, string body) =>
        string.IsNullOrWhiteSpace(title) ? FromBody(body) : title;

    /// <summary>
    /// The first non-empty line of the text, shortened. A first line that is only a date or time
    /// (the automatic time stamp) is skipped when there is more text after it.
    /// </summary>
    public static string FromBody(string body)
    {
        string? dateLine = null;
        int start = 0;
        int scanned = 0;
        while (start < body.Length && scanned < 50)
        {
            int end = body.IndexOf('\n', start);
            if (end < 0)
                end = body.Length;
            string line = body[start..end].Trim();
            start = end + 1;
            scanned++;
            if (line.Length == 0)
                continue;
            if (dateLine is null && LooksLikeDate(line))
            {
                dateLine = line;
                continue;
            }
            return Shorten(line);
        }
        return dateLine is null ? Untitled : Shorten(dateLine);
    }

    private static bool LooksLikeDate(string line) =>
        line.Length <= 40
        && (DateTime.TryParse(line, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out _)
            || DateTime.TryParse(line, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _));

    private static string Shorten(string line)
    {
        // Drop leading list or heading marks such as "# ", "- ", "* ".
        string s = line.TrimStart('#', '-', '*', '>', ' ', '\t');
        if (s.Length == 0)
            s = line;
        return s.Length <= MaxLength ? s : s[..(MaxLength - 1)].TrimEnd() + "…";
    }
}
