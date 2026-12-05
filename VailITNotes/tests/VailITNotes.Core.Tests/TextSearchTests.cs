namespace VailITNotes.Core.Tests;

public class TextSearchTests
{
    private const string Text = "cat Cat\ncatalog cat";

    [Fact]
    public void Finds_forward_with_wrap()
    {
        var o = new SearchOptions();
        Assert.Equal(new TextMatch(4, 3), TextSearch.Find(Text, "cat", 1, o));
        Assert.Equal(new TextMatch(0, 3), TextSearch.Find(Text, "cat", 17, o));
        Assert.Null(TextSearch.Find(Text, "cat", 17, o with { WrapAround = false }));
    }

    [Fact]
    public void Finds_backward()
    {
        var o = new SearchOptions(MatchCase: true);
        Assert.Equal(new TextMatch(8, 3), TextSearch.Find(Text, "cat", 16, o, backward: true));
        Assert.Equal(new TextMatch(16, 3), TextSearch.Find(Text, "cat", 0, o, backward: true));
    }

    [Fact]
    public void Whole_word_and_case()
    {
        var o = new SearchOptions(MatchCase: true, WholeWord: true);
        Assert.Equal(new TextMatch(16, 3), TextSearch.Find(Text, "cat", 1, o));
    }

    [Fact]
    public void Replace_all_plain_and_regex()
    {
        Assert.Equal("dog dog\ndogalog dog", TextSearch.ReplaceAll(Text, "cat", "dog", new SearchOptions(), out int n));
        Assert.Equal(4, n);
        Assert.Equal("a-1 b-2", TextSearch.ReplaceAll("1a 2b", @"(\d)(\w)", "$2-$1", new SearchOptions(UseRegex: true), out n));
        Assert.Equal(2, n);
        // "$1" is literal text when regex is off.
        Assert.Equal("$1", TextSearch.ReplaceAll("x", "x", "$1", new SearchOptions(), out _));
    }

    [Fact]
    public void Replacement_only_when_selection_is_a_match()
    {
        var o = new SearchOptions();
        Assert.Equal("dog", TextSearch.ReplacementFor("CAT", "cat", "dog", o));
        Assert.Null(TextSearch.ReplacementFor("cats", "cat", "dog", o));
    }

    [Fact]
    public void Line_and_column()
    {
        Assert.Equal((1, 1), TextSearch.LineAndColumn(Text, 0));
        Assert.Equal((2, 1), TextSearch.LineAndColumn(Text, 8));
        Assert.Equal((2, 5), TextSearch.LineAndColumn(Text, 12));
        Assert.Equal(8, TextSearch.IndexOfLine(Text, 2));
        Assert.Equal(8, TextSearch.IndexOfLine(Text, 99));
        Assert.Equal(2, TextSearch.CountLines(Text));
    }
}
