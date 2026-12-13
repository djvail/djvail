using VailITNotes.Core.Sync;

namespace VailITNotes.Core.Tests;

public class TextMergeTests
{
    private const string Base = "one\ntwo\nthree\nfour\nfive";

    [Fact]
    public void Edits_to_different_lines_merge_automatically()
    {
        MergeResult r = TextMerge.Merge(Base, "ONE\ntwo\nthree\nfour\nfive", "one\ntwo\nthree\nfour\nFIVE");
        Assert.False(r.HasConflicts);
        Assert.Equal("ONE\ntwo\nthree\nfour\nFIVE", r.ToText());
    }

    [Fact]
    public void Adjacent_line_edits_merge_automatically()
    {
        MergeResult r = TextMerge.Merge(Base, "one\nTWO\nthree\nfour\nfive", "one\ntwo\nTHREE\nfour\nfive");
        Assert.False(r.HasConflicts);
        Assert.Equal("one\nTWO\nTHREE\nfour\nfive", r.ToText());
    }

    [Fact]
    public void Insertions_and_deletions_in_different_places_merge()
    {
        MergeResult r = TextMerge.Merge(Base, "zero\none\ntwo\nthree\nfour\nfive", "one\ntwo\nfour\nfive\nsix");
        Assert.False(r.HasConflicts);
        Assert.Equal("zero\none\ntwo\nfour\nfive\nsix", r.ToText());
    }

    [Fact]
    public void Same_change_on_both_sides_is_not_a_conflict()
    {
        MergeResult r = TextMerge.Merge(Base, "one\n2\nthree\nfour\nfive", "one\n2\nthree\nfour\nfive");
        Assert.False(r.HasConflicts);
        Assert.Equal("one\n2\nthree\nfour\nfive", r.ToText());
    }

    [Fact]
    public void Different_changes_to_the_same_line_conflict_and_keep_both()
    {
        MergeResult r = TextMerge.Merge(Base, "one\nmine\nthree\nfour\nfive", "one\ntheirs\nthree\nfour\nfive");
        Assert.True(r.HasConflicts);
        Assert.Equal(1, r.ConflictCount);
        ConflictChunk c = r.Chunks.OfType<ConflictChunk>().Single();
        Assert.Equal(["two"], c.Base);
        Assert.Equal(["mine"], c.Local);
        Assert.Equal(["theirs"], c.Remote);
        // Recommendation: keep both, this PC's first.
        Assert.Equal("one\nmine\ntheirs\nthree\nfour\nfive", r.ToText());
        Assert.Equal("one\ntheirs\nthree\nfour\nfive", r.ToText(x => x.Remote));
    }

    [Fact]
    public void Recommendation_prefers_the_side_that_contains_the_other()
    {
        MergeResult r = TextMerge.Merge(Base, "one\ntwo and more\nthree\nfour\nfive", "one\ntwo and more, and even more\nthree\nfour\nfive");
        Assert.Equal("one\ntwo and more, and even more\nthree\nfour\nfive", r.ToText());
    }

    [Fact]
    public void Both_inserting_at_the_same_place_conflicts()
    {
        MergeResult r = TextMerge.Merge("a\nb", "a\nX\nb", "a\nY\nb");
        Assert.True(r.HasConflicts);
        Assert.Equal("a\nX\nY\nb", r.ToText());
    }

    [Fact]
    public void Conflict_ranges_point_at_the_resolved_text()
    {
        MergeResult r = TextMerge.Merge(Base, "one\nmine\nthree\nfour\nfive", "one\ntheirs\nthree\nfour\nfive");
        string text = r.Build(c => c.Recommended, out IReadOnlyList<TextRange> ranges);
        TextRange range = Assert.Single(ranges);
        Assert.Equal("mine\ntheirs", text.Substring(range.Start, range.Length));
    }

    [Fact]
    public void Empty_base_with_two_new_texts()
    {
        MergeResult r = TextMerge.Merge("", "local", "remote");
        Assert.True(r.HasConflicts);
        Assert.Equal("local\nremote", r.ToText());
    }

    [Fact]
    public void Large_texts_merge_quickly()
    {
        string[] lines = Enumerable.Range(0, 20_000).Select(i => $"line {i}").ToArray();
        string b = string.Join("\n", lines);
        string[] a = (string[])lines.Clone();
        a[10] = "changed here";
        string[] c = (string[])lines.Clone();
        c[19_000] = "changed there";
        MergeResult r = TextMerge.Merge(b, string.Join("\n", a), string.Join("\n", c));
        Assert.False(r.HasConflicts);
        string merged = r.ToText();
        Assert.Contains("changed here", merged);
        Assert.Contains("changed there", merged);

        // Completely different texts fall back to one big conflict instead of using lots of memory.
        string x = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"x{i}"));
        string y = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"y{i}"));
        Assert.Equal(1, TextMerge.Merge(b, x, y).ConflictCount);
    }

    [Fact]
    public void Title_merge()
    {
        Assert.Equal("New", TextMerge.MergeTitle("Old", "Old", "New", out bool c1));
        Assert.False(c1);
        Assert.Equal("Mine", TextMerge.MergeTitle("Old", "Mine", "Theirs", out bool c2));
        Assert.True(c2);
    }
}
