using System;
using System.Collections.Generic;
using VailITTopDisk.Core;

namespace VailITTopDisk.Reporting
{
    /// <summary>The numbers and lists every report format shows, worked out once.</summary>
    public sealed class ReportModel
    {
        public const string AppName = "VailITTopDisk";

        public ScanResult Result { get; private set; }
        public string Title { get; private set; }
        public DateTime Generated { get; private set; }
        public List<string> Targets { get; private set; }
        public List<string> Filters { get; private set; }
        /// <summary>Largest files, limited to the row count chosen in Settings.</summary>
        public List<FileItem> Files { get; private set; }
        /// <summary>Largest folders (by total size, roots excluded).</summary>
        public List<FolderNode> Folders { get; private set; }
        public long Total { get { return Result.BytesMatched; } }
        public MapNode FolderMap { get; private set; }
        public MapNode FileMap { get; private set; }
        public string AppVersion { get; private set; }

        public ReportModel(ScanResult result, int fileRows, string appVersion)
        {
            Result = result;
            AppVersion = appVersion ?? "";
            Generated = DateTime.Now;
            Title = "Disk space report";
            Targets = new List<string>();
            foreach (var r in result.Roots) Targets.Add(r.RootPath);
            Filters = result.Options != null ? result.Options.Describe() : new List<string>();

            int n = Math.Min(Math.Max(1, fileRows), result.TopFiles.Count);
            Files = result.TopFiles.GetRange(0, n);
            Folders = LargestFolders(result, 100);
            FolderMap = MapBuilder.FolderMap(result, 1500, 0.0005);
            FileMap = MapBuilder.FileMap(result, 500);
        }

        public static List<FolderNode> LargestFolders(ScanResult r, int max)
        {
            var all = new List<FolderNode>();
            var stack = new Stack<FolderNode>();
            foreach (var root in r.Roots) stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                // Leave out "pass-through" folders whose content is nearly all in one sub-folder
                // (C:\Users when C:\Users\Name holds it all), so the list points at different places.
                if (!n.IsRoot && n.Size > 0 && !PassThrough(n)) all.Add(n);
                if (n.Children != null) foreach (var c in n.Children) stack.Push(c);
            }
            all.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (all.Count > max) all.RemoveRange(max, all.Count - max);
            return all;
        }

        private static bool PassThrough(FolderNode n)
        {
            if (n.Children == null) return false;
            foreach (var c in n.Children) if (c.Size >= n.Size * 0.95) return true;
            return false;
        }

        public double Share(long bytes) { return Total > 0 ? (double)bytes / Total : 0; }

        /// <summary>"C:\, D:\Media" for titles.</summary>
        public string TargetText
        {
            get { return Targets.Count == 0 ? "(nothing scanned)" : string.Join(", ", Targets.ToArray()); }
        }

        /// <summary>One-line summary under the title.</summary>
        public string Subtitle
        {
            get
            {
                string s = Result.ComputerName + "  \u00b7  " + Generated.ToString("yyyy-MM-dd HH:mm");
                if (Result.IsDemo) s += "  \u00b7  DEMO DATA (not a real computer)";
                if (Result.Cancelled) s += "  \u00b7  Scan was stopped early: totals are partial";
                return s;
            }
        }

        /// <summary>Name for the report files: VailITTopDisk_PC01_20261212_1430.</summary>
        public string BaseFileName
        {
            get
            {
                string pc = Result.ComputerName ?? "PC";
                foreach (char c in System.IO.Path.GetInvalidFileNameChars()) pc = pc.Replace(c, '_');
                return AppName + "_" + pc + "_" + Result.StartedLocal.ToString("yyyyMMdd_HHmm");
            }
        }

        public string AttributeText(uint a)
        {
            var parts = new List<string>();
            if ((a & FileAttr.Hidden) != 0) parts.Add("Hidden");
            if ((a & FileAttr.System) != 0) parts.Add("System");
            if ((a & FileAttr.ReadOnly) != 0) parts.Add("Read-only");
            if ((a & FileAttr.Compressed) != 0) parts.Add("Compressed");
            if ((a & FileAttr.SparseFile) != 0) parts.Add("Sparse");
            if ((a & FileAttr.Encrypted) != 0) parts.Add("Encrypted");
            if (FileAttr.IsCloudOnly(a)) parts.Add("Cloud-only");
            return string.Join(", ", parts.ToArray());
        }
    }
}
