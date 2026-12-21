using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Tests;

/// <summary>A throw-away folder with helpers to create files in it.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "VailITOrganizeIT-" + Guid.NewGuid().ToString("N")[..8]);

    public TempFolder() => Directory.CreateDirectory(Path);

    public string File(string relative, string contents = "x", DateTime? modified = null)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, contents);
        if (modified is not null)
            System.IO.File.SetLastWriteTime(full, modified.Value);
        return full;
    }

    public string Bytes(string relative, byte[] contents)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, contents);
        return full;
    }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}

public class CategoryTests
{
    [Theory]
    [InlineData("photo.JPG", "Images")]
    [InlineData("report.pdf", "PDFs")]
    [InlineData("budget.xlsx", "Spreadsheets")]
    [InlineData("setup.msi", "Installers")]
    [InlineData("backup.tar.gz", "Archives")]
    [InlineData("song.flac", "Audio")]
    [InlineData("clip.mkv", "Video")]
    [InlineData("noextension", "Other")]
    [InlineData(".gitignore", "Other")]
    [InlineData("weird.xyz123", "Other")]
    public void Classifies_by_extension(string name, string expected) =>
        Assert.Equal(expected, CategoryCatalog.Default.Classify(name));

    [Fact]
    public void Longer_extension_wins()
    {
        var catalog = new CategoryCatalog([
            new Category { Name = "Compressed", Extensions = [".gz"] },
            new Category { Name = "Tarballs", Extensions = ["tar.gz"] },   // no dot: normalized
        ]);
        Assert.Equal("Tarballs", catalog.Classify("x.tar.gz"));
        Assert.Equal("Compressed", catalog.Classify("x.gz"));
    }
}

public class ScanAndOrganizeTests
{
    [Fact]
    public void Scan_skips_partial_downloads_and_leaves_subfolders_alone()
    {
        using var temp = new TempFolder();
        temp.File("a.jpg");
        temp.File("b.pdf");
        temp.File("movie.mp4.crdownload");
        temp.File("~$draft.docx");
        temp.File(System.IO.Path.Combine("Project", "inside.txt"));

        var scan = FolderScanner.Scan(temp.Path);

        Assert.Equal(["a.jpg", "b.pdf"], scan.Files.Select(f => f.Name).Order());
        Assert.Contains(scan.Skipped, s => s.FullPath.EndsWith(".crdownload"));
        Assert.Single(scan.PartialDownloads);
    }

    [Fact]
    public void Plan_sorts_into_category_folders_and_never_overwrites()
    {
        using var temp = new TempFolder();
        temp.File("a.jpg");
        temp.File("report.pdf", "new");
        temp.File(System.IO.Path.Combine("PDFs", "report.pdf"), "already filed");

        var scan = FolderScanner.Scan(temp.Path);
        var plan = OrganizePlanner.CreatePlan(scan, CategoryCatalog.Default);

        Assert.Equal(2, plan.Moves.Count);
        Assert.Equal(temp.Combine("Images", "a.jpg"), plan.Moves.Single(m => m.Category == "Images").Destination);
        Assert.Equal(temp.Combine("PDFs", "report (2).pdf"), plan.Moves.Single(m => m.Category == "PDFs").Destination);
    }

    [Fact]
    public void Plan_by_year_and_month()
    {
        using var temp = new TempFolder();
        temp.File("a.png", modified: new DateTime(2024, 3, 9));
        var scan = FolderScanner.Scan(temp.Path);

        var plan = OrganizePlanner.CreatePlan(scan, CategoryCatalog.Default, new OrganizeOptions { Grouping = Grouping.CategoryYearMonth });

        Assert.Equal(temp.Combine("Images", "2024", "03", "a.png"), plan.Moves[0].Destination);
    }

    [Fact]
    public void Same_name_from_two_subfolders_gets_two_names()
    {
        using var temp = new TempFolder();
        temp.File(System.IO.Path.Combine("x", "notes.txt"), "1");
        temp.File(System.IO.Path.Combine("y", "notes.txt"), "2");
        var scan = FolderScanner.Scan(temp.Path, new ScanOptions { IncludeSubfolders = true });

        var plan = OrganizePlanner.CreatePlan(scan, CategoryCatalog.Default);

        Assert.Equal(2, plan.Moves.Select(m => m.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Execute_moves_ticked_files_and_undo_puts_them_back()
    {
        using var temp = new TempFolder();
        var jpg = temp.File("a.jpg", "image");
        var pdf = temp.File("b.pdf", "doc");
        var zip = temp.File("c.zip", "zip");
        var history = new HistoryStore(temp.Combine(".history"));

        var plan = OrganizePlanner.CreatePlan(FolderScanner.Scan(temp.Path), CategoryCatalog.Default);
        plan.Moves.Single(m => m.Category == "Archives").Selected = false;   // the user unticks the zip
        var result = OrganizeExecutor.Execute(plan, history);

        Assert.Equal(2, result.Moved);
        Assert.Empty(result.Failures);
        Assert.True(File.Exists(temp.Combine("Images", "a.jpg")));
        Assert.True(File.Exists(temp.Combine("PDFs", "b.pdf")));
        Assert.True(File.Exists(zip));
        Assert.False(File.Exists(jpg));

        var journal = Assert.Single(history.Load());
        var undo = OrganizeExecutor.Undo(journal, history);

        Assert.Equal(2, undo.Restored);
        Assert.Equal("image", File.ReadAllText(jpg));
        Assert.Equal("doc", File.ReadAllText(pdf));
        Assert.False(Directory.Exists(temp.Combine("Images")));   // folders it created are removed again
        Assert.NotNull(history.Load()[0].UndoneAt);
    }

    [Fact]
    public void Execute_reports_a_vanished_file_and_carries_on()
    {
        using var temp = new TempFolder();
        var gone = temp.File("a.jpg");
        temp.File("b.jpg");
        var plan = OrganizePlanner.CreatePlan(FolderScanner.Scan(temp.Path), CategoryCatalog.Default);
        File.Delete(gone);

        var result = OrganizeExecutor.Execute(plan, history: null);

        Assert.Equal(1, result.Moved);
        Assert.Single(result.Failures);
    }

    [Fact]
    public void Drive_roots_and_profile_are_protected()
    {
        Assert.NotNull(SafetyGuard.WhyProtected(Path.GetPathRoot(Path.GetTempPath())!));
        Assert.NotNull(SafetyGuard.WhyProtected(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        using var temp = new TempFolder();
        Assert.Null(SafetyGuard.WhyProtected(temp.Path));
    }
}

public class DuplicateTests
{
    [Fact]
    public void Finds_identical_files_only()
    {
        using var temp = new TempFolder();
        temp.File("report.pdf", "same contents", new DateTime(2025, 1, 1));
        temp.File("report (1).pdf", "same contents", new DateTime(2025, 2, 1));
        temp.File("Copy of report.pdf", "same contents", new DateTime(2024, 1, 1));
        temp.File("other.pdf", "different!!!!");   // same size, different contents
        temp.File("empty1.txt", "");
        temp.File("empty2.txt", "");

        var groups = DuplicateFinder.Find(FolderScanner.Scan(temp.Path).Files);

        var group = Assert.Single(groups);
        Assert.Equal(3, group.Files.Count);
        group.Select(KeepRule.BestName);
        Assert.DoesNotContain(group.Delete, f => f.Name == "report.pdf");   // the plain name is kept, though not the oldest
        Assert.Equal(2, group.Delete.Count);

        group.Select(KeepRule.Oldest);
        Assert.DoesNotContain(group.Delete, f => f.Name == "Copy of report.pdf");
    }

    [Fact]
    public void Large_files_that_differ_after_the_first_64KB_are_not_duplicates()
    {
        using var temp = new TempFolder();
        var a = new byte[200_000];
        var b = new byte[200_000];
        b[150_000] = 1;
        temp.Bytes("a.bin", a);
        temp.Bytes("b.bin", b);
        temp.Bytes("c.bin", a);

        var group = Assert.Single(DuplicateFinder.Find(FolderScanner.Scan(temp.Path).Files));
        Assert.Equal(["a.bin", "c.bin"], group.Files.Select(f => f.Name).Order());
    }

    [Fact]
    public void Removal_refuses_a_group_with_every_copy_ticked()
    {
        using var temp = new TempFolder();
        temp.File("a.txt", "dup");
        temp.File("b.txt", "dup");
        var group = Assert.Single(DuplicateFinder.Find(FolderScanner.Scan(temp.Path).Files));
        foreach (var f in group.Files)
            group.Delete.Add(f);

        var result = FileRemoval.RemoveDuplicates([group], new PermanentRemover());

        Assert.Equal(0, result.Removed);
        Assert.Single(result.Failures);
        Assert.True(File.Exists(temp.Combine("a.txt")) && File.Exists(temp.Combine("b.txt")));
    }

    [Theory]
    [InlineData("report.pdf", 0)]
    [InlineData("report (1).pdf", 2)]
    [InlineData("report - Copy.pdf", 3)]
    [InlineData("Copy of report.pdf", 3)]
    [InlineData("report_copy.pdf", 3)]
    [InlineData("Track 01.mp3", 0)]
    public void Copy_names_are_recognized(string name, int penalty) =>
        Assert.Equal(penalty, DuplicateFinder.CopyPenalty(name));
}

public class SuggestionTests
{
    [Fact]
    public void Suggests_leftovers()
    {
        using var temp = new TempFolder();
        var now = DateTime.Now;
        temp.File("old.crdownload", modified: now.AddDays(-3));
        temp.File("new.crdownload");                                   // still downloading: left alone
        temp.File("tool.zip");
        temp.File(System.IO.Path.Combine("tool", "tool.exe"));          // tool.zip was extracted
        temp.File("setup.exe", modified: now.AddDays(-90));
        temp.File("fresh-setup.exe");
        temp.File("ancient.docx", modified: now.AddYears(-3));
        Directory.CreateDirectory(temp.Combine("Empty"));

        var scan = FolderScanner.Scan(temp.Path);
        var suggestions = SuggestionEngine.Analyze(scan, CategoryCatalog.Default).ToDictionary(s => s.Kind);

        Assert.Equal("old.crdownload", Assert.Single(suggestions[SuggestionKind.PartialDownloads].Files).Name);
        Assert.Equal("tool.zip", Assert.Single(suggestions[SuggestionKind.ExtractedArchives].Files).Name);
        Assert.Equal("setup.exe", Assert.Single(suggestions[SuggestionKind.OldInstallers].Files).Name);
        Assert.Equal("ancient.docx", Assert.Single(suggestions[SuggestionKind.OldFiles].Files).Name);
        Assert.Single(suggestions[SuggestionKind.EmptyFolders].Folders);
        Assert.False(suggestions.ContainsKey(SuggestionKind.LargeFiles));
    }

    [Fact]
    public void Settings_round_trip()
    {
        using var temp = new TempFolder();
        var path = temp.Combine("settings.json");
        var settings = new AppSettings { LastFolder = @"D:\Inbox", Grouping = Grouping.CategoryYear };
        settings.Categories.Add(new Category { Name = "CAD", Extensions = [".dwg"] });
        settings.Save(path);

        var loaded = AppSettings.Load(path);

        Assert.Equal(@"D:\Inbox", loaded.LastFolder);
        Assert.Equal(Grouping.CategoryYear, loaded.Grouping);
        Assert.Equal("CAD", loaded.Catalog().Classify("plan.dwg"));
        Assert.Contains("\"CategoryYear\"", File.ReadAllText(path));
    }
}
