namespace VailITNotes.Core.Sync;

/// <summary>A run of lines in a merge result: either agreed text or a conflict to decide.</summary>
public abstract record MergeChunk;

/// <summary>Lines both sides agree on (or that only one side changed).</summary>
public sealed record StableChunk(IReadOnlyList<string> Lines) : MergeChunk;

/// <summary>Lines both sides changed differently, with the common original.</summary>
public sealed record ConflictChunk(IReadOnlyList<string> Base, IReadOnlyList<string> Local, IReadOnlyList<string> Remote) : MergeChunk
{
    /// <summary>
    /// The suggested resolution: if one side's text already contains the other's, take the
    /// longer one; otherwise keep both, this PC's lines first. Nothing is lost either way.
    /// </summary>
    public IReadOnlyList<string> Recommended
    {
        get
        {
            string l = string.Join("\n", Local);
            string r = string.Join("\n", Remote);
            if (l == r || r.Length == 0 || l.Contains(r, StringComparison.Ordinal))
                return Local;
            if (l.Length == 0 || r.Contains(l, StringComparison.Ordinal))
                return Remote;
            return [.. Local, .. Remote];
        }
    }
}

/// <summary>Where a conflict sits in a piece of merged text (character offsets).</summary>
public readonly record struct TextRange(int Start, int Length);

public sealed class MergeResult(IReadOnlyList<MergeChunk> chunks)
{
    public IReadOnlyList<MergeChunk> Chunks { get; } = chunks;

    public bool HasConflicts => Chunks.Any(c => c is ConflictChunk);

    public int ConflictCount => Chunks.Count(c => c is ConflictChunk);

    /// <summary>The merged text, resolving each conflict with <paramref name="resolve"/> (default: the recommendation).</summary>
    public string ToText(Func<ConflictChunk, IReadOnlyList<string>>? resolve = null) =>
        Build(resolve ?? (c => c.Recommended), out _);

    /// <summary>The merged text plus where each resolved conflict ended up, for highlighting.</summary>
    public string Build(Func<ConflictChunk, IReadOnlyList<string>> resolve, out IReadOnlyList<TextRange> conflictRanges)
    {
        var lines = new List<string>();
        var spans = new List<(int FirstLine, int Count)>();
        foreach (MergeChunk chunk in Chunks)
        {
            if (chunk is StableChunk s)
            {
                lines.AddRange(s.Lines);
            }
            else if (chunk is ConflictChunk c)
            {
                IReadOnlyList<string> chosen = resolve(c);
                spans.Add((lines.Count, chosen.Count));
                lines.AddRange(chosen);
            }
        }

        var lineStarts = new int[lines.Count + 1];
        for (int i = 0; i < lines.Count; i++)
            lineStarts[i + 1] = lineStarts[i] + lines[i].Length + 1;
        var ranges = new List<TextRange>();
        foreach ((int first, int count) in spans)
        {
            int start = lineStarts[first];
            int end = count == 0 ? start : lineStarts[first + count] - 1;
            ranges.Add(new TextRange(start, Math.Max(0, end - start)));
        }
        conflictRanges = ranges;
        return string.Join("\n", lines);
    }
}

/// <summary>
/// Line-based three-way merge, as used when the same note was edited on two PCs.
/// Changes to different lines are combined automatically; overlapping changes become
/// <see cref="ConflictChunk"/>s for the user to decide.
/// </summary>
public static class TextMerge
{
    /// <summary>Above this many differing lines the diff stops looking for a finer alignment.</summary>
    private const int MaxEditDistance = 1500;

    public static string[] SplitLines(string text) => text.Split('\n');

    public static MergeResult Merge(string baseText, string local, string remote) =>
        Merge(SplitLines(baseText), SplitLines(local), SplitLines(remote));

    public static MergeResult Merge(string[] o, string[] a, string[] b)
    {
        var hunks = new List<(Hunk H, int Side)>();
        hunks.AddRange(Diff(o, a).Select(h => (h, 0)));
        hunks.AddRange(Diff(o, b).Select(h => (h, 1)));
        // By position in the original; pure insertions before changes that start at the same line.
        hunks.Sort((x, y) =>
        {
            int c = x.H.BaseStart.CompareTo(y.H.BaseStart);
            if (c != 0)
                return c;
            c = (x.H.BaseEnd - x.H.BaseStart).CompareTo(y.H.BaseEnd - y.H.BaseStart);
            return c != 0 ? c : x.Side.CompareTo(y.Side);
        });

        var chunks = new List<MergeChunk>();
        var stable = new List<string>();
        int pos = 0;
        int i = 0;
        while (i < hunks.Count)
        {
            // Gather every hunk that overlaps this region of the original.
            int regionStart = hunks[i].H.BaseStart;
            int regionEnd = hunks[i].H.BaseEnd;
            var group = new List<(Hunk H, int Side)> { hunks[i] };
            i++;
            while (i < hunks.Count)
            {
                Hunk n = hunks[i].H;
                bool overlaps = n.BaseStart < regionEnd
                    || (n.BaseStart == regionEnd && n.BaseStart == n.BaseEnd && regionStart == regionEnd);
                if (!overlaps)
                    break;
                regionEnd = Math.Max(regionEnd, n.BaseEnd);
                group.Add(hunks[i]);
                i++;
            }

            for (int k = pos; k < regionStart; k++)
                stable.Add(o[k]);
            pos = regionEnd;

            List<(Hunk H, int Side)> fromA = group.Where(g => g.Side == 0).ToList();
            List<(Hunk H, int Side)> fromB = group.Where(g => g.Side == 1).ToList();
            string[] aLines = SideText(fromA, a, o, regionStart, regionEnd);
            string[] bLines = SideText(fromB, b, o, regionStart, regionEnd);

            if (fromB.Count == 0 || aLines.AsSpan().SequenceEqual(bLines))
            {
                stable.AddRange(aLines);
            }
            else if (fromA.Count == 0)
            {
                stable.AddRange(bLines);
            }
            else
            {
                if (stable.Count > 0)
                {
                    chunks.Add(new StableChunk(stable.ToArray()));
                    stable.Clear();
                }
                chunks.Add(new ConflictChunk(o[regionStart..regionEnd], aLines, bLines));
            }
        }
        for (int k = pos; k < o.Length; k++)
            stable.Add(o[k]);
        if (stable.Count > 0 || chunks.Count == 0)
            chunks.Add(new StableChunk(stable.ToArray()));
        return new MergeResult(chunks);
    }

    /// <summary>One side's lines for the region [start, end) of the original.</summary>
    private static string[] SideText(List<(Hunk H, int Side)> hunks, string[] side, string[] o, int start, int end)
    {
        if (hunks.Count == 0)
            return o[start..end];
        Hunk first = hunks[0].H;
        Hunk last = hunks[^1].H;
        // Outside its hunks a side matches the original line for line.
        int sideStart = first.OtherStart - (first.BaseStart - start);
        int sideEnd = last.OtherEnd + (end - last.BaseEnd);
        return side[sideStart..sideEnd];
    }

    /// <summary>A changed region: original lines [BaseStart, BaseEnd) became other lines [OtherStart, OtherEnd).</summary>
    public readonly record struct Hunk(int BaseStart, int BaseEnd, int OtherStart, int OtherEnd);

    /// <summary>Line differences between two texts (Myers' algorithm).</summary>
    public static List<Hunk> Diff(string[] x, string[] y)
    {
        // Trim the common start and end: usually leaves very little to compare.
        int prefix = 0;
        while (prefix < x.Length && prefix < y.Length && x[prefix] == y[prefix])
            prefix++;
        int suffix = 0;
        while (suffix < x.Length - prefix && suffix < y.Length - prefix
               && x[x.Length - 1 - suffix] == y[y.Length - 1 - suffix])
            suffix++;

        int n = x.Length - prefix - suffix;
        int m = y.Length - prefix - suffix;
        var hunks = new List<Hunk>();
        if (n == 0 && m == 0)
            return hunks;
        if (n == 0 || m == 0)
        {
            hunks.Add(new Hunk(prefix, prefix + n, prefix, prefix + m));
            return hunks;
        }

        List<(int X, int Y)>? matches = MyersMatches(x, prefix, n, y, prefix, m);
        if (matches is null)
        {
            // Too different to align finely: treat the middle as one replaced block.
            hunks.Add(new Hunk(prefix, prefix + n, prefix, prefix + m));
            return hunks;
        }

        int px = prefix;
        int py = prefix;
        foreach ((int mx, int my) in matches)
        {
            if (mx > px || my > py)
                hunks.Add(new Hunk(px, mx, py, my));
            px = mx + 1;
            py = my + 1;
        }
        if (px < prefix + n || py < prefix + m)
            hunks.Add(new Hunk(px, prefix + n, py, prefix + m));
        return hunks;
    }

    /// <summary>Matching line pairs (absolute indexes) in order, or null if the texts differ too much.</summary>
    private static List<(int X, int Y)>? MyersMatches(string[] x, int xo, int n, string[] y, int yo, int m)
    {
        int max = Math.Min(n + m, MaxEditDistance);
        int offset = max + 1;
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();

        for (int d = 0; d <= max; d++)
        {
            // Keep only the diagonals step d can read (k-1 .. k+1 for |k| <= d): memory grows with d², not d·(n+m).
            trace.Add(v[(offset - d - 1)..(offset + d + 2)]);
            for (int k = -d; k <= d; k += 2)
            {
                int xi = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                int yi = xi - k;
                while (xi < n && yi < m && x[xo + xi] == y[yo + yi])
                {
                    xi++;
                    yi++;
                }
                v[offset + k] = xi;
                if (xi >= n && yi >= m)
                    return Backtrack(trace, xo, n, yo, m, d);
            }
        }
        return null;
    }

    private static List<(int X, int Y)> Backtrack(List<int[]> trace, int xo, int n, int yo, int m, int dFound)
    {
        var matches = new List<(int X, int Y)>();
        int xi = n;
        int yi = m;
        for (int d = dFound; d > 0; d--)
        {
            int[] v = trace[d];
            int o = d + 1; // slice index of diagonal 0
            int k = xi - yi;
            int prevK = k == -d || (k != d && v[o + k - 1] < v[o + k + 1]) ? k + 1 : k - 1;
            int prevX = v[o + prevK];
            int prevY = prevX - prevK;
            while (xi > prevX && yi > prevY)
            {
                xi--;
                yi--;
                matches.Add((xo + xi, yo + yi));
            }
            xi = prevX;
            yi = prevY;
        }
        while (xi > 0 && yi > 0)
        {
            xi--;
            yi--;
            matches.Add((xo + xi, yo + yi));
        }
        matches.Reverse();
        return matches;
    }

    /// <summary>
    /// Merges a title: whichever side changed it wins; if both changed it differently,
    /// <paramref name="conflict"/> is true and this PC's title is suggested.
    /// </summary>
    public static string MergeTitle(string baseTitle, string local, string remote, out bool conflict)
    {
        conflict = false;
        if (local == remote || remote == baseTitle)
            return local;
        if (local == baseTitle)
            return remote;
        conflict = true;
        return local;
    }
}
