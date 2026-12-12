using System;
using System.Collections.Generic;
using VailITTopDisk.Core;

namespace VailITTopDisk.Reporting
{
    public enum MapNodeKind { Folder = 0, File = 1, OtherFiles = 2, Group = 3 }

    /// <summary>A box in a treemap: a folder, one of the largest files, a category group, or "everything else".</summary>
    public sealed class MapNode
    {
        public MapNode(string label, long size, MapNodeKind kind)
        {
            Label = label; Size = size; Kind = kind; Category = FileCategory.Other;
            Children = new List<MapNode>();
        }

        public string Label { get; private set; }
        public long Size { get; internal set; }
        public MapNodeKind Kind { get; private set; }
        public FileCategory Category { get; internal set; }
        /// <summary>Full path for folders and files ("" for others).</summary>
        public string Path { get; internal set; }
        /// <summary>The file this box stands for (File kind only), so the UI can act on it.</summary>
        public FileItem File { get; internal set; }
        public FolderNode Folder { get; internal set; }
        public long FileCount { get; internal set; }
        public MapNode Parent { get; internal set; }
        /// <summary>Largest first.</summary>
        public List<MapNode> Children { get; private set; }

        internal void Add(MapNode c) { c.Parent = this; Children.Add(c); }
    }

    /// <summary>Builds the two treemaps the app and reports show.</summary>
    public static class MapBuilder
    {
        /// <summary>
        /// The folder map: folders nested in folders, with the largest files as boxes inside their folder and
        /// a grey "other files" box for the rest. Boxes smaller than <paramref name="minFraction"/> of the total
        /// are merged into "other files"; at most <paramref name="maxNodes"/> boxes keep it light.
        /// </summary>
        public static MapNode FolderMap(ScanResult r, int maxNodes, double minFraction)
        {
            var filesByFolder = new Dictionary<FolderNode, List<FileItem>>();
            foreach (var f in r.TopFiles)
            {
                List<FileItem> l;
                if (!filesByFolder.TryGetValue(f.Folder, out l)) filesByFolder[f.Folder] = l = new List<FileItem>();
                l.Add(f);
            }

            MapNode root;
            var pending = new List<KeyValuePair<MapNode, FolderNode>>();
            if (r.Roots.Count == 1)
            {
                root = FolderBox(r.Roots[0]);
                pending.Add(new KeyValuePair<MapNode, FolderNode>(root, r.Roots[0]));
            }
            else
            {
                long total = 0;
                foreach (var f in r.Roots) total += f.Size;
                root = new MapNode("All locations", total, MapNodeKind.Group) { Path = "" };
                foreach (var f in r.Roots)
                {
                    if (f.Size <= 0) continue;
                    var box = FolderBox(f);
                    root.Add(box);
                    pending.Add(new KeyValuePair<MapNode, FolderNode>(box, f));
                }
            }

            long min = (long)(root.Size * minFraction);
            int count = 1 + root.Children.Count;
            while (pending.Count > 0 && count < maxNodes)
            {
                // Expand the largest folder still waiting.
                int best = 0;
                for (int i = 1; i < pending.Count; i++) if (pending[i].Key.Size > pending[best].Key.Size) best = i;
                var box = pending[best].Key;
                var folder = pending[best].Value;
                pending.RemoveAt(best);

                long rest = folder.Size;
                long restCount = folder.FileCount;
                var kids = new List<MapNode>();
                if (folder.Children != null)
                {
                    foreach (var c in folder.Children)
                    {
                        if (c.Size < min || c.Size <= 0) continue;
                        var cb = FolderBox(c);
                        kids.Add(cb);
                        rest -= c.Size;
                        restCount -= c.FileCount;
                        pending.Add(new KeyValuePair<MapNode, FolderNode>(cb, c));
                    }
                }
                List<FileItem> files;
                if (filesByFolder.TryGetValue(folder, out files))
                {
                    foreach (var f in files)
                    {
                        if (f.Size < min || f.Size <= 0) continue;
                        kids.Add(FileBox(f));
                        rest -= f.Size;
                        restCount--;
                    }
                }
                if (kids.Count == 0) continue;   // nothing big enough inside: stays a plain folder box
                if (rest > 0)
                {
                    kids.Add(new MapNode(restCount == 1 ? "1 other file" : Fmt.Count(Math.Max(restCount, 0)) + " other files", rest, MapNodeKind.OtherFiles)
                    { Path = folder.FullPath, FileCount = restCount });
                }
                kids.Sort((a, b) => b.Size.CompareTo(a.Size));
                foreach (var k in kids) box.Add(k);
                count += kids.Count;
            }
            return root;
        }

        /// <summary>The file map: the largest files, grouped by file type.</summary>
        public static MapNode FileMap(ScanResult r, int maxFiles)
        {
            int n = Math.Min(maxFiles, r.TopFiles.Count);
            var groups = new MapNode[FileCategories.All.Length];
            long total = 0;
            for (int i = 0; i < n; i++)
            {
                var f = r.TopFiles[i];
                if (f.Size <= 0) continue;
                var g = groups[(int)f.Category];
                if (g == null)
                {
                    g = new MapNode(FileCategories.Info(f.Category).Name, 0, MapNodeKind.Group) { Category = f.Category, Path = "" };
                    groups[(int)f.Category] = g;
                }
                g.Add(FileBox(f));
                g.Size += f.Size;
                g.FileCount++;
                total += f.Size;
            }
            var root = new MapNode("Largest " + Fmt.Count(n) + " files", total, MapNodeKind.Group) { Path = "" };
            var list = new List<MapNode>();
            foreach (var g in groups) if (g != null) list.Add(g);
            list.Sort((a, b) => b.Size.CompareTo(a.Size));
            foreach (var g in list) root.Add(g);
            root.FileCount = n;
            return root;
        }

        private static MapNode FolderBox(FolderNode f)
        {
            return new MapNode(f.DisplayName, f.Size, MapNodeKind.Folder) { Path = f.FullPath, Folder = f, FileCount = f.FileCount };
        }

        private static MapNode FileBox(FileItem f)
        {
            return new MapNode(f.Name, f.Size, MapNodeKind.File) { Path = f.FullPath, File = f, Category = f.Category, FileCount = 1 };
        }
    }
}
