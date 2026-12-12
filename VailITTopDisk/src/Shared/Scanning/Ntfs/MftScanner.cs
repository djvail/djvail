using System;
using System.Collections.Generic;
using System.Threading;
using VailITTopDisk.Core;

namespace VailITTopDisk.Scanning.Ntfs
{
    /// <summary>
    /// The optional "Fast NTFS" engine. Reads the whole Master File Table of a drive once, then works
    /// out folder totals and the largest files from it. Uses more memory than the standard scan while it
    /// runs (roughly 60-100 bytes per file on the drive) but finishes a full drive in seconds.
    /// </summary>
    public sealed class MftScanner
    {
        private const int RootRecord = 5;   // NTFS always stores the root folder in record 5

        private readonly ScanBuilder _b;
        private readonly CompiledFilter _f;
        private readonly CancellationToken _ct;
        private readonly Action<string, double> _progress;

        // Per record (indexed by MFT record number)
        private int[] _parent;
        private byte[] _kind;          // 0 unused, 1 file, 2 folder
        private uint[] _attrs;
        private string[] _dirName;
        private int[] _scope;          // -2 not worked out yet, -1 outside every target, else target index
        private int[] _targetRecord;
        private readonly Dictionary<int, int> _targetOf = new Dictionary<int, int>();
        private string _volumeRoot;
        private int _n;

        public MftScanner(ScanBuilder builder, CompiledFilter filter, CancellationToken ct, Action<string, double> progress)
        {
            _b = builder; _f = filter; _ct = ct; _progress = progress;
        }

        /// <summary>
        /// Scans the volume behind <paramref name="parser"/>. <paramref name="targets"/> are display paths on
        /// that volume ("C:\" or "C:\Users"). Returns one root folder per target that was found.
        /// </summary>
        public List<FolderNode> Scan(MftParser parser, string volumeRoot, IList<string> targets)
        {
            _volumeRoot = volumeRoot.EndsWith("\\", StringComparison.Ordinal) ? volumeRoot : volumeRoot + "\\";
            _n = (int)Math.Min(parser.RecordCount, int.MaxValue - 1);
            int n = _n;
            _parent = new int[n];
            for (int i = 0; i < n; i++) _parent[i] = -1;
            _kind = new byte[n];
            _attrs = new uint[n];
            _dirName = new string[n];

            // Files that pass the name/type/date/attribute filter. Size is checked after the read,
            // because a heavily fragmented file keeps its size in a separate "extension" record.
            var fRec = new List<int>(); var fParent = new List<int>(); var fSize = new List<long>();
            var fExt = new List<int>();
            var extIds = new Dictionary<string, int>(StringComparer.Ordinal);
            var extNames = new List<string>();
            var extData = new Dictionary<int, long>();
            var extName = new Dictionary<int, MftEntry>();
            var noName = new List<MftEntry>();
            var sizeLater = new List<int>();

            Action<MftEntry> addFile = e =>
            {
                int r = e.Record;
                _parent[r] = e.Parent;
                uint at = _attrs[r];
                if (!_f.AttributesAllowed(at)) return;
                string ext = FileCategories.ExtensionOf(e.Name);
                if (!_f.NameAndDateAllowed(e.Name, ext, e.LastWriteUtc)) return;
                int id;
                if (!extIds.TryGetValue(ext, out id)) { id = extNames.Count; extNames.Add(ext); extIds[ext] = id; }
                if (!e.HasData) sizeLater.Add(fRec.Count);
                fRec.Add(r); fParent.Add(e.Parent); fSize.Add(e.HasData ? e.Size : 0); fExt.Add(id);
            };

            _progress("Reading the NTFS file table", 0);
            parser.ReadAll(e =>
            {
                if (e.Record >= n) return;
                if (e.BaseRecord >= 0)
                {
                    // An extension record: carries attributes that did not fit in the base record.
                    if (e.BaseRecord < n)
                    {
                        if (e.HasData) extData[e.BaseRecord] = e.Size;
                        if (e.HasName && !extName.ContainsKey(e.BaseRecord)) extName[e.BaseRecord] = e;
                    }
                    return;
                }
                int r = e.Record;
                uint at = e.Attributes;
                if (r < 24) at |= FileAttr.Hidden | FileAttr.System;   // NTFS's own metadata files ($MFT, $LogFile, ...)
                _attrs[r] = at;
                if (e.IsDirectory)
                {
                    _kind[r] = 2;
                    if (e.HasName) { _parent[r] = e.Parent; _dirName[r] = e.Name; }
                    else noName.Add(e);
                    return;
                }
                _kind[r] = 1;
                _b.FilesSeen++;
                if (e.HasName) addFile(e); else noName.Add(e);
            }, f => _progress("Reading the NTFS file table", f), () => _ct.IsCancellationRequested);

            if (_ct.IsCancellationRequested) return new List<FolderNode>();

            // Rare: records whose name lives in an extension record.
            foreach (var e0 in noName)
            {
                MftEntry x;
                if (!extName.TryGetValue(e0.Record, out x)) continue;
                var e = e0;
                e.Name = x.Name; e.Parent = x.Parent; e.HasName = true;
                if (e.IsDirectory) { _parent[e.Record] = e.Parent; _dirName[e.Record] = e.Name; }
                else addFile(e);
            }
            foreach (int i in sizeLater)
            {
                long s;
                if (extData.TryGetValue(fRec[i], out s)) fSize[i] = s;
            }
            extData = null; extName = null; noName = null;

            _progress("Adding up folders", 0);

            // Find each target folder in the table.
            var roots = new List<FolderNode>();
            var rootList = new List<int>();
            _targetRecord = new int[targets.Count];
            for (int t = 0; t < targets.Count; t++)
            {
                int rec = FindFolder(targets[t]);
                _targetRecord[t] = rec;
                var root = _b.CreateRoot(targets[t], '\\');
                roots.Add(root);
                if (rec < 0) { _b.Skip(targets[t], "Folder not found in the NTFS file table"); continue; }
                if (!_targetOf.ContainsKey(rec)) _targetOf[rec] = t;
            }

            _scope = new int[n];
            for (int i = 0; i < n; i++) _scope[i] = -2;

            var total = new long[n];
            var count = new long[n];
            var inScope = new List<int>();
            for (int i = 0; i < fRec.Count; i++)
            {
                long size = fSize[i];
                if (!_f.SizeAllowed(size)) continue;
                int d = fParent[i];
                if (d < 0 || d >= n || _kind[d] != 2) continue;
                int s = Scope(d);
                if (s < 0) continue;
                inScope.Add(i);
                _b.FilesMatched++;
                _b.BytesMatched += size;
                _b.CountExtension(extNames[fExt[i]], size);
                int x = d, guard = 0;
                while (x >= 0 && x < n && guard++ < 4096)
                {
                    total[x] += size;
                    count[x]++;
                    if (x == _targetRecord[s]) break;
                    x = _parent[x];
                }
                if ((i & 0xFFFF) == 0)
                {
                    if (_ct.IsCancellationRequested) break;
                    _progress("Adding up folders", (double)i / fRec.Count);
                }
            }

            // Build the kept part of the folder tree.
            var nodes = new Dictionary<int, FolderNode>();
            for (int t = 0; t < roots.Count; t++)
            {
                int rec = _targetRecord[t];
                if (rec < 0 || _targetOf[rec] != t) continue;
                nodes[rec] = roots[t];
                roots[t].Size = total[rec];
                roots[t].FileCount = count[rec];
            }
            long keep = Math.Max(1, _b.KeepBytes);
            for (int d = 0; d < n; d++)
            {
                if (_kind[d] != 2) continue;
                if (Scope(d) < 0) continue;
                _b.FoldersScanned++;
                if (total[d] >= keep) Node(d, nodes, total, count);
            }

            // The largest files: sort the matches by size and read the names of the top ones again.
            int topN = Math.Min(inScope.Count, _b.TopCount);
            var keys = new long[inScope.Count];
            var idx = inScope.ToArray();
            for (int i = 0; i < idx.Length; i++) keys[i] = -fSize[idx[i]];
            Array.Sort(keys, idx);
            var top = new int[topN];
            Array.Copy(idx, top, topN);
            Array.Sort(top, (a, c) => fRec[a].CompareTo(fRec[c]));   // read in disk order
            var scratch = new byte[Math.Max(parser.RecordSize, parser.BytesPerSector)];
            for (int k = 0; k < top.Length; k++)
            {
                int i = top[k];
                MftEntry e;
                string name = null;
                if (parser.ReadRecord(fRec[i], scratch, out e) && e.HasName) name = e.Name;
                if (name == null) name = "(record " + fRec[i] + ")";
                var folder = Node(fParent[i], nodes, total, count);
                if (folder == null) continue;
                // Standard information was read in pass 1 but not kept; read it from this record.
                _b.AddTopFile(new FileItem
                {
                    Name = name,
                    Folder = folder,
                    Size = fSize[i],
                    Modified = Fmt.FromFileTime(e.LastWriteUtc),
                    Attributes = _attrs[fRec[i]],
                    Extension = extNames[fExt[i]],
                    Category = FileCategories.Of(extNames[fExt[i]])
                });
                if ((k & 63) == 0) _progress("Reading names of the largest files", (double)k / top.Length);
            }

            // Bytes held directly in each kept folder.
            foreach (int i in inScope)
            {
                FolderNode node;
                if (nodes.TryGetValue(fParent[i], out node)) { node.DirectSize += fSize[i]; node.DirectCount++; }
            }
            return roots;
        }

        private FolderNode Node(int d, Dictionary<int, FolderNode> nodes, long[] total, long[] count)
        {
            FolderNode existing;
            if (nodes.TryGetValue(d, out existing)) return existing;
            if (d < 0 || d >= _n || Scope(d) < 0) return null;
            // Walk up to the nearest folder already in the tree, then create the chain downwards.
            var chain = new List<int>();
            int x = d;
            while (!nodes.TryGetValue(x, out existing))
            {
                chain.Add(x);
                x = _parent[x];
                if (x < 0 || x >= _n || chain.Count > 4096) return null;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                int r = chain[i];
                var node = _b.CreateChild(existing, _dirName[r] ?? "?");
                node.Size = total[r];
                node.FileCount = count[r];
                _b.AttachKept(node);
                nodes[r] = node;
                existing = node;
            }
            return existing;
        }

        private readonly List<int> _chain = new List<int>();

        /// <summary>Which target (if any) a folder belongs to, honouring hidden/system and exclude settings.</summary>
        private int Scope(int d)
        {
            if (_scope[d] != -2) return _scope[d];
            _chain.Clear();
            int x = d;
            int above = -1;
            while (true)
            {
                if (x < 0 || x >= _n || _kind[x] != 2 || _chain.Count > 4096) { above = -1; break; }
                if (_scope[x] != -2) { above = _scope[x]; break; }
                _chain.Add(x);
                if (_targetOf.ContainsKey(x) || x == RootRecord) { above = -1; break; }
                int p = _parent[x];
                if (p == x) { above = -1; break; }
                x = p;
            }
            for (int i = _chain.Count - 1; i >= 0; i--)
            {
                int r = _chain[i];
                int t;
                int s;
                if (_targetOf.TryGetValue(r, out t)) s = t;
                else if (r == RootRecord || above < 0) s = -1;
                else if (!_f.FolderAttributesAllowed(_attrs[r])) s = -1;
                else if (_f.HasFolderExclusions && _f.FolderExcluded(_dirName[r] ?? "", PathOf(r))) s = -1;
                else s = above;
                _scope[r] = s;
                above = s;
            }
            return _scope[d];
        }

        private string PathOf(int d)
        {
            var parts = new List<string>();
            int x = d;
            while (x != RootRecord && x >= 0 && x < _n && parts.Count < 4096)
            {
                parts.Add(_dirName[x] ?? "?");
                x = _parent[x];
            }
            parts.Reverse();
            return _volumeRoot + string.Join("\\", parts.ToArray());
        }

        private int FindFolder(string path)
        {
            string rest = path.Length > _volumeRoot.Length ? path.Substring(_volumeRoot.Length) : "";
            int cur = RootRecord;
            foreach (var part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int found = -1;
                for (int d = 0; d < _n; d++)
                {
                    if (_kind[d] == 2 && _parent[d] == cur && d != cur &&
                        string.Equals(_dirName[d], part, StringComparison.OrdinalIgnoreCase)) { found = d; break; }
                }
                if (found < 0) return -1;
                cur = found;
            }
            return cur;
        }
    }
}
