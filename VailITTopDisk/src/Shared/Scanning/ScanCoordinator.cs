using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using VailITTopDisk.Core;
using VailITTopDisk.Scanning.Ntfs;

namespace VailITTopDisk.Scanning
{
    /// <summary>
    /// Runs a whole scan: tidies the target list, picks the engine for each drive (falling back to the
    /// standard scan where the fast one cannot run), reports progress and gathers the result.
    /// Call it on a background thread.
    /// </summary>
    public static class ScanCoordinator
    {
        /// <param name="lister">How to list folders (Windows: <see cref="Win32DirectoryLister"/>).</param>
        /// <param name="openVolume">Opens a drive for the fast scan, or null where that is not possible.</param>
        /// <param name="isAdministrator">Whether this process is elevated (the fast scan needs it).</param>
        public static ScanResult Run(ScanOptions options, IDirectoryLister lister, Func<char, IVolumeReader> openVolume,
            bool isAdministrator, IProgress<ScanProgress> progress, CancellationToken ct)
        {
            var oldPriority = Thread.CurrentThread.Priority;
            try
            {
                // Be a good neighbour: other programs stay responsive while we scan.
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                return RunCore(options, lister, openVolume, isAdministrator, progress, ct);
            }
            finally
            {
                Thread.CurrentThread.Priority = oldPriority;
            }
        }

        private static ScanResult RunCore(ScanOptions options, IDirectoryLister lister, Func<char, IVolumeReader> openVolume,
            bool isAdministrator, IProgress<ScanProgress> progress, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var result = new ScanResult
            {
                StartedLocal = DateTime.Now,
                Options = options.Clone(),
                RanAsAdministrator = isAdministrator,
                ComputerName = Environment.MachineName
            };
            var filter = new CompiledFilter(options);
            var targets = TidyTargets(options.Targets, lister.Separator);
            var engines = new List<string>();

            var live = new ScanProgress();
            long lastReport = -1000;
            ScanBuilder current = null;
            long doneFiles = 0, doneMatched = 0, doneBytes = 0, doneFolders = 0;
            Action<string, string, bool> report = (phase, path, force) =>
            {
                long now = sw.ElapsedMilliseconds;
                if (!force && now - lastReport < 250) return;
                lastReport = now;
                if (progress == null) return;
                var p = new ScanProgress
                {
                    Phase = phase,
                    CurrentPath = path,
                    Elapsed = sw.Elapsed,
                    FilesSeen = doneFiles + (current != null ? current.FilesSeen : 0),
                    FilesMatched = doneMatched + (current != null ? current.FilesMatched : 0),
                    BytesMatched = doneBytes + (current != null ? current.BytesMatched : 0),
                    FoldersScanned = doneFolders + (current != null ? current.FoldersScanned : 0)
                };
                progress.Report(p);
            };
            Action<ScanBuilder, List<FolderNode>> finish = (b, roots) =>
            {
                b.Finish(result, roots);
                doneFiles = result.FilesSeen; doneMatched = result.FilesMatched;
                doneBytes = result.BytesMatched; doneFolders = result.FoldersScanned;
                current = null;
            };

            // Work out which targets can use the fast engine, grouped by drive.
            var standardTargets = new List<string>();
            var fastGroups = new Dictionary<char, List<string>>();
            foreach (var t in targets)
            {
                char letter;
                string why = null;
                if (options.Engine == ScanEngine.FastNtfs && openVolume != null && TryGetDriveLetter(t, out letter))
                {
                    if (!isAdministrator) why = "needs administrator rights";
                    else if (!IsNtfs(letter)) why = "the drive is not NTFS";
                    if (why == null)
                    {
                        List<string> g;
                        if (!fastGroups.TryGetValue(letter, out g)) fastGroups[letter] = g = new List<string>();
                        g.Add(t);
                        continue;
                    }
                }
                else if (options.Engine == ScanEngine.FastNtfs)
                {
                    why = openVolume == null ? "not available on this system" : "only works on local drives with a letter";
                }
                if (why != null) result.Notes.Add("Fast scan not used for " + t + " (" + why + "); used the standard scan.");
                standardTargets.Add(t);
            }

            foreach (var g in fastGroups)
            {
                if (ct.IsCancellationRequested) break;
                var b = new ScanBuilder(options);
                current = b;
                try
                {
                    using (var reader = openVolume(g.Key))
                    {
                        var parser = new MftParser(reader);
                        var mft = new MftScanner(b, filter, ct,
                            (phase, frac) => report(phase + " " + g.Key + ": " + (int)(frac * 100) + "%", g.Key + ":\\", false));
                        var roots = mft.Scan(parser, g.Key + ":\\", g.Value);
                        finish(b, roots);
                        if (!engines.Contains("Fast NTFS")) engines.Add("Fast NTFS");
                    }
                }
                catch (Exception ex)
                {
                    if (ex is OutOfMemoryException) throw;
                    current = null;
                    result.Notes.Add("Fast scan failed on " + g.Key + ": (" + ex.Message + "); used the standard scan.");
                    standardTargets.AddRange(g.Value);
                }
            }

            if (standardTargets.Count > 0)
            {
                var b = new ScanBuilder(options);
                current = b;
                var roots = new List<FolderNode>();
                var scanner = new StandardScanner(lister, b, filter, ct, path => report("Scanning", path, false));
                foreach (var t in standardTargets)
                {
                    if (ct.IsCancellationRequested) break;
                    var root = b.CreateRoot(t, lister.Separator);
                    scanner.Scan(root, t);
                    roots.Add(root);
                }
                finish(b, roots);
                engines.Insert(0, "Standard");
            }

            // Keep the roots in the order the user listed them.
            result.Roots.Sort((x, y) => IndexOf(targets, x.RootPath).CompareTo(IndexOf(targets, y.RootPath)));

            result.Drives.AddRange(DrivesOf(targets));
            result.EngineUsed = string.Join(" + ", engines.ToArray());
            result.Cancelled = ct.IsCancellationRequested;
            result.Duration = sw.Elapsed;
            try { result.PeakMemoryBytes = Process.GetCurrentProcess().PeakWorkingSet64; } catch { }
            report("Done", "", true);
            return result;
        }

        private static int IndexOf(List<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++) if (string.Equals(list[i], s, StringComparison.OrdinalIgnoreCase)) return i;
            return list.Count;
        }

        /// <summary>Removes duplicates and targets inside other targets ("C:\Users" when "C:\" is listed).</summary>
        public static List<string> TidyTargets(IEnumerable<string> raw, char sep)
        {
            var list = new List<string>();
            foreach (var r in raw)
            {
                if (string.IsNullOrWhiteSpace(r)) continue;
                string t = r.Trim();
                if (sep == '\\')
                {
                    t = t.Replace('/', '\\');
                    if (t.Length == 2 && t[1] == ':') t += "\\";
                    try { t = Path.GetFullPath(t); } catch { }
                    if (t.Length > 3 && t.EndsWith("\\", StringComparison.Ordinal)) t = t.TrimEnd('\\');
                    if (t.Length == 2 && t[1] == ':') t += "\\";
                    if (t.Length == 3 && t[1] == ':') t = char.ToUpperInvariant(t[0]) + t.Substring(1);
                }
                else if (t.Length > 1) t = t.TrimEnd(sep);
                list.Add(t);
            }
            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in list) if (seen.Add(t)) unique.Add(t);
            var kept = new List<string>();
            foreach (var t in unique)
            {
                bool inside = false;
                foreach (var o in unique)
                {
                    if (ReferenceEquals(o, t)) continue;
                    string prefix = o.EndsWith(sep.ToString(), StringComparison.Ordinal) ? o : o + sep;
                    if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { inside = true; break; }
                }
                if (!inside) kept.Add(t);
            }
            return kept;
        }

        public static bool TryGetDriveLetter(string path, out char letter)
        {
            letter = '\0';
            if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0])) { letter = char.ToUpperInvariant(path[0]); return true; }
            return false;
        }

        private static bool IsNtfs(char letter)
        {
            try
            {
                var d = new DriveInfo(letter + ":\\");
                return d.IsReady && string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase) &&
                       (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable);
            }
            catch { return false; }
        }

        private static IEnumerable<DriveSummary> DrivesOf(List<string> targets)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<DriveSummary>();
            foreach (var t in targets)
            {
                try
                {
                    string root = Path.GetPathRoot(t);
                    if (string.IsNullOrEmpty(root) || !seen.Add(root)) continue;
                    var d = new DriveInfo(root);
                    if (!d.IsReady) continue;
                    list.Add(new DriveSummary
                    {
                        Name = d.Name,
                        Label = SafeLabel(d),
                        Format = d.DriveFormat,
                        DriveType = d.DriveType.ToString(),
                        TotalBytes = d.TotalSize,
                        FreeBytes = d.TotalFreeSpace
                    });
                }
                catch { }
            }
            return list;
        }

        private static string SafeLabel(DriveInfo d)
        {
            try { return d.VolumeLabel; } catch { return ""; }
        }
    }
}
