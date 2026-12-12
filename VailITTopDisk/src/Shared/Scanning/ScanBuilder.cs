using System;
using System.Collections.Generic;
using VailITTopDisk.Core;

namespace VailITTopDisk.Scanning
{
    /// <summary>
    /// Collects what the scanners find: the largest files (a fixed-size heap, so memory does not grow
    /// with the number of files), per-extension totals and the folder tree. Folders below the
    /// "map detail" size are folded into their parent as soon as they are finished.
    /// Used by both scan engines. Not thread-safe: one builder per scan thread.
    /// </summary>
    public sealed class ScanBuilder
    {
        private readonly int _topCount;
        private readonly long _keepBytes;
        private readonly FileItem[] _heap;      // min-heap on Size: _heap[0] is the smallest kept file
        private int _heapCount;
        private readonly Dictionary<string, ExtStat> _ext = new Dictionary<string, ExtStat>(StringComparer.Ordinal);
        private readonly List<SkippedItem> _skipped = new List<SkippedItem>();
        private const int MaxSkippedKept = 2000;

        public long FilesSeen;
        public long FilesMatched;
        public long BytesMatched;
        public long FoldersScanned;
        public long SkippedTotal;

        public ScanBuilder(ScanOptions options)
        {
            _topCount = Math.Max(1, Math.Min(options.TopCount, 1000000));
            _keepBytes = Math.Max(0, options.MapDetailBytes);
            _heap = new FileItem[_topCount];
        }

        public int TopCount { get { return _topCount; } }
        public long KeepBytes { get { return _keepBytes; } }

        /// <summary>Smallest size that would currently make it into the top list (0 while not full).</summary>
        public long TopThreshold { get { return _heapCount < _topCount ? 0 : _heap[0].Size; } }

        public FolderNode CreateRoot(string displayPath, char separator)
        {
            return new FolderNode { Name = displayPath, RootPath = displayPath, Separator = separator };
        }

        /// <summary>A new folder under <paramref name="parent"/>. It is attached (or folded) by <see cref="CompleteFolder"/>.</summary>
        public FolderNode CreateChild(FolderNode parent, string name)
        {
            return new FolderNode { Name = name, Parent = parent };
        }

        /// <summary>Records a file that passed the filter.</summary>
        public void AddFile(FolderNode folder, string name, string ext, long size, long lastWriteUtc, uint attributes)
        {
            FilesMatched++;
            BytesMatched += size;
            folder.DirectSize += size;
            folder.DirectCount++;
            folder.Size += size;
            folder.FileCount++;

            ExtStat st;
            if (!_ext.TryGetValue(ext, out st))
            {
                st = new ExtStat { Extension = ext, Category = FileCategories.Of(ext) };
                _ext[ext] = st;
            }
            st.Count++;
            st.Bytes += size;

            if (_heapCount < _topCount || size > _heap[0].Size)
            {
                var item = new FileItem
                {
                    Name = name,
                    Folder = folder,
                    Size = size,
                    Modified = Fmt.FromFileTime(lastWriteUtc),
                    Attributes = attributes,
                    Extension = ext,
                    Category = st.Category
                };
                folder.TopRefs++;
                if (_heapCount < _topCount)
                {
                    _heap[_heapCount] = item;
                    SiftUp(_heapCount++);
                }
                else
                {
                    _heap[0].Folder.TopRefs--;
                    _heap[0] = item;
                    SiftDown(0);
                }
            }
        }

        /// <summary>
        /// Adds a finished folder's totals to its parent, and keeps it in the tree only if it is big
        /// enough, holds a top file, or has kept sub-folders.
        /// </summary>
        public void CompleteFolder(FolderNode node)
        {
            FoldersScanned++;
            var parent = node.Parent;
            if (parent == null) return;
            parent.Size += node.Size;
            parent.FileCount += node.FileCount;
            if (node.Size >= _keepBytes && node.Size > 0 || node.TopRefs > 0 || node.Children != null)
            {
                if (parent.Children == null) parent.Children = new List<FolderNode>();
                parent.Children.Add(node);
            }
        }

        /// <summary>For the fast scanner, which computes folder totals itself.</summary>
        internal void AttachKept(FolderNode node)
        {
            var parent = node.Parent;
            if (parent == null) return;
            if (parent.Children == null) parent.Children = new List<FolderNode>();
            parent.Children.Add(node);
        }

        internal void CountExtension(string ext, long size)
        {
            ExtStat st;
            if (!_ext.TryGetValue(ext, out st))
            {
                st = new ExtStat { Extension = ext, Category = FileCategories.Of(ext) };
                _ext[ext] = st;
            }
            st.Count++;
            st.Bytes += size;
        }

        internal void AddTopFile(FileItem item)
        {
            // Used by the fast scanner: it picks the top files itself, then supplies them here.
            item.Folder.TopRefs++;
            if (_heapCount < _topCount) { _heap[_heapCount] = item; SiftUp(_heapCount++); }
            else if (item.Size > _heap[0].Size) { _heap[0].Folder.TopRefs--; _heap[0] = item; SiftDown(0); }
        }

        public void Skip(string path, string reason)
        {
            SkippedTotal++;
            if (_skipped.Count < MaxSkippedKept) _skipped.Add(new SkippedItem { Path = path, Reason = reason });
        }

        /// <summary>Copies everything into <paramref name="result"/> (merging with what is already there).</summary>
        public void Finish(ScanResult result, IEnumerable<FolderNode> roots)
        {
            foreach (var r in roots) { SortTree(r); result.Roots.Add(r); }

            var top = new List<FileItem>(result.TopFiles);
            for (int i = 0; i < _heapCount; i++) top.Add(_heap[i]);
            top.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (top.Count > _topCount) top.RemoveRange(_topCount, top.Count - _topCount);
            result.TopFiles.Clear();
            result.TopFiles.AddRange(top);

            var merged = new Dictionary<string, ExtStat>(StringComparer.Ordinal);
            foreach (var e in result.Extensions) merged[e.Extension] = e;
            foreach (var kv in _ext)
            {
                ExtStat m;
                if (merged.TryGetValue(kv.Key, out m)) { m.Count += kv.Value.Count; m.Bytes += kv.Value.Bytes; }
                else merged[kv.Key] = kv.Value;
            }
            var exts = new List<ExtStat>(merged.Values);
            exts.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            result.Extensions.Clear();
            result.Extensions.AddRange(exts);

            var cats = new CategoryStat[FileCategories.All.Length];
            for (int i = 0; i < cats.Length; i++) cats[i] = new CategoryStat { Category = (FileCategory)i };
            foreach (var e in exts) { cats[(int)e.Category].Count += e.Count; cats[(int)e.Category].Bytes += e.Bytes; }
            var catList = new List<CategoryStat>();
            foreach (var c in cats) if (c.Count > 0) catList.Add(c);
            catList.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            result.Categories.Clear();
            result.Categories.AddRange(catList);

            foreach (var s in _skipped) if (result.Skipped.Count < MaxSkippedKept) result.Skipped.Add(s);
            result.SkippedTotal += SkippedTotal;
            result.FilesSeen += FilesSeen;
            result.FilesMatched += FilesMatched;
            result.BytesMatched += BytesMatched;
            result.FoldersScanned += FoldersScanned;
        }

        private static void SortTree(FolderNode root)
        {
            var stack = new Stack<FolderNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.Children == null) continue;
                n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
                foreach (var c in n.Children) stack.Push(c);
            }
        }

        private void SiftUp(int i)
        {
            var item = _heap[i];
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_heap[p].Size <= item.Size) break;
                _heap[i] = _heap[p];
                i = p;
            }
            _heap[i] = item;
        }

        private void SiftDown(int i)
        {
            var item = _heap[i];
            int n = _heapCount;
            while (true)
            {
                int l = 2 * i + 1;
                if (l >= n) break;
                int r = l + 1;
                int c = r < n && _heap[r].Size < _heap[l].Size ? r : l;
                if (_heap[c].Size >= item.Size) break;
                _heap[i] = _heap[c];
                i = c;
            }
            _heap[i] = item;
        }
    }
}
