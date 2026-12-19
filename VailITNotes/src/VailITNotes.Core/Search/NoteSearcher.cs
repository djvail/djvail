using VailITNotes.Core.Data;

namespace VailITNotes.Core.Search;

/// <summary>A line of a note that matched, with where the matches are within <see cref="Text"/>.</summary>
/// <param name="Line">1-based line number.</param>
/// <param name="Index">Where <see cref="Text"/> starts in the note (to select the match in the editor).</param>
public sealed record LineMatch(int Line, int Index, string Text, IReadOnlyList<(int Start, int Length)> Spans);

/// <summary>A note (or one of its history versions) that matched.</summary>
public sealed record SearchResult(SearchDocument Document, bool TitleMatched, IReadOnlyList<LineMatch> Lines, int MatchCount)
{
    public Guid NoteId => Document.NoteId;
    public bool IsVersion => Document.VersionId is not null;
}

public sealed record SearchRequest(
    NoteQuery Query,
    bool IncludeHistory = false,
    bool IncludeArchived = true,
    int MaxLinesPerNote = 100,
    int MaxResults = 2000);

/// <summary>Runs an advanced search over the vault.</summary>
public static class NoteSearcher
{
    /// <summary>Longest piece of a line shown in the results.</summary>
    public const int MaxLineText = 240;

    public static IReadOnlyList<SearchResult> Run(NoteVault vault, SearchRequest request, CancellationToken ct = default)
    {
        var results = new List<SearchResult>();
        var hits = new List<Hit>();
        foreach (SearchDocument doc in vault.EnumerateForSearch(request.IncludeHistory))
        {
            ct.ThrowIfCancellationRequested();
            if (!request.IncludeArchived && doc.Props.Archived)
                continue;
            hits.Clear();
            if (!request.Query.Matches(doc, hits))
                continue;
            results.Add(BuildResult(doc, hits, request.MaxLinesPerNote));
            if (results.Count >= request.MaxResults)
                break;
        }
        return results;
    }

    /// <summary>Turns match positions into the matching lines of the note.</summary>
    public static SearchResult BuildResult(SearchDocument doc, IReadOnlyList<Hit> hits, int maxLines = 100)
    {
        bool titleMatched = hits.Any(h => h.Field == HitField.Title);
        var bodyHits = hits.Where(h => h.Field == HitField.Body).OrderBy(h => h.Start).ToList();
        var lines = new List<LineMatch>();
        string body = doc.Body;
        int i = 0;
        int lineNumber = 1;
        int lineStart = 0;
        int scanned = 0; // characters already counted for line numbers
        while (i < bodyHits.Count && lines.Count < maxLines)
        {
            Hit first = bodyHits[i];
            // Advance to the line that holds this hit.
            while (true)
            {
                int nl = body.IndexOf('\n', scanned);
                if (nl < 0 || nl >= first.Start)
                    break;
                lineNumber++;
                lineStart = nl + 1;
                scanned = nl + 1;
            }
            int lineEnd = body.IndexOf('\n', lineStart);
            if (lineEnd < 0)
                lineEnd = body.Length;

            var spans = new List<(int, int)>();
            while (i < bodyHits.Count && bodyHits[i].Start < Math.Max(lineEnd, lineStart + 1))
            {
                Hit h = bodyHits[i++];
                spans.Add((h.Start, Math.Min(h.Length, Math.Max(0, lineEnd - h.Start))));
            }
            if (spans.Count == 0)
            {
                spans.Add((first.Start, 0)); // a match on the line break itself
                i++;
            }

            // Show the part of a long line around the first match.
            int from = lineStart;
            int to = lineEnd;
            if (to - from > MaxLineText)
            {
                from = Math.Max(lineStart, spans[0].Item1 - 60);
                to = Math.Min(lineEnd, from + MaxLineText);
            }
            string raw = body[from..to].TrimEnd('\r');
            int trimmedStart = raw.Length - raw.TrimStart().Length;
            string text = raw.Trim();
            var local = spans
                .Select(s => (Start: s.Item1 - from - trimmedStart, Length: s.Item2))
                .Where(s => s.Start >= 0 && s.Start < text.Length)
                .Select(s => (s.Start, Math.Min(s.Length, text.Length - s.Start)))
                .ToList();
            lines.Add(new LineMatch(lineNumber, from + trimmedStart, text, local));

            // Skip the rest of this line.
            if (lineEnd < body.Length)
            {
                lineNumber++;
                lineStart = lineEnd + 1;
                scanned = lineEnd + 1;
            }
            else
            {
                break;
            }
        }
        return new SearchResult(doc, titleMatched, lines, hits.Count);
    }
}
