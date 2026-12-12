using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting;
using VailITTopDisk.Scanning;
using VailITTopDisk.Scanning.Ntfs;

namespace VailITTopDisk.UI
{
    /// <summary>
    /// The main window: filters on the left, results on the right (list, folder tree, types, map),
    /// status bar at the bottom. Nothing runs in the background except a scan you start.
    /// </summary>
    public sealed partial class MainForm : Form
    {
        private readonly AppSettings _s;
        private ScanResult _result;
        private CancellationTokenSource _cts;
        private bool _scanning;

        // ---- menu & toolbar
        private readonly ToolStripButton _tbScan = new ToolStripButton("\u25B6  Scan") { ToolTipText = "Scan the ticked drives and folders (F5)" };
        private readonly ToolStripButton _tbStop = new ToolStripButton("\u25A0  Stop") { Enabled = false, ToolTipText = "Stop the scan and keep what was found (Esc)" };
        private readonly ToolStripButton _tbExport = new ToolStripButton("Export report...") { Enabled = false, ToolTipText = "Save HTML, PDF, Excel or CSV reports (Ctrl+E)" };
        private readonly ToolStripButton _tbSettings = new ToolStripButton("Settings...");
        private readonly ToolStripButton _tbAdmin = new ToolStripButton("Run as administrator") { ToolTipText = "Restart with administrator rights to read protected folders and use the fast NTFS scan" };
        private ToolStripMenuItem _miScan, _miStop, _miExport;

        // ---- filter panel
        private readonly CheckedListBox _drives = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Height = 110, Dock = DockStyle.Fill };
        private readonly ListBox _folders = new ListBox { IntegralHeight = false, Height = 70, Dock = DockStyle.Fill, HorizontalScrollbar = true, SelectionMode = SelectionMode.MultiExtended };
        private readonly ComboBox _typePreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly TextBox _include = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _exclude = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _names = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _minSize = new TextBox { Dock = DockStyle.Fill };
        private readonly ComboBox _date = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly TextBox _excludeFolders = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 60, AcceptsReturn = true };
        private readonly Button _scanButton = new Button { Text = "Scan", Dock = DockStyle.Fill, Height = 34 };
        private readonly ToolTip _tips = new ToolTip { AutoPopDelay = 15000 };

        // ---- results
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly TextBox _overview = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
        private readonly ListView _list = new ListView { Dock = DockStyle.Fill, View = View.Details, VirtualMode = true, FullRowSelect = true, HideSelection = false };
        private readonly TreeView _tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ShowLines = true };
        private readonly ListView _types = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        private readonly ListView _skipped = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
        private readonly TreemapControl _map = new TreemapControl { Dock = DockStyle.Fill };
        private readonly Button _mapUp = new Button { Text = "\u2191 Up", AutoSize = true, Enabled = false };
        private readonly RadioButton _mapFolders = new RadioButton { Text = "Folders", AutoSize = true, Checked = true };
        private readonly RadioButton _mapFiles = new RadioButton { Text = "Largest files by type", AutoSize = true };
        private readonly Label _mapPath = new Label { AutoSize = true, Padding = new Padding(8, 6, 0, 0) };
        private readonly ImageList _swatches = new ImageList { ColorDepth = ColorDepth.Depth24Bit };
        private TabPage _pgOverview, _pgFiles, _pgFolders, _pgTypes, _pgMap, _pgSkipped;

        // ---- status bar
        private readonly ToolStripStatusLabel _status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ToolStripProgressBar _progress = new ToolStripProgressBar { Style = ProgressBarStyle.Marquee, Visible = false, Width = 140 };
        private readonly ToolStripStatusLabel _memory = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _elevation = new ToolStripStatusLabel();

        private static readonly string[] DatePresets =
        {
            "Any time", "Not changed in 30 days", "Not changed in 90 days", "Not changed in 1 year", "Not changed in 2 years",
            "Changed in the last 7 days", "Changed in the last 30 days"
        };

        public MainForm()
        {
            _s = AppInfo.Store.Load();
            _s.Normalise();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = AppInfo.Name + (AppInfo.IsAdministrator ? "  (Administrator)" : "");
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            MinimumSize = new Size(900, 560);
            Size = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            AllowDrop = true;

            BuildMenuAndToolbar();
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6 };
            split.Panel1.Controls.Add(BuildFilterPanel());
            split.Panel2.Controls.Add(BuildResults());
            Controls.Add(split);
            Controls.SetChildIndex(split, 0);
            var statusStrip = new StatusStrip();
            statusStrip.Items.AddRange(new ToolStripItem[] { _status, _progress, _memory, _elevation });
            Controls.Add(statusStrip);

            ResumeLayout(false);
            PerformLayout();

            Load += (o, e) =>
            {
                split.SplitterDistance = LogicalToDeviceUnits(310);
                RestoreWindow();
            };
            Shown += (o, e) =>
            {
                RefreshDrives(); ApplySettingsToFilters(); ShowWelcome(); UpdateMemory();
                // "VailITTopDisk.exe /demo" opens with the demo data loaded (handy for a first look or screenshots).
                foreach (var a in Environment.GetCommandLineArgs())
                    if (a.Equals("/demo", StringComparison.OrdinalIgnoreCase) || a.Equals("--demo", StringComparison.OrdinalIgnoreCase)) LoadDemo();
            };
            FormClosing += OnClosing;
            KeyDown += OnKey;
            DragEnter += (o, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Link; };
            DragDrop += (o, e) =>
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null) return;
                foreach (var p in paths) if (Directory.Exists(p) && !_folders.Items.Contains(p)) _folders.Items.Add(p);
            };

            _elevation.Text = AppInfo.IsAdministrator ? "Administrator" : "Standard user";
            _tbAdmin.Visible = !AppInfo.IsAdministrator;
            try { _tbAdmin.Image = SystemIcons.Shield.ToBitmap(); } catch { }
        }

        // ================================================================ layout

        private void BuildMenuAndToolbar()
        {
            var menu = new MenuStrip();
            var file = new ToolStripMenuItem("&File");
            _miScan = new ToolStripMenuItem("&Scan", null, (o, e) => StartScan(), Keys.F5);
            _miStop = new ToolStripMenuItem("S&top scan", null, (o, e) => StopScan()) { Enabled = false, ShortcutKeyDisplayString = "Esc" };
            _miExport = new ToolStripMenuItem("&Export report...", null, (o, e) => ExportReport(), Keys.Control | Keys.E) { Enabled = false };
            file.DropDownItems.Add(_miScan);
            file.DropDownItems.Add(_miStop);
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(_miExport);
            file.DropDownItems.Add(new ToolStripMenuItem("Load &demo data", null, (o, e) => LoadDemo()));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (o, e) => Close()));
            var tools = new ToolStripMenuItem("&Tools");
            tools.DropDownItems.Add(new ToolStripMenuItem("&Settings...", null, (o, e) => ShowSettings()));
            if (!AppInfo.IsAdministrator) tools.DropDownItems.Add(new ToolStripMenuItem("Restart as &administrator", null, (o, e) => RestartElevated()));
            tools.DropDownItems.Add(new ToolStripMenuItem("Open &reports folder", null, (o, e) =>
            {
                string f = string.IsNullOrEmpty(_s.ReportFolder) ? AppInfo.DefaultReportFolder : _s.ReportFolder;
                Directory.CreateDirectory(f);
                AppInfo.Open(f);
            }));
            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add(new ToolStripMenuItem("&About VailITTopDisk", null, (o, e) => ShowAbout()));
            menu.Items.AddRange(new ToolStripItem[] { file, tools, help });

            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
            _tbScan.Click += (o, e) => StartScan();
            _tbStop.Click += (o, e) => StopScan();
            _tbExport.Click += (o, e) => ExportReport();
            _tbSettings.Click += (o, e) => ShowSettings();
            _tbAdmin.Click += (o, e) => RestartElevated();
            _tbAdmin.Alignment = ToolStripItemAlignment.Right;
            bar.Items.AddRange(new ToolStripItem[] { _tbScan, _tbStop, new ToolStripSeparator(), _tbExport, new ToolStripSeparator(), _tbSettings, _tbAdmin });

            Controls.Add(bar);
            Controls.Add(menu);
            MainMenuStrip = menu;
        }

        private Control BuildFilterPanel()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true, Padding = new Padding(8, 6, 8, 6) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Action<string, string> heading = (text, tip) =>
            {
                var l = new Label { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 10, 0, 3) };
                if (tip != null) _tips.SetToolTip(l, tip);
                t.Controls.Add(l);
            };

            heading("Drives", "Tick the drives to scan.");
            t.Controls.Add(_drives);
            var refresh = new LinkLabel { Text = "Refresh drive list", AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            refresh.LinkClicked += (o, e) => RefreshDrives();
            t.Controls.Add(refresh);

            heading("Folders", "Scan particular folders as well as (or instead of) whole drives. You can also drop folders onto the window.");
            t.Controls.Add(_folders);
            var fbtn = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
            var add = new Button { Text = "Add folder...", AutoSize = true };
            var remove = new Button { Text = "Remove", AutoSize = true };
            add.Click += (o, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "Folder to scan", ShowNewFolderButton = false })
                    if (d.ShowDialog(this) == DialogResult.OK && !_folders.Items.Contains(d.SelectedPath)) _folders.Items.Add(d.SelectedPath);
            };
            remove.Click += (o, e) => { var sel = new List<object>(); foreach (var i in _folders.SelectedItems) sel.Add(i); foreach (var i in sel) _folders.Items.Remove(i); };
            fbtn.Controls.Add(add); fbtn.Controls.Add(remove);
            t.Controls.Add(fbtn);

            heading("File types", "Pick a group, or type extensions such as  mp4; mkv; iso");
            _typePreset.Items.Add("All files");
            foreach (var c in FileCategories.All) if (c.Category != FileCategory.Other) _typePreset.Items.Add(c.Name);
            _typePreset.SelectedIndex = 0;
            _typePreset.SelectedIndexChanged += (o, e) =>
            {
                if (_typePreset.SelectedIndex <= 0) { _include.Text = ""; return; }
                var info = FileCategories.All[_typePreset.SelectedIndex - 1];
                _include.Text = string.Join("; ", info.Extensions);
            };
            t.Controls.Add(_typePreset);
            t.Controls.Add(Small("Only these extensions (blank = all)"));
            t.Controls.Add(_include);
            t.Controls.Add(Small("Never these extensions"));
            t.Controls.Add(_exclude);

            heading("Name", "Part of a file name, or wildcards such as  *backup*; *.bak");
            t.Controls.Add(_names);

            heading("Size and date", null);
            t.Controls.Add(Small("At least (e.g. 100 MB, 1.5 GB; blank = any)"));
            t.Controls.Add(_minSize);
            t.Controls.Add(Small("Last modified"));
            _date.Items.AddRange(DatePresets);
            _date.SelectedIndex = 0;
            t.Controls.Add(_date);

            heading("Skip folders", "One per line: a folder name (node_modules) or a path, wildcards allowed (C:\\Windows\\WinSxS, *\\Temp).");
            t.Controls.Add(_excludeFolders);

            var hint = Small("Hidden and system files, the scan engine and file actions are in Settings.");
            hint.Margin = new Padding(0, 8, 0, 6);
            t.Controls.Add(hint);
            _scanButton.Click += (o, e) => { if (_scanning) StopScan(); else StartScan(); };
            _scanButton.Font = new Font(Font, FontStyle.Bold);
            t.Controls.Add(_scanButton);

            _tips.SetToolTip(_include, "Extensions separated by ; or spaces, e.g.  mp4; mkv; iso");
            _tips.SetToolTip(_minSize, "Ignore files smaller than this. Examples: 500 KB, 100 MB, 2 GB");
            return t;
        }

        private static Label Small(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 0, 2) };
        }

        private Control BuildResults()
        {
            BuildSwatches();

            _pgOverview = new TabPage("Overview") { Padding = new Padding(12), BackColor = SystemColors.Window };
            _overview.BackColor = SystemColors.Window;
            _overview.Font = new Font("Segoe UI", 10f);
            _pgOverview.Controls.Add(_overview);

            _pgFiles = new TabPage("Largest files");
            _list.Columns.Add("Name", 260);
            _list.Columns.Add("Size", 90, HorizontalAlignment.Right);
            _list.Columns.Add("Share", 60, HorizontalAlignment.Right);
            _list.Columns.Add("Modified", 120);
            _list.Columns.Add("Type", 160);
            _list.Columns.Add("Folder", 460);
            _list.SmallImageList = _swatches;
            _list.RetrieveVirtualItem += OnRetrieveItem;
            _list.ColumnClick += OnFileColumnClick;
            _list.MouseClick += (o, e) => { if (e.Button == MouseButtons.Right) ShowFileMenu(SelectedFiles(), _list, e.Location); };
            _list.DoubleClick += (o, e) => { var f = SelectedFiles(); if (f.Count > 0) AppInfo.ShowInExplorer(f[0].FullPath); };
            _list.KeyDown += OnListKey;
            _pgFiles.Controls.Add(_list);

            _pgFolders = new TabPage("Folders");
            _tree.BeforeExpand += OnTreeExpand;
            _tree.NodeMouseClick += (o, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                _tree.SelectedNode = e.Node;
                var f = e.Node.Tag as FolderNode;
                if (f != null) ShowFolderMenu(f, _tree, e.Location);
            };
            _pgFolders.Controls.Add(_tree);

            _pgTypes = new TabPage("File types");
            _types.Columns.Add("Extension", 160);
            _types.Columns.Add("Files", 90, HorizontalAlignment.Right);
            _types.Columns.Add("Size", 100, HorizontalAlignment.Right);
            _types.Columns.Add("Share", 70, HorizontalAlignment.Right);
            _types.SmallImageList = _swatches;
            _types.DoubleClick += (o, e) =>
            {
                if (_types.SelectedItems.Count == 0) return;
                var ext = _types.SelectedItems[0].Tag as ExtStat;
                if (ext == null) return;
                _typePreset.SelectedIndex = 0;
                _include.Text = ext.Extension.Length == 0 ? "(none)" : ext.Extension;
                SetStatus("Filter set to ." + ext.Extension + " files. Click Scan to list only those.");
            };
            _pgTypes.Controls.Add(_types);

            _pgMap = new TabPage("Map");
            var mapBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(4, 4, 4, 2) };
            _mapUp.Click += (o, e) => _map.GoUp();
            _mapFolders.CheckedChanged += (o, e) => { if (_mapFolders.Checked) ShowMap(); };
            _mapFiles.CheckedChanged += (o, e) => { if (_mapFiles.Checked) ShowMap(); };
            _mapFolders.Margin = new Padding(12, 6, 3, 3);
            _mapFiles.Margin = new Padding(3, 6, 3, 3);
            mapBar.Controls.Add(_mapUp); mapBar.Controls.Add(_mapFolders); mapBar.Controls.Add(_mapFiles); mapBar.Controls.Add(_mapPath);
            _map.NavigationChanged += (o, e) => { _mapUp.Enabled = _map.CanGoUp; _mapPath.Text = _map.Breadcrumb; };
            _map.NodeContextMenu += OnMapContext;
            _pgMap.Controls.Add(_map);
            _pgMap.Controls.Add(mapBar);

            _pgSkipped = new TabPage("Not read");
            _skipped.Columns.Add("Folder", 600);
            _skipped.Columns.Add("Reason", 220);
            _skipped.DoubleClick += (o, e) => { if (_skipped.SelectedItems.Count > 0) AppInfo.ShowInExplorer(_skipped.SelectedItems[0].Text); };
            _pgSkipped.Controls.Add(_skipped);

            _tabs.TabPages.AddRange(new[] { _pgOverview, _pgMap, _pgFiles, _pgFolders, _pgTypes, _pgSkipped });
            return _tabs;
        }

        private void BuildSwatches()
        {
            int sz = LogicalToDeviceUnits(16);
            _swatches.ImageSize = new Size(sz, sz);
            foreach (var c in FileCategories.All)
            {
                var bmp = new Bitmap(sz, sz);
                using (var g = Graphics.FromImage(bmp))
                using (var br = new SolidBrush(TreemapControl.Hex(c.LightHex)))
                {
                    g.Clear(Color.Transparent);
                    int pad = sz / 4;
                    g.FillRectangle(br, pad, pad, sz - 2 * pad, sz - 2 * pad);
                }
                _swatches.Images.Add(bmp);
            }
        }

        // ================================================================ settings <-> filters

        private void ApplySettingsToFilters()
        {
            foreach (var t in _s.LastTargets)
            {
                bool isDrive = t.Length <= 3 && t.Length >= 2 && t[1] == ':';
                if (isDrive)
                {
                    for (int i = 0; i < _drives.Items.Count; i++)
                        if (((DriveEntry)_drives.Items[i]).Root.Equals(t.Length == 2 ? t + "\\" : t, StringComparison.OrdinalIgnoreCase)) _drives.SetItemChecked(i, true);
                }
                else if (!_folders.Items.Contains(t)) _folders.Items.Add(t);
            }
            if (_s.LastTargets.Count == 0)
            {
                // First run: tick the Windows drive.
                string sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";
                for (int i = 0; i < _drives.Items.Count; i++)
                    if (((DriveEntry)_drives.Items[i]).Root.Equals(sys, StringComparison.OrdinalIgnoreCase)) _drives.SetItemChecked(i, true);
            }
            _include.Text = _s.IncludeExtensions;
            _exclude.Text = _s.ExcludeExtensions;
            _names.Text = _s.NamePatterns;
            _excludeFolders.Text = (_s.ExcludeFolders ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            _minSize.Text = _s.MinSizeText;
            _date.SelectedIndex = Math.Min(Math.Max(0, _s.DatePreset), DatePresets.Length - 1);
        }

        private void SaveFiltersToSettings()
        {
            _s.LastTargets = Targets();
            _s.IncludeExtensions = _include.Text.Trim();
            _s.ExcludeExtensions = _exclude.Text.Trim();
            _s.NamePatterns = _names.Text.Trim();
            _s.ExcludeFolders = _excludeFolders.Text.Trim();
            _s.MinSizeText = _minSize.Text.Trim();
            _s.DatePreset = _date.SelectedIndex;
        }

        private List<string> Targets()
        {
            var list = new List<string>();
            foreach (var o in _drives.CheckedItems) list.Add(((DriveEntry)o).Root);
            foreach (var o in _folders.Items) list.Add((string)o);
            return list;
        }

        private sealed class DriveEntry
        {
            public string Root;
            public string Text;
            public override string ToString() { return Text; }
        }

        private void RefreshDrives()
        {
            var checkedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in _drives.CheckedItems) checkedRoots.Add(((DriveEntry)o).Root);
            _drives.Items.Clear();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType == DriveType.CDRom || d.DriveType == DriveType.Ram || d.DriveType == DriveType.NoRootDirectory) continue;
                    string label = string.IsNullOrEmpty(d.VolumeLabel) ? (d.DriveType == DriveType.Network ? "Network" : d.DriveType == DriveType.Removable ? "Removable" : "Local disk") : d.VolumeLabel;
                    string text = d.Name.TrimEnd('\\') + "  " + label + "   " + Fmt.Size(d.TotalSize - d.TotalFreeSpace) + " used of " + Fmt.Size(d.TotalSize) + "  (" + d.DriveFormat + ")";
                    int i = _drives.Items.Add(new DriveEntry { Root = d.Name, Text = text });
                    if (checkedRoots.Contains(d.Name)) _drives.SetItemChecked(i, true);
                }
                catch { }
            }
        }

        private ScanOptions BuildOptions(out string error)
        {
            error = null;
            var o = new ScanOptions
            {
                IncludeExtensions = _include.Text,
                ExcludeExtensions = _exclude.Text,
                NamePatterns = _names.Text,
                ExcludeFolders = _excludeFolders.Text,
                IncludeHidden = _s.IncludeHidden,
                IncludeSystem = _s.IncludeSystem,
                IncludeCloudOnly = _s.IncludeCloudOnly,
                FollowReparsePoints = _s.FollowReparsePoints,
                TopCount = _s.TopCount,
                MapDetailBytes = (long)_s.MapDetailMB << 20,
                Engine = _s.Engine
            };
            o.Targets.AddRange(Targets());
            if (o.Targets.Count == 0) { error = "Tick a drive or add a folder to scan."; return null; }
            foreach (var t in o.Targets)
                if (!Directory.Exists(t)) { error = "This folder or drive cannot be found:\n" + t; return null; }
            if (_minSize.Text.Trim().Length > 0)
            {
                long b;
                if (!Fmt.TryParseSize(_minSize.Text, out b)) { error = "\"" + _minSize.Text + "\" is not a size. Try 100 MB or 1.5 GB."; return null; }
                o.MinSizeBytes = b;
            }
            DateTime now = DateTime.Now;
            switch (_date.SelectedIndex)
            {
                case 1: o.ModifiedBefore = now.AddDays(-30); break;
                case 2: o.ModifiedBefore = now.AddDays(-90); break;
                case 3: o.ModifiedBefore = now.AddYears(-1); break;
                case 4: o.ModifiedBefore = now.AddYears(-2); break;
                case 5: o.ModifiedAfter = now.AddDays(-7); break;
                case 6: o.ModifiedAfter = now.AddDays(-30); break;
            }
            return o;
        }

        // ================================================================ scanning

        private async void StartScan()
        {
            if (_scanning) return;
            string error;
            var options = BuildOptions(out error);
            if (options == null) { MessageBox.Show(this, error, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            SaveFiltersToSettings();
            TrySaveSettings();

            if (options.Engine == ScanEngine.FastNtfs && !AppInfo.IsAdministrator)
                SetStatus("Fast scan needs administrator rights; using the standard scan. (Tools > Restart as administrator)");

            ClearResults();
            SetBusy(true);
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var progress = new Progress<ScanProgress>(p =>
            {
                if (!_scanning) return;
                string what = p.Phase == "Scanning" ? "Scanning " + Shorten(p.CurrentPath, 70) : p.Phase;
                SetStatus(what + "   \u00b7   " + Fmt.Count(p.FilesSeen) + " files, " + Fmt.Count(p.FilesMatched) + " matching (" + Fmt.Size(p.BytesMatched) + ")   \u00b7   " + Fmt.Duration(p.Elapsed));
                UpdateMemory();
            });

            ScanResult result = null;
            Exception failure = null;
            try
            {
                bool admin = AppInfo.IsAdministrator;
                result = await Task.Run(() => ScanCoordinator.Run(options, new Win32DirectoryLister(),
                    letter => new Win32VolumeReader(letter), admin, progress, ct));
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                SetBusy(false);
                _cts.Dispose();
                _cts = null;
            }

            if (failure != null)
            {
                SetStatus("The scan failed: " + failure.Message);
                MessageBox.Show(this, "The scan failed:\n\n" + failure.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            ShowResult(result);
        }

        private void StopScan()
        {
            if (_cts != null && !_cts.IsCancellationRequested)
            {
                _cts.Cancel();
                SetStatus("Stopping...");
            }
        }

        private void SetBusy(bool busy)
        {
            _scanning = busy;
            _tbScan.Enabled = _miScan.Enabled = !busy;
            _tbStop.Enabled = _miStop.Enabled = busy;
            _tbExport.Enabled = _miExport.Enabled = !busy && _result != null;
            _tbSettings.Enabled = !busy;
            _scanButton.Text = busy ? "Stop" : "Scan";
            _progress.Visible = busy;
            UseWaitCursor = false;
        }

        private void ClearResults()
        {
            _result = null;
            _fileView = new List<FileItem>();
            _list.VirtualListSize = 0;
            _tree.Nodes.Clear();
            _types.Items.Clear();
            _types.Groups.Clear();
            _skipped.Items.Clear();
            _map.Root = null;
            _folderMap = _fileMap = null;
            // Give the memory from the previous scan back before the next one starts.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        private void LoadDemo()
        {
            if (_scanning) return;
            ClearResults();
            ShowResult(DemoData.Create());
            SetStatus("Showing demo data (a made-up PC). Try the Map tab, or File > Export report to see the reports.");
        }

        private void UpdateMemory()
        {
            try
            {
                using (var p = Process.GetCurrentProcess())
                    _memory.Text = "Memory " + Fmt.Size(p.WorkingSet64);
            }
            catch { }
        }

        private void SetStatus(string text) { _status.Text = text; }

        private static string Shorten(string path, int max)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= max) return path;
            return path.Substring(0, 12) + "\u2026" + path.Substring(path.Length - (max - 13));
        }

        // ================================================================ dialogs

        private void ShowSettings()
        {
            using (var f = new SettingsForm(_s))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    TrySaveSettings();
                    SetStatus("Settings saved. They apply to the next scan." + (_s.Actions != ActionMode.ReadOnly ? "  File actions: " + (_s.Actions == ActionMode.Full ? "full." : "Recycle Bin.") : ""));
                }
            }
        }

        private async void ExportReport()
        {
            if (_result == null || _scanning) return;
            ExportDialog dlg = new ExportDialog(_s);
            try
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                TrySaveSettings();
                var r = _result;
                string folder = dlg.Folder;
                bool html = dlg.Html, pdf = dlg.Pdf, csv = dlg.Csv, xlsx = dlg.Xlsx, open = dlg.OpenAfter;
                SetStatus("Writing report...");
                _progress.Visible = true;
                _tbExport.Enabled = _miExport.Enabled = false;
                List<string> files;
                try
                {
                    files = await Task.Run(() => ReportExporter.Export(r, _s, folder, html, pdf, csv, xlsx));
                }
                catch (Exception ex)
                {
                    SetStatus("The report could not be written.");
                    MessageBox.Show(this, "The report could not be written:\n\n" + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                finally
                {
                    _progress.Visible = false;
                    _tbExport.Enabled = _miExport.Enabled = _result != null;
                }
                SetStatus("Saved " + files.Count + (files.Count == 1 ? " file" : " files") + " to " + folder);
                if (open && files.Count > 0)
                {
                    string first = files.Find(p => p.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                                   ?? files.Find(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
                    if (first != null) AppInfo.Open(first); else AppInfo.ShowInExplorer(files[0]);
                }
            }
            finally { dlg.Dispose(); }
        }

        private void ShowAbout()
        {
            MessageBox.Show(this,
                AppInfo.Name + " " + AppInfo.Version + "  (" + AppInfo.Edition + ")\n\n" +
                "Finds what is using your disk space: the largest files and folders, with maps, charts and reports.\n\n" +
                "Runs only while this window is open. No service, no background tasks, no internet access.\n\n" +
                "Settings file: " + AppInfo.Store.FilePath,
                "About " + AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RestartElevated()
        {
            if (_scanning) { MessageBox.Show(this, "Stop the scan first.", AppInfo.Name); return; }
            SaveFiltersToSettings();
            TrySaveSettings();
            if (AppInfo.RestartAsAdministrator()) { _closingForRestart = true; Close(); }
        }

        private bool _closingForRestart;

        private void TrySaveSettings()
        {
            try { AppInfo.Store.Save(_s); }
            catch (Exception ex) { SetStatus("Settings could not be saved: " + ex.Message); }
        }

        // ================================================================ window

        private void RestoreWindow()
        {
            if (_s.WindowWidth < 400 || _s.WindowHeight < 300) return;
            var r = new Rectangle(_s.WindowLeft, _s.WindowTop, _s.WindowWidth, _s.WindowHeight);
            foreach (var screen in Screen.AllScreens)
            {
                if (screen.WorkingArea.IntersectsWith(r))
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = r;
                    break;
                }
            }
            if (_s.WindowMaximized) WindowState = FormWindowState.Maximized;
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (_scanning && _cts != null) _cts.Cancel();
            if (!_closingForRestart) SaveFiltersToSettings();
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _s.WindowLeft = b.Left; _s.WindowTop = b.Top; _s.WindowWidth = b.Width; _s.WindowHeight = b.Height;
            _s.WindowMaximized = WindowState == FormWindowState.Maximized;
            TrySaveSettings();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && _scanning) { StopScan(); e.Handled = true; }
        }

        private void ShowWelcome()
        {
            _overview.Text =
                "Welcome to " + AppInfo.Name + "." + Environment.NewLine + Environment.NewLine +
                "1.  Tick the drives on the left, or add folders." + Environment.NewLine +
                "2.  Optionally narrow it down: file types, name, minimum size, date, folders to skip." + Environment.NewLine +
                "3.  Click Scan (F5). You can stop at any time and keep what was found." + Environment.NewLine +
                "4.  Look through the Map, Largest files, Folders and File types tabs." + Environment.NewLine +
                "5.  File > Export report saves HTML, PDF, Excel or CSV reports." + Environment.NewLine + Environment.NewLine +
                "Want to see it first?  File > Load demo data." + Environment.NewLine + Environment.NewLine +
                "Current settings:  " + (_s.Engine == ScanEngine.FastNtfs ? "fast NTFS scan" : "standard scan") +
                ", hidden files " + (_s.IncludeHidden ? "included" : "skipped") +
                ", system files " + (_s.IncludeSystem ? "included" : "skipped") +
                ", file actions " + (_s.Actions == ActionMode.ReadOnly ? "read-only" : _s.Actions == ActionMode.RecycleBin ? "Recycle Bin allowed" : "full") + "." +
                (AppInfo.IsAdministrator ? "" : Environment.NewLine + Environment.NewLine +
                 "Tip: some folders can only be read by an administrator. Use \"Run as administrator\" on the toolbar to include them.");
            SetStatus("Ready. Choose what to scan, then click Scan.");
        }
    }
}
