using System;
using System.Collections.Generic;
using System.Text;

namespace VailITTopDisk.Core
{
    public enum ScanEngine
    {
        /// <summary>Walks folders with the normal Windows file API. Works on every drive. The default.</summary>
        Standard = 0,
        /// <summary>
        /// Reads the NTFS Master File Table directly. Much faster on big drives, but needs
        /// administrator rights and an NTFS drive; falls back to Standard otherwise.
        /// </summary>
        FastNtfs = 1
    }

    /// <summary>What to scan and which files count. Built by the UI from the filter panel and settings.</summary>
    public sealed class ScanOptions
    {
        public ScanOptions()
        {
            Targets = new List<string>();
            TopCount = 1000;
            MapDetailBytes = 10L << 20;
            IncludeHidden = true;
            Engine = ScanEngine.Standard;
        }

        /// <summary>Drives ("C:\") and/or folders ("D:\Media") to scan.</summary>
        public List<string> Targets { get; set; }

        /// <summary>Only these extensions ("mp4; mkv"). Empty = all.</summary>
        public string IncludeExtensions { get; set; }
        /// <summary>Never these extensions.</summary>
        public string ExcludeExtensions { get; set; }
        /// <summary>File name wildcards ("*backup*; *.bak"). Empty = all names.</summary>
        public string NamePatterns { get; set; }
        /// <summary>Folders to skip: a name ("node_modules"), or a path/wildcard ("C:\Windows\WinSxS", "*\Temp").</summary>
        public string ExcludeFolders { get; set; }

        public long MinSizeBytes { get; set; }
        /// <summary>0 = no upper limit.</summary>
        public long MaxSizeBytes { get; set; }
        /// <summary>Local time; null = no limit.</summary>
        public DateTime? ModifiedAfter { get; set; }
        public DateTime? ModifiedBefore { get; set; }

        public bool IncludeHidden { get; set; }
        public bool IncludeSystem { get; set; }
        /// <summary>Count OneDrive "online-only" placeholders (they use no local disk space).</summary>
        public bool IncludeCloudOnly { get; set; }
        /// <summary>Follow junctions and folder symbolic links (can count the same data twice).</summary>
        public bool FollowReparsePoints { get; set; }

        /// <summary>How many of the largest files to keep.</summary>
        public int TopCount { get; set; }
        /// <summary>Folders smaller than this are folded into their parent (keeps memory small).</summary>
        public long MapDetailBytes { get; set; }

        public ScanEngine Engine { get; set; }

        /// <summary>One line per active filter, for reports and the status bar.</summary>
        public List<string> Describe()
        {
            var l = new List<string>();
            if (!string.IsNullOrWhiteSpace(IncludeExtensions)) l.Add("File types: " + IncludeExtensions.Trim());
            if (!string.IsNullOrWhiteSpace(ExcludeExtensions)) l.Add("Excluded types: " + ExcludeExtensions.Trim());
            if (!string.IsNullOrWhiteSpace(NamePatterns)) l.Add("Names: " + NamePatterns.Trim());
            if (!string.IsNullOrWhiteSpace(ExcludeFolders)) l.Add("Excluded folders: " + string.Join("; ", Wildcard.SplitList(ExcludeFolders).ToArray()));
            if (MinSizeBytes > 0) l.Add("At least " + Fmt.Size(MinSizeBytes));
            if (MaxSizeBytes > 0) l.Add("At most " + Fmt.Size(MaxSizeBytes));
            if (ModifiedAfter.HasValue) l.Add("Modified after " + ModifiedAfter.Value.ToString("yyyy-MM-dd"));
            if (ModifiedBefore.HasValue) l.Add("Modified before " + ModifiedBefore.Value.ToString("yyyy-MM-dd"));
            var attrs = new List<string>();
            attrs.Add(IncludeHidden ? "hidden included" : "hidden skipped");
            attrs.Add(IncludeSystem ? "system included" : "system skipped");
            if (IncludeCloudOnly) attrs.Add("cloud-only included");
            if (FollowReparsePoints) attrs.Add("junctions followed");
            l.Add("Attributes: " + string.Join(", ", attrs.ToArray()));
            return l;
        }

        public ScanOptions Clone()
        {
            var c = (ScanOptions)MemberwiseClone();
            c.Targets = new List<string>(Targets);
            return c;
        }
    }

    /// <summary>The filter in <see cref="ScanOptions"/>, pre-compiled so each file is checked quickly.</summary>
    public sealed class CompiledFilter
    {
        private readonly HashSet<string> _include;
        private readonly HashSet<string> _exclude;
        private readonly List<Wildcard> _names = new List<Wildcard>();
        private readonly List<Wildcard> _folderNames = new List<Wildcard>();
        private readonly List<Wildcard> _folderPaths = new List<Wildcard>();
        private readonly long _min, _max, _after, _before;
        private readonly uint _skipAttrs;
        private readonly bool _skipCloud;

        public bool FollowReparsePoints { get; private set; }

        public CompiledFilter(ScanOptions o)
        {
            _include = ExtSet(o.IncludeExtensions);
            _exclude = ExtSet(o.ExcludeExtensions);
            foreach (var p in Wildcard.SplitList(o.NamePatterns))
                _names.Add(new Wildcard(Wildcard.HasWildcards(p) ? p : "*" + p + "*"));
            foreach (var p in Wildcard.SplitList(o.ExcludeFolders))
            {
                string t = p.TrimEnd('\\', '/');
                if (t.IndexOf('\\') >= 0 || t.IndexOf('/') >= 0 || t.IndexOf(':') >= 0)
                {
                    _folderPaths.Add(new Wildcard(t));
                    if (!Wildcard.HasWildcards(t)) _folderPaths.Add(new Wildcard(t + "\\*"));
                }
                else _folderNames.Add(new Wildcard(t));
            }
            _min = o.MinSizeBytes;
            _max = o.MaxSizeBytes > 0 ? o.MaxSizeBytes : long.MaxValue;
            _after = o.ModifiedAfter.HasValue ? o.ModifiedAfter.Value.ToUniversalTime().ToFileTimeUtc() : long.MinValue;
            _before = o.ModifiedBefore.HasValue ? o.ModifiedBefore.Value.ToUniversalTime().ToFileTimeUtc() : long.MaxValue;
            _skipAttrs = (o.IncludeHidden ? 0 : FileAttr.Hidden) | (o.IncludeSystem ? 0 : FileAttr.System);
            _skipCloud = !o.IncludeCloudOnly;
            FollowReparsePoints = o.FollowReparsePoints;
        }

        private static HashSet<string> ExtSet(string text)
        {
            var list = Wildcard.SplitList(text);
            if (list.Count == 0) return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in list)
            {
                // Allow "mp4 mkv" too.
                foreach (var part in e.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string n = Wildcard.NormaliseExtension(part);
                    set.Add(n == "(none)" ? "" : n);
                }
            }
            return set;
        }

        /// <summary>Checks a file's size first (cheapest), then attributes, date, type and name.</summary>
        public bool FileMatches(string name, string ext, long size, long lastWriteUtcFileTime, uint attributes)
        {
            if (size < _min || size > _max) return false;
            if ((attributes & _skipAttrs) != 0) return false;
            if (_skipCloud && FileAttr.IsCloudOnly(attributes)) return false;
            if (lastWriteUtcFileTime < _after || lastWriteUtcFileTime > _before) return false;
            if (_include != null && !_include.Contains(ext)) return false;
            if (_exclude != null && _exclude.Contains(ext)) return false;
            if (_names.Count > 0)
            {
                bool any = false;
                for (int i = 0; i < _names.Count && !any; i++) any = _names[i].IsMatch(name);
                if (!any) return false;
            }
            return true;
        }

        /// <summary>The checks that need only the attributes (used by the fast scanner before it knows the size).</summary>
        public bool AttributesAllowed(uint attributes)
        {
            if ((attributes & _skipAttrs) != 0) return false;
            if (_skipCloud && FileAttr.IsCloudOnly(attributes)) return false;
            return true;
        }

        public bool NameAndDateAllowed(string name, string ext, long lastWriteUtcFileTime)
        {
            if (lastWriteUtcFileTime < _after || lastWriteUtcFileTime > _before) return false;
            if (_include != null && !_include.Contains(ext)) return false;
            if (_exclude != null && _exclude.Contains(ext)) return false;
            if (_names.Count > 0)
            {
                bool any = false;
                for (int i = 0; i < _names.Count && !any; i++) any = _names[i].IsMatch(name);
                if (!any) return false;
            }
            return true;
        }

        public bool SizeAllowed(long size) { return size >= _min && size <= _max; }

        /// <summary>Hidden/system folders are skipped like Explorer does, unless included in Settings.</summary>
        public bool FolderAttributesAllowed(uint attributes) { return (attributes & _skipAttrs) == 0; }

        /// <summary>True when the folder is on the exclude list (by name or by path).</summary>
        public bool FolderExcluded(string name, string displayPath)
        {
            for (int i = 0; i < _folderNames.Count; i++) if (_folderNames[i].IsMatch(name)) return true;
            if (_folderPaths.Count > 0)
            {
                string p = displayPath.Replace('/', '\\');
                for (int i = 0; i < _folderPaths.Count; i++) if (_folderPaths[i].IsMatch(p)) return true;
            }
            return false;
        }

        public bool HasFolderExclusions { get { return _folderNames.Count + _folderPaths.Count > 0; } }
    }
}
