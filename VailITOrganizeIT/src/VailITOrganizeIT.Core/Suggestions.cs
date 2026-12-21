namespace VailITOrganizeIT.Core;

public enum SuggestionKind
{
    PartialDownloads,
    ExtractedArchives,
    OldInstallers,
    LargeFiles,
    OldFiles,
    EmptyFolders,
}

/// <summary>A clean-up idea and the files it is about.</summary>
public sealed class Suggestion
{
    public required SuggestionKind Kind { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public List<FileItem> Files { get; init; } = [];
    public List<string> Folders { get; init; } = [];

    /// <summary>
    /// True when every file can be ticked for the Recycle Bin straight away (leftovers);
    /// false when each file should be looked at first (big or old files).
    /// </summary>
    public bool TickedByDefault { get; init; }

    public long Bytes => Files.Sum(f => f.Size);
    public int Count => Files.Count + Folders.Count;
}

public sealed class SuggestionOptions
{
    public int OldInstallerDays { get; init; } = 30;
    public int OldFileDays { get; init; } = 365;
    public long LargeFileBytes { get; init; } = 1024L * 1024 * 1024;
    /// <summary>A partial download untouched this long is abandoned rather than still running.</summary>
    public TimeSpan AbandonedDownloadAge { get; init; } = TimeSpan.FromDays(1);
    public DateTime Now { get; init; } = DateTime.Now;
}

/// <summary>Looks at a scan and suggests clean-ups. Changes nothing.</summary>
public static class SuggestionEngine
{
    private static readonly string[] ArchiveExtensions = [".zip", ".7z", ".rar", ".tar", ".tgz", ".gz"];

    public static List<Suggestion> Analyze(ScanResult scan, CategoryCatalog catalog, SuggestionOptions? options = null)
    {
        options ??= new SuggestionOptions();
        var list = new List<Suggestion>();
        var now = options.Now;

        var partial = scan.PartialDownloads.Where(f => now - f.Modified > options.AbandonedDownloadAge).ToList();
        if (partial.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.PartialDownloads,
                Title = $"{partial.Count} unfinished download{S(partial.Count)}",
                Detail = "Downloads that stopped part-way (.crdownload, .part...) and have not changed for over a day. They can't be opened and can be removed.",
                Files = partial,
                TickedByDefault = true,
            });

        var extracted = scan.Files.Where(f => IsArchive(f.Name) && HasExtractedFolder(f)).ToList();
        if (extracted.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.ExtractedArchives,
                Title = $"{extracted.Count} archive{S(extracted.Count)} already extracted",
                Detail = "Zip and other archives with a folder of the same name next to them: the contents are already unpacked, so the archive is usually no longer needed.",
                Files = extracted,
                TickedByDefault = true,
            });

        var installers = scan.Files.Where(f => catalog.Classify(f.Name) == "Installers" &&
                                               (now - f.Modified).TotalDays > options.OldInstallerDays).ToList();
        if (installers.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.OldInstallers,
                Title = $"{installers.Count} installer{S(installers.Count)} older than {options.OldInstallerDays} days",
                Detail = "Set-up files (.exe, .msi...) that were most likely installed already. A newer version can be downloaded when it's needed again.",
                Files = installers,
                TickedByDefault = true,
            });

        var large = scan.Files.Where(f => f.Size >= options.LargeFileBytes).OrderByDescending(f => f.Size).ToList();
        if (large.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.LargeFiles,
                Title = $"{large.Count} large file{S(large.Count)} ({Format.Bytes(large.Sum(f => f.Size))})",
                Detail = $"Files of {Format.Bytes(options.LargeFileBytes)} or more. Worth a look: remove what you no longer need, or move it to other storage.",
                Files = large,
            });

        var old = scan.Files.Where(f => (now - f.Modified).TotalDays > options.OldFileDays &&
                                        !installers.Contains(f) && !extracted.Contains(f)).ToList();
        if (old.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.OldFiles,
                Title = $"{old.Count} file{S(old.Count)} not changed for over {Format.Days(options.OldFileDays)}",
                Detail = "Files that have not been changed in a long time. Review them: keep what matters (Organize files it), remove the rest.",
                Files = old,
            });

        if (scan.EmptyFolders.Count > 0)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.EmptyFolders,
                Title = $"{scan.EmptyFolders.Count} empty folder{S(scan.EmptyFolders.Count)}",
                Detail = "Folders with nothing in them.",
                Folders = [.. scan.EmptyFolders],
                TickedByDefault = true,
            });

        return list;
    }

    private static bool IsArchive(string name) =>
        ArchiveExtensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static bool HasExtractedFolder(FileItem file)
    {
        var stem = file.Name;
        foreach (var ext in new[] { ".tar.gz", ".tar.bz2", ".tar.xz" }.Concat(ArchiveExtensions))
        {
            if (stem.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                stem = stem[..^ext.Length];
                break;
            }
        }
        var folder = Path.Combine(file.Directory, stem);
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string S(int count) => count == 1 ? "" : "s";
}

/// <summary>Human-friendly numbers.</summary>
public static class Format
{
    public static string Bytes(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes:N0} bytes" : $"{value:0.#} {units[unit]}";
    }

    public static string Days(int days) =>
        days % 365 == 0 ? (days / 365 == 1 ? "a year" : $"{days / 365} years") : $"{days} days";
}
