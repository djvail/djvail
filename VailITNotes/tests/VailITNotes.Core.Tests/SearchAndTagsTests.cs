using VailITNotes.Core.Data;
using VailITNotes.Core.Search;

namespace VailITNotes.Core.Tests;

public sealed class SearchAndTagsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vailitnotes-search-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static SearchDocument Doc(string title, string body, string[]? tags = null, bool pinned = false,
        bool archived = false, DateTime? modified = null, bool synced = false, bool conflict = false) =>
        new(Guid.NewGuid(), null, title, body, new NoteProps(tags ?? [], pinned, archived),
            DateTime.UtcNow.AddDays(-400), (modified ?? DateTime.UtcNow).ToUniversalTime(), synced, conflict);

    private static bool M(string query, SearchDocument d, QueryOptions? o = null) => NoteQuery.Parse(query, o).Matches(d);

    // ---------------------------------------------------------------- query language

    [Fact]
    public void Words_are_and_by_default_and_support_or_not_and_brackets()
    {
        var d = Doc("Budget", "Q3 numbers are final\nnot a draft");
        Assert.True(M("budget numbers", d));
        Assert.False(M("budget invoice", d));
        Assert.True(M("budget AND (q4 OR q3)", d));
        Assert.False(M("budget -draft", d));
        Assert.True(M("budget NOT invoice", d));
        Assert.True(M("invoice OR final", d));
        Assert.True(M("(invoice | final) && budget", d));
        Assert.True(M("", d));
        Assert.True(M("and", Doc("x", "this and that"))); // lower-case "and" is just a word
    }

    [Fact]
    public void Phrases_regex_wildcards_and_case()
    {
        var d = Doc("Invoices", "Paid INV-2024 today.\nNext   week\nTesting text");
        Assert.True(M("\"next week\"", d));            // any spacing inside a phrase
        Assert.False(M("\"week next\"", d));
        Assert.True(M("/inv-\\d{4}/", d));
        Assert.False(M("/inv-\\d{4}/c", d));            // c = match case
        Assert.True(M("/^Next/", d));                   // ^ and $ work per line
        Assert.True(M("te?t", d));
        Assert.True(M("inv*24", d));
        Assert.False(M("paid", d, new QueryOptions(MatchCase: true)));
        Assert.True(M("Paid", d, new QueryOptions(MatchCase: true)));
        Assert.False(M("test", d, new QueryOptions(WholeWords: true)));
        Assert.True(M("testing", d, new QueryOptions(WholeWords: true)));
    }

    [Fact]
    public void Fields_tags_flags_and_dates()
    {
        var d = Doc("Plan", "todo: call bank", ["work/clients/acme", "Ideas"], pinned: true,
            modified: DateTime.Now.AddDays(-3), synced: true);
        Assert.True(M("title:plan", d));
        Assert.False(M("title:bank", d));
        Assert.True(M("body:/todo.*bank/", d));
        Assert.True(M("tag:work", d));                  // nested tags count for their parent
        Assert.True(M("tag:work/clients", d));
        Assert.False(M("tag:clients", d));
        Assert.True(M("tag:*acme", d));
        Assert.True(M("tag:ideas", d));
        Assert.False(M("tag:none", d));
        Assert.True(M("tag:none", Doc("x", "y")));
        Assert.True(M("is:pinned is:synced is:tagged", d));
        Assert.False(M("is:archived", d));
        Assert.True(M("pinned:yes archived:no conflict:no", d));
        Assert.True(M("is:untitled", Doc("", "first line")));
        Assert.True(M("modified:week", d));
        Assert.True(M("modified:7d", d));
        Assert.False(M("modified:today", d));
        Assert.True(M($"modified:>={DateTime.Today.AddDays(-5):yyyy-MM-dd}", d));
        Assert.False(M($"modified:>{DateTime.Today:yyyy-MM-dd}", d));
        Assert.True(M($"created:<{DateTime.Today.AddDays(-300):yyyy-MM-dd}", d));
        Assert.True(M($"modified:{DateTime.Today.AddDays(-10):yyyy-MM-dd}..{DateTime.Today:yyyy-MM-dd}", d));
        Assert.True(M("work", d));                      // a plain word also finds tags
        Assert.True(M("http://example.com", Doc("x", "see http://example.com")));
    }

    [Fact]
    public void Near_finds_words_close_together()
    {
        var d = Doc("x", "The invoice was finally paid last week. Unrelated words here then invoice.");
        Assert.True(M("near(invoice, paid, 3)", d));
        Assert.False(M("near(invoice, paid, 1)", d));
        Assert.True(M("near(invoice, paid)", d));
        Assert.True(M("near(/inv\\w+/, \"paid\", 3)", d));
    }

    [Theory]
    [InlineData("(budget")]
    [InlineData("budget)")]
    [InlineData("\"open phrase")]
    [InlineData("/open regex")]
    [InlineData("/[a-/")]
    [InlineData("budget AND")]
    [InlineData("modified:soon")]
    [InlineData("is:purple")]
    [InlineData("title:")]
    [InlineData("near(a)")]
    public void Mistakes_give_a_readable_error(string query)
    {
        var ex = Assert.Throws<QueryParseException>(() => NoteQuery.Parse(query));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public void Results_list_matching_lines_with_highlights()
    {
        var d = Doc("Notes", "alpha\nbeta gamma beta\n\ndelta beta");
        var hits = new List<Hit>();
        Assert.True(NoteQuery.Parse("beta").Matches(d, hits));
        SearchResult r = NoteSearcher.BuildResult(d, hits);
        Assert.Equal(2, r.Lines.Count);
        Assert.Equal(2, r.Lines[0].Line);
        Assert.Equal("beta gamma beta", r.Lines[0].Text);
        Assert.Equal([(0, 4), (11, 4)], r.Lines[0].Spans);
        Assert.Equal(6, r.Lines[0].Index);
        Assert.Equal(4, r.Lines[1].Line);
        Assert.Equal(3, r.MatchCount);
    }

    // ---------------------------------------------------------------- tags and titles

    [Fact]
    public void Tags_are_cleaned_and_merge_without_conflicts()
    {
        Assert.Equal(["home/garden", "Work"], NoteProps.ParseTagList(" Work, work ; #home / garden ,, "));
        var b = new NoteProps(["a", "b"], false, false);
        var local = new NoteProps(["a", "b", "c"], true, false);   // added c, pinned
        var remote = new NoteProps(["b", "d"], false, true);       // removed a, added d, archived
        NoteProps m = NoteProps.Merge(b, local, remote);
        Assert.Equal(["b", "c", "d"], m.Tags);
        Assert.True(m.Pinned);
        Assert.True(m.Archived);
    }

    [Fact]
    public void Untitled_notes_are_named_by_their_first_line()
    {
        Assert.Equal("Shopping list", NoteTitles.Display("", "\n\n  Shopping list  \nmilk"));
        Assert.Equal("Shopping list", NoteTitles.Display("  ", "2026-12-19 10:30\n\n# Shopping list"));
        Assert.Equal("2026-12-19 10:30", NoteTitles.FromBody("2026-12-19 10:30\n\n"));
        Assert.Equal(NoteTitles.Untitled, NoteTitles.FromBody("   \n "));
        Assert.Equal("Given", NoteTitles.Display("Given", "other"));
        Assert.EndsWith("…", NoteTitles.FromBody(new string('x', 200)));
    }

    [Fact]
    public void Vault_stores_tags_encrypted_and_searches_them()
    {
        string path = Path.Combine(_dir, "t.vault");
        Directory.CreateDirectory(_dir);
        using var v = new NoteVault(path);
        v.Initialize("password one");
        Note a = v.CreateNote("", "SecretTitleLine\nbody", props: new NoteProps(["work/acme", "TopSecretTag"], true, false));
        Note b = v.CreateNote("Other", "text", props: new NoteProps(["work"], false, true));
        v.AddVersion(b.Id, "Other", "old deleted phrase", 10);

        Assert.Equal("SecretTitleLine", v.ListNotes().Single(n => n.Id == a.Id).DisplayTitle);
        Assert.True(v.GetNote(a.Id)!.Props.Pinned);
        Assert.Equal([new TagCount("TopSecretTag", 1), new TagCount("work", 1), new TagCount("work/acme", 1)], v.ListTags());

        // Renaming a parent renames its children; it marks the notes for sync.
        Assert.Equal(2, v.RenameTag("work", "job").Count);
        Assert.Equal(["job/acme", "TopSecretTag"], v.GetProps(a.Id).Tags);
        v.SetTagColor("job", unchecked((int)0xFF3366CC));
        Assert.Equal(unchecked((int)0xFF3366CC), NoteVault.ColorFor(v.GetProps(a.Id), v.GetTagColors()));

        v.SetSavedSearches([new SavedSearch("Work", "tag:job")]);
        Assert.Equal("tag:job", Assert.Single(v.GetSavedSearches()).Query);

        var q = NoteQuery.Parse("\"deleted phrase\"");
        Assert.Empty(NoteSearcher.Run(v, new SearchRequest(q)));
        SearchResult old = Assert.Single(NoteSearcher.Run(v, new SearchRequest(q, IncludeHistory: true)));
        Assert.True(old.IsVersion);
        Assert.Single(NoteSearcher.Run(v, new SearchRequest(NoteQuery.Parse("tag:job"), IncludeArchived: false)));

        v.Dispose();
        string raw = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path));
        Assert.DoesNotContain("TopSecretTag", raw);
        Assert.DoesNotContain("SecretTitleLine", raw);
    }
}
