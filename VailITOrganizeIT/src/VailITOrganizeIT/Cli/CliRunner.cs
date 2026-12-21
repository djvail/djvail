using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Cli;

/// <summary>Runs the command-line commands and prints their results.</summary>
public static class CliRunner
{
    public static int Run(CliOptions options)
    {
        if (options.Error is not null)
        {
            Console.Error.WriteLine(options.Error);
            return 2;
        }
        if (options.Command == CliCommand.Help)
        {
            Console.WriteLine(CommandLine.HelpText);
            return 0;
        }

        var settings = AppSettings.Load();
        var catalog = settings.Catalog();
        ScanResult scan;
        try
        {
            scan = FolderScanner.Scan(options.Folder!, new ScanOptions
            {
                IncludeSubfolders = options.Recurse,
                ExcludedFolderNames = options.Command == CliCommand.Organize ? [.. catalog.FolderNames()] : [],
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        return options.Command switch
        {
            CliCommand.Organize => Organize(scan, catalog, options.Grouping ?? settings.Grouping, options.Apply),
            CliCommand.Duplicates => Duplicates(scan, settings.KeepRule),
            _ => Suggest(scan, catalog, settings),
        };
    }

    private static int Organize(ScanResult scan, CategoryCatalog catalog, Grouping grouping, bool apply)
    {
        var plan = OrganizePlanner.CreatePlan(scan, catalog, new OrganizeOptions { Grouping = grouping });
        if (plan.Moves.Count == 0)
        {
            Console.WriteLine($"{scan.Root}: nothing to organize.");
            return 0;
        }
        foreach (var (category, count, bytes) in plan.Summary())
            Console.WriteLine($"  {category,-16} {count,6} file(s)  {Format.Bytes(bytes),10}");
        Console.WriteLine();

        if (!apply)
        {
            foreach (var move in plan.Moves)
                Console.WriteLine($"  {move.File.Name}  ->  {Path.GetRelativePath(plan.Root, move.Destination)}");
            Console.WriteLine();
            Console.WriteLine($"Preview only: {plan.Moves.Count} file(s) would be moved. Add /apply to do it.");
            return 0;
        }

        var result = OrganizeExecutor.Execute(plan, new HistoryStore(HistoryStore.DefaultFolder));
        Console.WriteLine($"Moved {result.Moved} file(s). Undo it in the window: History tab.");
        foreach (var failure in result.Failures)
            Console.WriteLine($"  Not moved: {failure.Source}: {failure.Reason}");
        return result.Failures.Count == 0 ? 0 : 1;
    }

    private static int Duplicates(ScanResult scan, KeepRule rule)
    {
        var groups = DuplicateFinder.Find(scan.Files);
        if (groups.Count == 0)
        {
            Console.WriteLine($"{scan.Root}: no duplicate files.");
            return 0;
        }
        foreach (var group in groups)
        {
            var keep = DuplicateFinder.ChooseKeeper(group.Files, rule);
            Console.WriteLine($"{group.Files.Count} copies of {Format.Bytes(group.Size)}:");
            foreach (var file in group.Files)
                Console.WriteLine($"  {(file == keep ? "keep  " : "delete")}  {file.FullPath}");
        }
        Console.WriteLine();
        Console.WriteLine($"{groups.Count} set(s) of duplicates, {Format.Bytes(groups.Sum(g => g.ReclaimableBytes))} can be freed. " +
                          "Delete them in the window (Duplicates tab).");
        return 0;
    }

    private static int Suggest(ScanResult scan, CategoryCatalog catalog, AppSettings settings)
    {
        var suggestions = SuggestionEngine.Analyze(scan, catalog, new SuggestionOptions
        {
            OldInstallerDays = settings.OldInstallerDays,
            OldFileDays = settings.OldFileDays,
            LargeFileBytes = settings.LargeFileMegabytes * 1024 * 1024,
        });
        if (suggestions.Count == 0)
        {
            Console.WriteLine($"{scan.Root}: nothing to suggest. Tidy already!");
            return 0;
        }
        foreach (var s in suggestions)
        {
            Console.WriteLine($"{s.Title}{(s.Bytes > 0 ? $" ({Format.Bytes(s.Bytes)})" : "")}");
            Console.WriteLine($"  {s.Detail}");
            foreach (var path in s.Files.Select(f => f.FullPath).Concat(s.Folders))
                Console.WriteLine($"    {path}");
            Console.WriteLine();
        }
        return 0;
    }
}
