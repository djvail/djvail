using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting;

namespace VailITTopDisk.UI
{
    // The result views: list of files, folder tree, file types, map, folders not read, overview text.
    public sealed partial class MainForm
    {
        private List<FileItem> _fileView = new List<FileItem>();
        private int _sortColumn = 1;
        private bool _sortDescending = true;
        private MapNode _folderMap, _fileMap;

        private void ShowResult(ScanResult r)
        {
            _result = r;
            _tbExport.Enabled = _miExport.Enabled = true;

            _fileView = new List<FileItem>(r.TopFiles);
            SortFiles();

            FillTree(r);
            FillTypes(r);
            FillSkipped(r);
            _pgSkipped.Text = r.SkippedTotal > 0 ? "Not read (" + Fmt.Count(r.SkippedTotal) + ")" : "Not read";

            _folderMap = MapBuilder.FolderMap(r, 1500, 0.0005);
            _fileMap = MapBuilder.FileMap(r, 500);
            ShowMap();
            _overview.Text = OverviewText(r);
            _tabs.SelectedTab = _pgMap;

            string s = (r.Cancelled ? "Stopped early. " : "Done. ") + Fmt.Count(r.FilesMatched) + " matching files, " + Fmt.Size(r.BytesMatched) +
                       ", in " + Fmt.Duration(r.Duration) + " (" + r.EngineUsed + ").";
            if (r.SkippedTotal > 0) s += "  " + Fmt.Count(r.SkippedTotal) + " folders could not be read.";
            if (r.Notes.Count > 0) s += "  " + r.Notes[0];
            SetStatus(s);
            UpdateMemory();
        }

        private void ShowMap()
        {
            _map.Root = _mapFiles.Checked ? _fileMap : _folderMap;
        }

        // ---------------------------------------------------------------- overview

        private string OverviewText(ScanResult r)
        {
            var nl = Environment.NewLine;
            var sb = new StringBuilder();
            var m = new ReportModel(r, 10, AppInfo.Version);
            sb.Append(r.IsDemo ? "DEMO DATA (a made-up PC)" + nl + nl : "");
            sb.Append("Scanned: ").Append(m.TargetText).Append(nl);
            sb.Append("Matching files: ").Append(Fmt.Count(r.FilesMatched)).Append("  (").Append(Fmt.Size(r.BytesMatched)).Append(")").Append(nl);
            sb.Append("Files looked at: ").Append(Fmt.Count(r.FilesSeen)).Append("    Folders: ").Append(Fmt.Count(r.FoldersScanned)).Append(nl);
            sb.Append("Time: ").Append(Fmt.Duration(r.Duration)).Append("    Engine: ").Append(r.EngineUsed);
            if (r.PeakMemoryBytes > 0) sb.Append("    Peak memory: ").Append(Fmt.Size(r.PeakMemoryBytes));
            sb.Append(nl);
            if (r.Cancelled) sb.Append(nl).Append("The scan was stopped early, so totals are partial.").Append(nl);
            foreach (var n in r.Notes) sb.Append(nl).Append(n).Append(nl);

            foreach (var d in r.Drives)
                sb.Append(nl).Append("Drive ").Append(d.Name).Append("  ").Append(d.Label).Append(": ")
                  .Append(Fmt.Size(d.UsedBytes)).Append(" used, ").Append(Fmt.Size(d.FreeBytes)).Append(" free of ").Append(Fmt.Size(d.TotalBytes)).Append(nl);

            sb.Append(nl).Append("Space by file type").Append(nl);
            foreach (var c in r.Categories)
                sb.Append("   ").Append(c.Name.PadRight(30)).Append(Fmt.Size(c.Bytes).PadLeft(10)).Append("   ").Append(Fmt.Percent(m.Share(c.Bytes))).Append(nl);

            sb.Append(nl).Append("Largest files").Append(nl);
            for (int i = 0; i < Math.Min(10, r.TopFiles.Count); i++)
            {
                var f = r.TopFiles[i];
                sb.Append("   ").Append(Fmt.Size(f.Size).PadLeft(10)).Append("   ").Append(f.FullPath).Append(nl);
            }
            sb.Append(nl).Append("Largest folders").Append(nl);
            foreach (var f in ReportModel.LargestFolders(r, 10))
                sb.Append("   ").Append(Fmt.Size(f.Size).PadLeft(10)).Append("   ").Append(f.FullPath).Append(nl);

            sb.Append(nl).Append("Filters:").Append(nl);
            foreach (var f in m.Filters) sb.Append("   ").Append(f).Append(nl);
            return sb.ToString();
        }

        // ---------------------------------------------------------------- files list (virtual)

        private void OnRetrieveItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= _fileView.Count) { e.Item = new ListViewItem(""); return; }
            var f = _fileView[e.ItemIndex];
            long total = _result != null ? Math.Max(1, _result.BytesMatched) : 1;
            var item = new ListViewItem(f.Name, (int)f.Category);
            item.SubItems.Add(Fmt.Size(f.Size));
            item.SubItems.Add(Fmt.Percent((double)f.Size / total));
            item.SubItems.Add(Fmt.Date(f.Modified));
            string type = FileCategories.Info(f.Category).Name;
            if (f.IsHidden || f.IsSystem) type += f.IsSystem ? " (system)" : " (hidden)";
            item.SubItems.Add(type);
            item.SubItems.Add(f.FolderPath);
            e.Item = item;
        }

        private void OnFileColumnClick(object sender, ColumnClickEventArgs e)
        {
            int col = e.Column == 2 ? 1 : e.Column;   // "Share" sorts like Size
            if (col == _sortColumn) _sortDescending = !_sortDescending;
            else { _sortColumn = col; _sortDescending = col == 1 || col == 3; }
            SortFiles();
        }

        private void SortFiles()
        {
            Comparison<FileItem> cmp;
            switch (_sortColumn)
            {
                case 0: cmp = (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); break;
                case 3: cmp = (a, b) => a.Modified.CompareTo(b.Modified); break;
                case 4: cmp = (a, b) => a.Category != b.Category ? a.Category.CompareTo(b.Category) : b.Size.CompareTo(a.Size); break;
                case 5: cmp = (a, b) => string.Compare(a.FolderPath, b.FolderPath, StringComparison.CurrentCultureIgnoreCase); break;
                default: cmp = (a, b) => a.Size.CompareTo(b.Size); break;
            }
            if (_sortDescending) { var inner = cmp; cmp = (a, b) => inner(b, a); }
            _fileView.Sort(cmp);
            _list.VirtualListSize = _fileView.Count;
            _list.Invalidate();
        }

        private List<FileItem> SelectedFiles()
        {
            var list = new List<FileItem>();
            foreach (int i in _list.SelectedIndices) if (i >= 0 && i < _fileView.Count) list.Add(_fileView[i]);
            return list;
        }

        private void OnListKey(object sender, KeyEventArgs e)
        {
            var sel = SelectedFiles();
            if (sel.Count == 0) return;
            if (e.KeyCode == Keys.Enter) { AppInfo.ShowInExplorer(sel[0].FullPath); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.C) { CopyPaths(sel); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete && FileActions.CanRecycle(_s))
            {
                var gone = e.Shift && FileActions.CanDeleteOrMove(_s) ? FileActions.DeletePermanently(this, sel, _s) : FileActions.Recycle(this, sel, _s);
                AfterAction(gone, e.Shift ? "Deleted" : "Moved to the Recycle Bin:");
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.A)
            {
                for (int i = 0; i < _fileView.Count; i++) _list.SelectedIndices.Add(i);
                e.Handled = true;
            }
        }

        private static void CopyPaths(IList<FileItem> files)
        {
            var sb = new StringBuilder();
            foreach (var f in files) sb.AppendLine(f.FullPath);
            try { Clipboard.SetText(sb.ToString().TrimEnd()); } catch { }
        }

        // ---------------------------------------------------------------- context menus

        private void ShowFileMenu(List<FileItem> files, Control owner, Point at)
        {
            if (files.Count == 0) return;
            var menu = new ContextMenuStrip();
            var first = files[0];
            menu.Items.Add("Open containing folder", null, (o, e) => AppInfo.ShowInExplorer(first.FullPath)).Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add(files.Count == 1 ? "Copy path" : "Copy " + files.Count + " paths", null, (o, e) => CopyPaths(files));
            menu.Items.Add("Copy name", null, (o, e) => { try { Clipboard.SetText(first.Name); } catch { } });
            menu.Items.Add("Properties", null, (o, e) => FileActions.ShowProperties(this, first.FullPath));
            menu.Items.Add("Show in map", null, (o, e) => ShowInMap(first.Folder));

            menu.Items.Add(new ToolStripSeparator());
            if (_s.Actions == ActionMode.ReadOnly)
            {
                menu.Items.Add(new ToolStripMenuItem("Read-only mode: file actions are off (Settings > File actions)") { Enabled = false });
            }
            else
            {
                string what = files.Count == 1 ? "" : " (" + files.Count + " files)";
                menu.Items.Add("Move to Recycle Bin" + what, null, (o, e) => AfterAction(FileActions.Recycle(this, files, _s), "Moved to the Recycle Bin:"));
                if (FileActions.CanDeleteOrMove(_s))
                {
                    menu.Items.Add("Move to..." + what, null, (o, e) => AfterAction(FileActions.MoveTo(this, files, _s), "Moved"));
                    menu.Items.Add("Delete permanently..." + what, null, (o, e) => AfterAction(FileActions.DeletePermanently(this, files, _s), "Deleted"));
                }
                if (files.Count == 1)
                {
                    string why = FileActions.ProtectionReason(first, _s);
                    if (why != null) menu.Items.Add(new ToolStripMenuItem("Protected: " + (why.Length > 70 ? why.Substring(0, 70) + "…" : why)) { Enabled = false });
                }
            }
            menu.Closed += (o, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(owner, at);
        }

        private void ShowFolderMenu(FolderNode folder, Control owner, Point at)
        {
            var menu = new ContextMenuStrip();
            string path = folder.FullPath;
            menu.Items.Add("Open folder", null, (o, e) => AppInfo.ShowInExplorer(path)).Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add("Copy path", null, (o, e) => { try { Clipboard.SetText(path); } catch { } });
            menu.Items.Add("Properties", null, (o, e) => FileActions.ShowProperties(this, path));
            menu.Items.Add("Show in map", null, (o, e) => ShowInMap(folder));
            menu.Items.Add("Scan only this folder next time", null, (o, e) =>
            {
                for (int i = 0; i < _drives.Items.Count; i++) _drives.SetItemChecked(i, false);
                _folders.Items.Clear();
                _folders.Items.Add(path);
                SetStatus("Next scan: " + path + ". Click Scan to start.");
            });
            menu.Closed += (o, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(owner, at);
        }

        private void OnMapContext(object sender, MapNodeEventArgs e)
        {
            var n = e.Node;
            if (n == null)
            {
                if (_map.CanGoUp) _map.GoUp();
                return;
            }
            if (n.File != null) { ShowFileMenu(new List<FileItem> { n.File }, _map, e.Location); return; }
            if (n.Folder != null) { ShowFolderMenu(n.Folder, _map, e.Location); return; }
            if (n.Kind == MapNodeKind.OtherFiles && !string.IsNullOrEmpty(n.Path))
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("Open folder", null, (o, a) => AppInfo.ShowInExplorer(n.Path));
                if (_map.CanGoUp) menu.Items.Add("Zoom out", null, (o, a) => _map.GoUp());
                menu.Closed += (o, a) => BeginInvoke(new Action(menu.Dispose));
                menu.Show(_map, e.Location);
            }
            else if (_map.CanGoUp) _map.GoUp();
        }

        /// <summary>Opens the Map tab zoomed to the folder (or the nearest shown parent).</summary>
        private void ShowInMap(FolderNode folder)
        {
            if (_folderMap == null || folder == null) return;
            _mapFolders.Checked = true;
            ShowMap();
            var chain = new List<FolderNode>();
            for (var f = folder; f != null; f = f.Parent) chain.Insert(0, f);
            MapNode node = _folderMap;
            foreach (var f in chain)
            {
                MapNode next = null;
                if (node.Folder == f) continue;
                foreach (var c in node.Children) if (c.Folder == f) { next = c; break; }
                if (next == null) break;
                node = next;
            }
            // Zoom to the folder's parent box so the folder itself is visible with context.
            _map.Current = node.Children.Count > 0 ? node : (node.Parent ?? node);
            _tabs.SelectedTab = _pgMap;
        }

        /// <summary>After files are recycled/deleted/moved: drop them from the views.</summary>
        private void AfterAction(List<FileItem> gone, string verb)
        {
            if (gone == null || gone.Count == 0 || _result == null) return;
            var set = new HashSet<FileItem>(gone);
            long bytes = 0;
            foreach (var f in gone) bytes += f.Size;
            _result.TopFiles.RemoveAll(set.Contains);
            _fileView.RemoveAll(set.Contains);
            _list.SelectedIndices.Clear();
            _list.VirtualListSize = _fileView.Count;
            _list.Invalidate();
            _folderMap = MapBuilder.FolderMap(_result, 1500, 0.0005);
            _fileMap = MapBuilder.FileMap(_result, 500);
            ShowMap();
            SetStatus(verb + " " + (gone.Count == 1 ? gone[0].Name : gone.Count + " files") + " (" + Fmt.Size(bytes) + "). Folder totals update on the next scan.");
        }

        // ---------------------------------------------------------------- folder tree

        private void FillTree(ScanResult r)
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            foreach (var root in r.Roots)
            {
                var n = TreeNodeFor(root, r.BytesMatched);
                _tree.Nodes.Add(n);
            }
            if (_tree.Nodes.Count == 1) _tree.Nodes[0].Expand();
            _tree.EndUpdate();
        }

        private static TreeNode TreeNodeFor(FolderNode f, long total)
        {
            string text = f.DisplayName + "     " + Fmt.Size(f.Size) + "  ·  " + Fmt.Percent(total > 0 ? (double)f.Size / total : 0) +
                          "  ·  " + Fmt.Count(f.FileCount) + " files";
            var n = new TreeNode(text) { Tag = f };
            if (f.Children != null && f.Children.Count > 0) n.Nodes.Add(new TreeNode("...") { Tag = null });   // expanded on demand
            return n;
        }

        private void OnTreeExpand(object sender, TreeViewCancelEventArgs e)
        {
            var f = e.Node.Tag as FolderNode;
            if (f == null || e.Node.Nodes.Count != 1 || e.Node.Nodes[0].Tag != null) return;
            _tree.BeginUpdate();
            e.Node.Nodes.Clear();
            long total = _result != null ? _result.BytesMatched : 0;
            foreach (var c in f.Children) e.Node.Nodes.Add(TreeNodeFor(c, total));
            long rest = f.Size;
            foreach (var c in f.Children) rest -= c.Size;
            if (rest > 0) e.Node.Nodes.Add(new TreeNode("(files here and smaller folders)     " + Fmt.Size(rest)) { ForeColor = Color.DimGray });
            _tree.EndUpdate();
        }

        // ---------------------------------------------------------------- types & skipped

        private void FillTypes(ScanResult r)
        {
            _types.BeginUpdate();
            _types.Items.Clear();
            _types.Groups.Clear();
            var groups = new Dictionary<FileCategory, ListViewGroup>();
            foreach (var c in r.Categories)
            {
                var g = new ListViewGroup(c.Name + "  —  " + Fmt.Size(c.Bytes) + "  (" + Fmt.Percent((double)c.Bytes / Math.Max(1, r.BytesMatched)) + ", " + Fmt.Count(c.Count) + " files)");
                groups[c.Category] = g;
                _types.Groups.Add(g);
            }
            int shown = 0;
            foreach (var e in r.Extensions)
            {
                if (shown++ >= 2000) break;
                var item = new ListViewItem(e.Extension.Length == 0 ? "(no extension)" : "." + e.Extension, (int)e.Category) { Tag = e };
                item.SubItems.Add(Fmt.Count(e.Count));
                item.SubItems.Add(Fmt.Size(e.Bytes));
                item.SubItems.Add(Fmt.Percent((double)e.Bytes / Math.Max(1, r.BytesMatched)));
                ListViewGroup grp;
                if (groups.TryGetValue(e.Category, out grp)) item.Group = grp;
                _types.Items.Add(item);
            }
            _types.EndUpdate();
        }

        private void FillSkipped(ScanResult r)
        {
            _skipped.BeginUpdate();
            _skipped.Items.Clear();
            foreach (var s in r.Skipped)
            {
                var item = new ListViewItem(s.Path);
                item.SubItems.Add(s.Reason);
                _skipped.Items.Add(item);
            }
            if (r.SkippedTotal > r.Skipped.Count)
                _skipped.Items.Add(new ListViewItem("... and " + Fmt.Count(r.SkippedTotal - r.Skipped.Count) + " more") { ForeColor = Color.DimGray });
            _skipped.EndUpdate();
        }
    }
}
