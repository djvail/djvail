using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VailITNetInfo.Reporting
{
    /// <summary>Where and how to save a report. Filled in from the command line or the window.</summary>
    public sealed class SaveOptions
    {
        /// <summary>The folder used when none is given.</summary>
        public static readonly string DefaultFolder =
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VailITNetInfo", "Reports");

        public const string DefaultName = "{computer}";

        public SaveOptions()
        {
            Name = DefaultName;
            Formats = new List<ReportFormat> { ReportFormat.Text };
            Keep = 30;
            Retries = 2;
            RetryDelay = TimeSpan.FromSeconds(15);
        }

        /// <summary>A folder (local, mapped drive or \\server\share), or a full file path ending in .txt/.json/.html.</summary>
        public string Path { get; set; }
        public string Name { get; set; }
        public List<ReportFormat> Formats { get; set; }
        public bool ChangesOnly { get; set; }
        public bool History { get; set; }
        public bool ChangeLog { get; set; }
        public int Keep { get; set; }
        public int Retries { get; set; }
        public TimeSpan RetryDelay { get; set; }
    }

    public enum FileOutcome { Created, Updated, Changed, Unchanged }

    public sealed class SavedFile
    {
        public SavedFile(string path, FileOutcome outcome)
        {
            Path = path;
            Outcome = outcome;
        }

        public string Path { get; private set; }
        public FileOutcome Outcome { get; private set; }
    }

    public sealed class SaveResult
    {
        public SaveResult(string folder, List<SavedFile> files, List<string> changeLines)
        {
            Folder = folder;
            Files = files;
            ChangeLines = changeLines;
        }

        public string Folder { get; private set; }
        public List<SavedFile> Files { get; private set; }
        public List<string> ChangeLines { get; private set; }

        public bool AnyChanged
        {
            get { return Files.Any(f => f.Outcome == FileOutcome.Changed || f.Outcome == FileOutcome.Created); }
        }

        public string Summary()
        {
            var text = new StringBuilder();
            foreach (var f in Files)
            {
                string what;
                switch (f.Outcome)
                {
                    case FileOutcome.Created: what = "Saved (new)"; break;
                    case FileOutcome.Changed: what = "Saved (settings changed)"; break;
                    case FileOutcome.Updated: what = "Saved (no changes)"; break;
                    default: what = "Skipped (no changes)"; break;
                }
                text.AppendLine(what + ": " + f.Path);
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

        public static SaveResult Save(ReportDocument document, SaveOptions options, Action<string> log = null)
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
                    if (log != null)
                        log("Save failed (" + ex.Message + "); trying again in " + options.RetryDelay.TotalSeconds.ToString("0") + " s.");
                    Thread.Sleep(options.RetryDelay);
                }
            }
        }

        /// <summary>The folder, base file name and formats a save will use.</summary>
        public static void ResolveTarget(SaveOptions options, string computerName,
            out string folder, out string baseName, out List<ReportFormat> formats)
        {
            var path = Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(options.Path) ? SaveOptions.DefaultFolder : options.Path.Trim());
            path = Path.GetFullPath(path);

            // A path that ends in a report extension names the file itself.
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".txt": formats = new List<ReportFormat> { ReportFormat.Text }; break;
                case ".json": formats = new List<ReportFormat> { ReportFormat.Json }; break;
                case ".html":
                case ".htm": formats = new List<ReportFormat> { ReportFormat.Html }; break;
                default: formats = null; break;
            }

            if (formats != null)
            {
                folder = Path.GetDirectoryName(path);
                baseName = Path.GetFileNameWithoutExtension(path);
            }
            else
            {
                folder = path;
                baseName = ExpandName(options.Name, computerName);
                formats = options.Formats.Distinct().ToList();
            }
        }

        /// <summary>Fills in {computer}, {date}, {time} and {user}, and removes characters Windows does not allow.</summary>
        public static string ExpandName(string pattern, string computerName)
        {
            var now = DateTime.Now;
            var name = string.IsNullOrWhiteSpace(pattern) ? SaveOptions.DefaultName : pattern;
            // string.Replace has no "ignore case" option in .NET Framework; a regular expression does.
            name = ReplaceIgnoreCase(name, "{computer}", computerName);
            name = ReplaceIgnoreCase(name, "{date}", now.ToString("yyyy-MM-dd"));
            name = ReplaceIgnoreCase(name, "{time}", now.ToString("HHmmss"));
            name = ReplaceIgnoreCase(name, "{user}", Environment.UserName);
            name = Environment.ExpandEnvironmentVariables(name);
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Trim();
        }

        private static string ReplaceIgnoreCase(string text, string find, string replacement)
        {
            return Regex.Replace(text, Regex.Escape(find), replacement.Replace("$", "$$"), RegexOptions.IgnoreCase);
        }

        private sealed class Target
        {
            public ReportFormat Format;
            public string Path;
            public FileOutcome Outcome;
        }

        private static SaveResult SaveOnce(ReportDocument document, SaveOptions options)
        {
            var snapshot = document.Snapshot;
            string folder, baseName;
            List<ReportFormat> formats;
            ResolveTarget(options, snapshot.ComputerName, out folder, out baseName, out formats);
            Directory.CreateDirectory(folder);

            // 1. What is there now?
            var targets = new List<Target>();
            foreach (var f in formats)
            {
                var path = Path.Combine(folder, baseName + ReportWriters.Extension(f));
                var oldFingerprint = File.Exists(path) ? ChangeTracker.ReadFingerprint(path) ?? "" : null;
                FileOutcome outcome;
                if (oldFingerprint == null)
                    outcome = FileOutcome.Created;
                else if (oldFingerprint == snapshot.Fingerprint)
                    outcome = options.ChangesOnly ? FileOutcome.Unchanged : FileOutcome.Updated;
                else
                    outcome = FileOutcome.Changed;
                targets.Add(new Target { Format = f, Path = path, Outcome = outcome });
            }

            // 2. Describe the change (before the old text report is replaced).
            var changeLines = new List<string>();
            if (targets.Any(t => t.Outcome == FileOutcome.Changed || t.Outcome == FileOutcome.Created))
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
                    .AppendLine(snapshot.CollectedAt.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  " + snapshot.ComputerName + "  " + changeLines[0]);
                foreach (var line in changeLines.Skip(1))
                    entry.AppendLine("    " + line);
                File.AppendAllText(Path.Combine(folder, baseName + ".changes.log"), entry.ToString(), TextEncoding);
            }

            return new SaveResult(folder, targets.Select(t => new SavedFile(t.Path, t.Outcome)).ToList(), changeLines);
        }

        /// <summary>First line is a summary; the rest are "- old" / "+ new" setting lines.</summary>
        private static List<string> DescribeChanges(ReportDocument document, string folder, string baseName)
        {
            var textPath = Path.Combine(folder, baseName + ".txt");
            var anyOld = ((ReportFormat[])Enum.GetValues(typeof(ReportFormat)))
                .Any(f => File.Exists(Path.Combine(folder, baseName + ReportWriters.Extension(f))));

            if (!anyOld)
                return new List<string> { "First report saved." };
            if (!File.Exists(textPath))
                return new List<string> { "Settings changed (also save the text format to see exactly what changed)." };
            if (ChangeTracker.ReadFingerprint(textPath) == document.Snapshot.Fingerprint)
                return new List<string>();

            List<string> removed, added;
            ChangeTracker.Compare(ChangeTracker.ReadSettingLines(textPath), document.ToSettingLines(), out removed, out added);
            var result = new List<string>
            {
                removed.Count + added.Count == 0
                    ? "Settings changed (the report layout changed; no individual differences found)."
                    : "Settings changed: " + removed.Count + " removed, " + added.Count + " added.",
            };
            result.AddRange(removed.Select(l => "- " + l));
            result.AddRange(added.Select(l => "+ " + l));
            return result;
        }

        /// <summary>Moves the previous report to History\Name_yyyyMMdd-HHmmss.ext and prunes old copies.</summary>
        private static void ArchiveOldCopy(string path, string baseName, int keep)
        {
            var historyFolder = Path.Combine(Path.GetDirectoryName(path), "History");
            Directory.CreateDirectory(historyFolder);
            var extension = Path.GetExtension(path);
            var stamp = File.GetLastWriteTime(path).ToString("yyyyMMdd-HHmmss");

            var archive = Path.Combine(historyFolder, baseName + "_" + stamp + extension);
            for (var n = 2; File.Exists(archive); n++)
                archive = Path.Combine(historyFolder, baseName + "_" + stamp + "_" + n + extension);
            File.Move(path, archive);

            if (keep <= 0)
                return;
            var pattern = new Regex("^" + Regex.Escape(baseName) + @"_\d{8}-\d{6}(_\d+)?" + Regex.Escape(extension) + "$", RegexOptions.IgnoreCase);
            var old = Directory.EnumerateFiles(historyFolder)
                .Where(f => pattern.IsMatch(Path.GetFileName(f)))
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
            // .NET Framework's File.Move cannot overwrite (.NET Core 3.0+ added "overwrite: true").
            if (File.Exists(path))
                File.Delete(path);
            File.Move(temp, path);
        }
    }
}
