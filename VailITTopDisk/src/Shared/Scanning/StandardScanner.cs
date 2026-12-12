using System;
using System.Collections.Generic;
using System.Threading;
using VailITTopDisk.Core;

namespace VailITTopDisk.Scanning
{
    /// <summary>
    /// The default scan engine: walks the folders one by one with the normal file API.
    /// Works on every drive type (NTFS, FAT, exFAT, ReFS, network shares) and needs no special rights.
    /// Uses an explicit stack instead of recursion, so very deep folder trees cannot overflow it.
    /// </summary>
    public sealed class StandardScanner
    {
        public const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003; // junctions and mounted volumes
        public const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;

        private sealed class Frame
        {
            public FolderNode Node;
            public string Path;
            public string LinkTarget;
            public readonly List<RawEntry> SubDirs = new List<RawEntry>();
            public int Next;
        }

        private readonly IDirectoryLister _lister;
        private readonly ScanBuilder _b;
        private readonly CompiledFilter _f;
        private readonly CancellationToken _ct;
        private readonly Action<string> _onFolder;
        private readonly List<RawEntry> _buffer = new List<RawEntry>(256);
        private readonly HashSet<string> _visitedLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <param name="onFolder">Called for every folder entered (the caller throttles progress updates).</param>
        public StandardScanner(IDirectoryLister lister, ScanBuilder builder, CompiledFilter filter, CancellationToken ct, Action<string> onFolder)
        {
            _lister = lister; _b = builder; _f = filter; _ct = ct; _onFolder = onFolder;
        }

        /// <summary>True for junctions and folder symbolic links (not for OneDrive or deduplicated folders).</summary>
        public static bool IsLink(RawEntry e)
        {
            return (e.Attributes & FileAttr.ReparsePoint) != 0 &&
                   (e.ReparseTag == IO_REPARSE_TAG_MOUNT_POINT || e.ReparseTag == IO_REPARSE_TAG_SYMLINK || e.ReparseTag == 0);
        }

        /// <summary>Scans <paramref name="root"/> (already created by the builder) and everything below it.</summary>
        public void Scan(FolderNode root, string path)
        {
            var stack = new Stack<Frame>();
            var first = new Frame { Node = root, Path = path };
            string err = ListInto(first);
            if (err != null)
            {
                _b.Skip(path, err);
                _b.CompleteFolder(root);
                return;
            }
            stack.Push(first);

            while (stack.Count > 0)
            {
                if (_ct.IsCancellationRequested) break;
                var top = stack.Peek();
                if (top.Next < top.SubDirs.Count)
                {
                    var sub = top.SubDirs[top.Next++];
                    string childPath = Join(top.Path, sub.Name);

                    string linkTarget = null;
                    if (IsLink(sub))
                    {
                        if (!_f.FollowReparsePoints) continue;
                        linkTarget = _lister.ResolveLink(childPath);
                        if (linkTarget == null || !_visitedLinks.Add(linkTarget) || LoopsBack(stack, linkTarget))
                        {
                            _b.Skip(childPath, "Link not followed (loop or unreachable target)");
                            continue;
                        }
                    }

                    var child = _b.CreateChild(top.Node, sub.Name);
                    var frame = new Frame { Node = child, Path = childPath, LinkTarget = linkTarget };
                    string e = ListInto(frame);
                    if (e != null)
                    {
                        _b.Skip(childPath, e);
                        _b.CompleteFolder(child);
                        continue;
                    }
                    stack.Push(frame);
                }
                else
                {
                    stack.Pop();
                    _b.CompleteFolder(top.Node);
                }
            }

            // Cancelled: close the folders still open so the partial totals add up.
            while (stack.Count > 0) _b.CompleteFolder(stack.Pop().Node);
        }

        private string Join(string parent, string name)
        {
            char sep = _lister.Separator;
            return parent.Length > 0 && parent[parent.Length - 1] == sep ? parent + name : parent + sep + name;
        }

        private static bool LoopsBack(Stack<Frame> stack, string target)
        {
            foreach (var f in stack)
            {
                string p = f.LinkTarget ?? f.Path;
                if (p.StartsWith(target, StringComparison.OrdinalIgnoreCase) &&
                    (p.Length == target.Length || p[target.Length] == '\\' || target.EndsWith("\\", StringComparison.Ordinal)))
                    return true;
            }
            return false;
        }

        private string ListInto(Frame frame)
        {
            _onFolder(frame.Path);
            string err = _lister.List(frame.Path, _buffer);
            if (err != null) return err;

            var node = frame.Node;
            for (int i = 0; i < _buffer.Count; i++)
            {
                var e = _buffer[i];
                if (e.IsDirectory)
                {
                    if (!_f.FolderAttributesAllowed(e.Attributes)) continue;
                    if (_f.HasFolderExclusions && _f.FolderExcluded(e.Name, Join(frame.Path, e.Name))) continue;
                    frame.SubDirs.Add(e);
                }
                else
                {
                    _b.FilesSeen++;
                    string ext = FileCategories.ExtensionOf(e.Name);
                    if (_f.FileMatches(e.Name, ext, e.Size, e.LastWriteUtc, e.Attributes))
                        _b.AddFile(node, e.Name, ext, e.Size, e.LastWriteUtc, e.Attributes);
                }
            }
            return null;
        }
    }
}
