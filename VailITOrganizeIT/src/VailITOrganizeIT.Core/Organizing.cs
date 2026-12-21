using System.Globalization;

namespace VailITOrganizeIT.Core;

/// <summary>How the category folders are laid out.</summary>
public enum Grouping
{
    /// <summary>Images\photo.jpg</summary>
    Category,
    /// <summary>Images\2026\photo.jpg</summary>
    CategoryYear,
    /// <summary>Images\2026\12\photo.jpg</summary>
    CategoryYearMonth,
    /// <summary>JPG\photo.jpg</summary>
    Extension,
}

public sealed class OrganizeOptions
{
    public Grouping Grouping { get; init; } = Grouping.Category;

    /// <summary>Where the category folders go. Null: inside the folder being organized.</summary>
    public string? DestinationRoot { get; init; }
}

/// <summary>One line of the preview: a file and where it would go. The window lets the user untick it.</summary>
public sealed class PlannedMove
{
    public required FileItem File { get; init; }
    public required string Destination { get; set; }
    public required string Category { get; init; }
    public bool Selected { get; set; } = true;
    public bool Renamed => !string.Equals(File.Name, Path.GetFileName(Destination), StringComparison.OrdinalIgnoreCase);
}

public sealed class OrganizePlan
{
    public required string Root { get; init; }
    public required string DestinationRoot { get; init; }
    public List<PlannedMove> Moves { get; } = [];

    public IEnumerable<(string Category, int Count, long Bytes)> Summary() =>
        Moves.GroupBy(m => m.Category)
             .Select(g => (g.Key, g.Count(), g.Sum(m => m.File.Size)))
             .OrderByDescending(s => s.Item2);
}

/// <summary>Works out where each file should go. Changes nothing.</summary>
public static class OrganizePlanner
{
    public static OrganizePlan CreatePlan(ScanResult scan, CategoryCatalog catalog, OrganizeOptions? options = null)
    {
        options ??= new OrganizeOptions();
        var destinationRoot = Path.GetFullPath(options.DestinationRoot ?? scan.Root);
        var plan = new OrganizePlan { Root = scan.Root, DestinationRoot = destinationRoot };
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // destinations already used by this plan

        foreach (var file in scan.Files.OrderBy(f => f.Modified))   // the oldest copy keeps the plain name
        {
            var category = catalog.Classify(file.Name);
            var folder = Path.Combine(destinationRoot, RelativeFolder(file, category, options.Grouping));
            if (string.Equals(Path.GetFullPath(file.Directory), folder, StringComparison.OrdinalIgnoreCase))
                continue;   // already where it belongs

            var destination = UniquePath(Path.Combine(folder, file.Name), taken);
            taken.Add(destination);
            plan.Moves.Add(new PlannedMove
            {
                File = file,
                Destination = destination,
                Category = options.Grouping == Grouping.Extension ? ExtensionFolder(file.Name) : category,
            });
        }
        plan.Moves.Sort((a, b) => string.Compare(a.Destination, b.Destination, StringComparison.OrdinalIgnoreCase));
        return plan;
    }

    public static string RelativeFolder(FileItem file, string category, Grouping grouping) => grouping switch
    {
        Grouping.CategoryYear => Path.Combine(category, file.Modified.Year.ToString(CultureInfo.InvariantCulture)),
        Grouping.CategoryYearMonth => Path.Combine(category, file.Modified.Year.ToString(CultureInfo.InvariantCulture),
                                                   file.Modified.Month.ToString("00", CultureInfo.InvariantCulture)),
        Grouping.Extension => ExtensionFolder(file.Name),
        _ => category,
    };

    private static string ExtensionFolder(string fileName)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.');
        return ext.Length == 0 ? "No extension" : ext.ToUpperInvariant();
    }

    /// <summary>
    /// "report.pdf", or "report (2).pdf", "report (3).pdf"... when the name is already on disk or
    /// already used in this plan. Nothing is ever overwritten.
    /// </summary>
    public static string UniquePath(string path, ISet<string>? taken = null)
    {
        if (!IsTaken(path, taken))
            return path;
        var folder = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var n = 2; ; n++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!IsTaken(candidate, taken))
                return candidate;
        }
    }

    private static bool IsTaken(string path, ISet<string>? taken) =>
        (taken?.Contains(path) ?? false) || File.Exists(path) || Directory.Exists(path);
}

public sealed class MoveFailure
{
    public required string Source { get; init; }
    public required string Reason { get; init; }
}

public sealed class OrganizeResult
{
    public required OrganizeJournal Journal { get; init; }
    public List<MoveFailure> Failures { get; } = [];
    public int Moved => Journal.Entries.Count;
    public bool Cancelled { get; set; }
}

/// <summary>Carries out the ticked lines of a plan and records every move so it can be undone.</summary>
public static class OrganizeExecutor
{
    public static OrganizeResult Execute(OrganizePlan plan, HistoryStore? history, IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancel = default)
    {
        var moves = plan.Moves.Where(m => m.Selected).ToList();
        var journal = new OrganizeJournal { Root = plan.Root, When = DateTime.Now };
        var result = new OrganizeResult { Journal = journal };
        try
        {
            for (var i = 0; i < moves.Count; i++)
            {
                if (cancel.IsCancellationRequested)
                {
                    result.Cancelled = true;
                    break;
                }
                var move = moves[i];
                try
                {
                    var folder = Path.GetDirectoryName(move.Destination)!;
                    RecordCreatedFolders(folder, plan.DestinationRoot, journal);
                    Directory.CreateDirectory(folder);
                    // Check again: a file could have appeared since the preview.
                    var destination = OrganizePlanner.UniquePath(move.Destination);
                    File.Move(move.File.FullPath, destination, overwrite: false);
                    move.Destination = destination;
                    journal.Entries.Add(new JournalEntry { From = move.File.FullPath, To = destination });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    result.Failures.Add(new MoveFailure { Source = move.File.FullPath, Reason = FriendlyReason(ex) });
                }
                progress?.Report((i + 1, moves.Count));
            }
        }
        finally
        {
            if (journal.Entries.Count > 0)
                history?.Save(journal);
        }
        return result;
    }

    /// <summary>Undoes a run: moves every file back and removes the folders the run created, if empty.</summary>
    public static UndoResult Undo(OrganizeJournal journal, HistoryStore? history)
    {
        var result = new UndoResult();
        foreach (var entry in Enumerable.Reverse(journal.Entries))
        {
            try
            {
                if (!File.Exists(entry.To))
                {
                    result.Failures.Add(new MoveFailure { Source = entry.To, Reason = "The file is no longer there (moved, renamed or deleted since)." });
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(entry.From)!);
                var back = OrganizePlanner.UniquePath(entry.From);   // never overwrite a file that has taken its place
                File.Move(entry.To, back, overwrite: false);
                result.Restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Failures.Add(new MoveFailure { Source = entry.To, Reason = FriendlyReason(ex) });
            }
        }
        foreach (var folder in journal.CreatedFolders.OrderByDescending(f => f.Length))   // deepest first
        {
            try
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be removed is harmless.
            }
        }
        journal.UndoneAt = DateTime.Now;
        history?.Save(journal);
        return result;
    }

    private static void RecordCreatedFolders(string folder, string root, OrganizeJournal journal)
    {
        // Remember each folder level this run creates (e.g. Images, Images\2026), so undo can remove them.
        var missing = new List<string>();
        for (var f = folder; f is not null && f.Length > root.Length && !Directory.Exists(f); f = Path.GetDirectoryName(f))
            missing.Add(f);
        foreach (var f in missing)
        {
            if (!journal.CreatedFolders.Contains(f, StringComparer.OrdinalIgnoreCase))
                journal.CreatedFolders.Add(f);
        }
    }

    internal static string FriendlyReason(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "Access denied (read-only, or you do not have permission).",
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 => "The file is open in another program.",
        _ => ex.Message,
    };
}

public sealed class UndoResult
{
    public int Restored { get; set; }
    public List<MoveFailure> Failures { get; } = [];
}
