using System.Text;
using System.Text.RegularExpressions;

namespace VailITNetInfo.Reporting;

/// <summary>Where and how to save a report. Filled in from the command line or the window.</summary>
public sealed class SaveOptions
{
    /// <summary>The folder used when none is given.</summary>
    public static string DefaultFolder { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VailITNetInfo", "Reports");

    public const string DefaultName = "{computer}";

    /// <summary>A folder (local, mapped drive or \\server\share), or a full file path ending in .txt/.json/.html.</summary>
    public string? Path { get; set; }
    public string Name { get; set; } = DefaultName;
    public List<ReportFormat> Formats { get; set; } = [ReportFormat.Text];
    public bool ChangesOnly { get; set; }
    public bool History { get; set; }
    public bool ChangeLog { get; set; }
    public int Keep { get; set; } = 30;
    public int Retries { get; set; } = 2;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(15);
}

public enum FileOutcome { Created, Updated, Changed, Unchanged }

public sealed record SavedFile(string Path, FileOutcome Outcome);

public sealed record SaveResult(string Folder, List<SavedFile> Files, List<string> ChangeLines)
{
    public bool AnyChanged => Files.Any(f => f.Outcome is FileOutcome.Changed or FileOutcome.Created);

    public string Summary()
    {
        var text = new StringBuilder();
        foreach (var f in Files)
        {
            var what = f.Outcome switch
            {
                FileOutcome.Created => "Saved (new)",
                FileOutcome.Changed => "Saved (settings changed)",
                FileOutcome.Updated => "Saved (no changes)",
                _ => "Skipped (no changes)",
            };
            text.AppendLine($"{what}: {f.Path}");
        }
        foreach (var line in ChangeLines)
            text.AppendLine("  " + line);
        return text.ToString().TrimEnd();
    }
}

/// <summary>
/// Saves reports: picks the file names, skips unchanged ones, keeps history copies,
/// appends to the change log and retries when a network share is briefly unavailable.
/// </summary>
public static class ReportSaver
{
    private static readonly Encoding TextEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private static readonly Encoding PlainUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static SaveResult Save(ReportDocument document, SaveOptions options, Action<string>? log = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return SaveOnce(document, options);
            }
            catch (IOException ex) when (attempt < options.Retries)
            {
                // Typical at start-up: the network (or the share) is not ready yet.
                log?.Invoke($"Save failed ({ex.Message}); trying again in {options.RetryDelay.TotalSeconds:0} s.");
                Thread.Sleep(options.RetryDelay);
            }
        }
    }

    /// <summary>The folder, base file name and formats a save will use.</summary>
    public static (string Folder, string BaseName, List<ReportFormat> Formats) ResolveTarget(SaveOptions options, string computerName)
    {
        var path = Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(options.Path) ? SaveOptions.DefaultFolder : options.Path.Trim());
        path = System.IO.Path.GetFullPath(path);

        // A path that ends in a report extension names the file itself.
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        ReportFormat? fileFormat = extension switch
        {
            ".txt" => ReportFormat.Text,
            ".json" => ReportFormat.Json,
            ".html" or ".htm" => ReportFormat.Html,
            _ => null,
        };
        if (fileFormat is ReportFormat format)
            return (System.IO.Path.GetDirectoryName(path)!, System.IO.Path.GetFileNameWithoutExtension(path), [format]);

        return (path, ExpandName(options.Name, computerName), options.Formats.Distinct().ToList());
    }

    /// <summary>Fills in {computer}, {date}, {time} and {user}, and removes characters Windows does not allow.</summary>
    public static string ExpandName(string pattern, string computerName)
    {
        var now = DateTime.Now;
        var name = (string.IsNullOrWhiteSpace(pattern) ? SaveOptions.DefaultName : pattern)
            .Replace("{computer}", computerName, StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HHmmss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{user}", Environment.UserName, StringComparison.OrdinalIgnoreCase);
        name = Environment.ExpandEnvironmentVariables(name);
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }

    private static SaveResult SaveOnce(ReportDocument document, SaveOptions options)
    {
        var snapshot = document.Snapshot;
        var (folder, baseName, formats) = ResolveTarget(options, snapshot.ComputerName);
        Directory.CreateDirectory(folder);

        // 1. What is there now?
        var targets = formats.Select(f =>
        {
            var path = System.IO.Path.Combine(folder, baseName + ReportWriters.Extension(f));
            var oldFingerprint = File.Exists(path) ? ChangeTracker.ReadFingerprint(path) ?? "" : null;
            var outcome = oldFingerprint switch
            {
                null => FileOutcome.Created,
                _ when oldFingerprint == snapshot.Fingerprint => options.ChangesOnly ? FileOutcome.Unchanged : FileOutcome.Updated,
                _ => FileOutcome.Changed,
            };
            return (Format: f, Path: path, Outcome: outcome);
        }).ToList();

        // 2. Describe the change (before the old text report is replaced).
        var changeLines = new List<string>();
        if (targets.Any(t => t.Outcome is FileOutcome.Changed or FileOutcome.Created))
            changeLines = DescribeChanges(document, folder, baseName);

        // 3. Write.
        foreach (var target in targets.Where(t => t.Outcome != FileOutcome.Unchanged))
        {
            if (target.Outcome == FileOutcome.Changed && options.History)
                ArchiveOldCopy(target.Path, baseName, options.Keep);
            var encoding = target.Format == ReportFormat.Text ? TextEncoding : PlainUtf8;
            WriteAtomically(target.Path, ReportWriters.Write(document, target.Format), encoding);
        }

        // 4. Log the change.
        if (options.ChangeLog && changeLines.Count > 0)
        {
            var entry = new StringBuilder()
                .AppendLine($"{snapshot.CollectedAt:yyyy-MM-dd HH:mm:ss zzz}  {snapshot.ComputerName}  {changeLines[0]}");
            foreach (var line in changeLines.Skip(1))
                entry.AppendLine("    " + line);
            File.AppendAllText(System.IO.Path.Combine(folder, baseName + ".changes.log"), entry.ToString(), TextEncoding);
        }

        return new SaveResult(folder, targets.Select(t => new SavedFile(t.Path, t.Outcome)).ToList(), changeLines);
    }

    /// <summary>First line is a summary; the rest are "- old" / "+ new" setting lines.</summary>
    private static List<string> DescribeChanges(ReportDocument document, string folder, string baseName)
    {
        var textPath = System.IO.Path.Combine(folder, baseName + ".txt");
        var anyOld = Enum.GetValues<ReportFormat>()
            .Any(f => File.Exists(System.IO.Path.Combine(folder, baseName + ReportWriters.Extension(f))));

        if (!anyOld)
            return ["First report saved."];
        if (!File.Exists(textPath))
            return ["Settings changed (also save the text format to see exactly what changed)."];
        if (ChangeTracker.ReadFingerprint(textPath) == document.Snapshot.Fingerprint)
            return [];

        var (removed, added) = ChangeTracker.Compare(ChangeTracker.ReadSettingLines(textPath), document.ToSettingLines());
        var result = new List<string>
        {
            removed.Count + added.Count == 0
                ? "Settings changed (the report layout changed; no individual differences found)."
                : $"Settings changed: {removed.Count} removed, {added.Count} added.",
        };
        result.AddRange(removed.Select(l => "- " + l));
        result.AddRange(added.Select(l => "+ " + l));
        return result;
    }

    /// <summary>Moves the previous report to History\Name_yyyyMMdd-HHmmss.ext and prunes old copies.</summary>
    private static void ArchiveOldCopy(string path, string baseName, int keep)
    {
        var historyFolder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "History");
        Directory.CreateDirectory(historyFolder);
        var extension = System.IO.Path.GetExtension(path);
        var stamp = File.GetLastWriteTime(path).ToString("yyyyMMdd-HHmmss");

        var archive = System.IO.Path.Combine(historyFolder, $"{baseName}_{stamp}{extension}");
        for (var n = 2; File.Exists(archive); n++)
            archive = System.IO.Path.Combine(historyFolder, $"{baseName}_{stamp}_{n}{extension}");
        File.Move(path, archive);

        if (keep <= 0)
            return;
        var pattern = new Regex($@"^{Regex.Escape(baseName)}_\d{{8}}-\d{{6}}(_\d+)?{Regex.Escape(extension)}$", RegexOptions.IgnoreCase);
        var old = Directory.EnumerateFiles(historyFolder)
            .Where(f => pattern.IsMatch(System.IO.Path.GetFileName(f)))
            .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
            .Skip(keep)
            .ToList();
        foreach (var file in old)
            File.Delete(file);
    }

    /// <summary>Writes to a temporary file first, so a half-written report never replaces a good one.</summary>
    private static void WriteAtomically(string path, string content, Encoding encoding)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, encoding);
        File.Move(temp, path, overwrite: true);   // .NET Core 3.0+; Framework needs Delete + Move
    }
}
