using System.Diagnostics;
using Microsoft.Win32;
using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Gui;

/// <summary>
/// The main window: pick a folder, Scan, then four tabs: Organize, Duplicates, Suggestions, History.
/// The controls are created in code (no .Designer.cs file) so the whole form reads top to bottom.
/// Scanning never changes anything; only the Organize / Delete / Undo buttons do, after asking.
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly HistoryStore _history = new(HistoryStore.DefaultFolder);
    private readonly IFileRemover _recycleBin = new RecycleBinRemover();

    // Top: the folder.
    private readonly TextBox _folder = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _subfolders = new() { Text = "Include &subfolders", AutoSize = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly Button _scan = new() { Text = "S&can", AutoSize = true };
    private readonly Panel _top = new() { Dock = DockStyle.Top, AutoSize = true };

    // Organize tab.
    private readonly ComboBox _grouping = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ListView _summary = NewList(checkBoxes: true, ("Type", 130), ("Files", 55), ("Size", 75));
    private readonly ListView _moves = NewList(checkBoxes: true, ("File", 290), ("Type", 100), ("Moves to", 240), ("Size", 80), ("Modified", 130));
    private readonly Button _organize = new() { Text = "&Organize", AutoSize = true, Enabled = false };

    // Duplicates tab.
    private readonly ComboBox _keepRule = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly CheckBox _dupeSubfolders = new() { Text = "Look in subfolders &too", AutoSize = true, Checked = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly CheckBox _permanent = new() { Text = "Delete permanently (skip the Recycle Bin)", AutoSize = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly ListView _dupes = NewList(checkBoxes: true, ("File (ticked = delete)", 300), ("Folder", 330), ("Size", 80), ("Modified", 130));
    private readonly Label _dupeSummary = new() { AutoSize = true, Margin = new Padding(3, 8, 12, 3) };
    private readonly Button _findDupes = new() { Text = "&Find duplicates", AutoSize = true };
    private readonly Button _deleteDupes = new() { Text = "&Delete ticked copies", AutoSize = true, Enabled = false };

    // Suggestions tab.
    private readonly ListView _suggestionList = NewList(checkBoxes: false, ("Suggestion", 420), ("Items", 60), ("Size", 90));
    private readonly Label _suggestionDetail = new() { Dock = DockStyle.Fill, Padding = new Padding(4) };
    private readonly Button _review = new() { Text = "&Review and clean up...", AutoSize = true, Enabled = false };

    // History tab.
    private readonly ListView _historyList = NewList(checkBoxes: false, ("When", 150), ("Folder", 380), ("Files moved", 80), ("Status", 160));
    private readonly Button _undo = new() { Text = "&Undo this run", AutoSize = true, Enabled = false };

    // Status bar.
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 160 };
    private readonly ToolStripStatusLabel _cancel = new() { Text = "Cancel", IsLink = true, Visible = false };

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly List<Control> _actionControls = [];
    private CancellationTokenSource? _work;
    private ScanResult? _scanResult;
    private OrganizePlan? _plan;
    private List<DuplicateGroup> _groups = [];
    private List<Suggestion> _suggestions = [];
    private string _planStatus = "";
    private bool _updating;   // true while lists are filled in code, so check events don't loop

    private static readonly (string Text, Grouping Value)[] GroupingChoices =
    [
        ("By type (Images, PDFs...)", Grouping.Category),
        ("By type, then year", Grouping.CategoryYear),
        ("By type, then year and month", Grouping.CategoryYearMonth),
        ("By extension (JPG, PDF...)", Grouping.Extension),
    ];

    private static readonly (string Text, KeepRule Value)[] KeepChoices =
    [
        ("Keep the best name (not \"(1)\" or \"Copy\")", KeepRule.BestName),
        ("Keep the oldest", KeepRule.Oldest),
        ("Keep the newest", KeepRule.Newest),
        ("Keep the one nearest the top folder", KeepRule.ShortestPath),
    ];

    public MainForm(string? folder = null)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "VailITOrganizeIT";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new Size(1100, 700);
        MinimumSize = new Size(820, 480);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        BuildTop();
        _tabs.TabPages.Add(BuildOrganizeTab());
        _tabs.TabPages.Add(BuildDuplicatesTab());
        _tabs.TabPages.Add(BuildSuggestionsTab());
        _tabs.TabPages.Add(BuildHistoryTab());
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedIndex == 3) LoadHistory(); };

        var statusStrip = new StatusStrip();
        statusStrip.Items.AddRange([_status, _progress, _cancel]);
        _cancel.Click += (_, _) => _work?.Cancel();

        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4) };
        middle.Controls.Add(_tabs);
        Controls.Add(middle);       // docked controls are laid out in reverse order: Fill first
        Controls.Add(_top);
        Controls.Add(statusStrip);

        _folder.Text = folder ?? _settings.LastFolder ?? KnownFolders.Downloads;
        _subfolders.Checked = _settings.IncludeSubfolders;
        _grouping.SelectedIndex = Math.Max(0, Array.FindIndex(GroupingChoices, c => c.Value == _settings.Grouping));
        _keepRule.SelectedIndex = Math.Max(0, Array.FindIndex(KeepChoices, c => c.Value == _settings.KeepRule));
        _status.Text = "Choose a folder and press Scan. Scanning changes nothing.";
        UpdateDuplicateSummary();

        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Link : DragDropEffects.None;
        DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths && Directory.Exists(paths[0]))
            {
                _folder.Text = paths[0];
                await ScanAsync();
            }
        };
        AcceptButton = _scan;
        FormClosing += (_, _) => StoreSettings();
        Shown += async (_, _) => { if (folder is not null) await ScanAsync(); };
        ResumeLayout(false);
        PerformLayout();
    }

    // ------------------------------------------------------------------ layout

    private void BuildTop()
    {
        var browse = new Button { Text = "&Browse...", AutoSize = true };
        browse.Click += (_, _) => BrowseFolder();
        _scan.Click += async (_, _) => await ScanAsync();

        var quick = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        foreach (var (name, path) in new[] { ("Downloads", KnownFolders.Downloads), ("Desktop", KnownFolders.Desktop), ("Documents", KnownFolders.Documents) })
        {
            var link = new LinkLabel { Text = name, AutoSize = true, Margin = new Padding(6, 7, 3, 3) };
            link.LinkClicked += async (_, _) => { _folder.Text = path; await ScanAsync(); };
            quick.Controls.Add(link);
        }

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 6, Padding = new Padding(8, 8, 8, 2) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 4; i++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.Controls.Add(Label("Folder:"), 0, 0);
        grid.Controls.Add(_folder, 1, 0);
        grid.Controls.Add(browse, 2, 0);
        grid.Controls.Add(_subfolders, 3, 0);
        grid.Controls.Add(_scan, 4, 0);
        grid.Controls.Add(Label("Quick:"), 0, 1);
        grid.Controls.Add(quick, 1, 1);
        _top.Controls.Add(grid);
        _actionControls.AddRange([_folder, browse, _subfolders, _scan, quick]);
    }

    private TabPage BuildOrganizeTab()
    {
        foreach (var choice in GroupingChoices)
            _grouping.Items.Add(choice.Text);
        _grouping.SelectedIndexChanged += (_, _) => RebuildPlan();

        var categories = new Button { Text = "Ca&tegories...", AutoSize = true };
        var all = new Button { Text = "Tick all", AutoSize = true };
        var none = new Button { Text = "Tick none", AutoSize = true };
        categories.Click += (_, _) => EditCategories();
        all.Click += (_, _) => TickAllMoves(true);
        none.Click += (_, _) => TickAllMoves(false);
        _organize.Click += async (_, _) => await OrganizeAsync();

        var bar = Bar(Label("Arrange:"), _grouping, categories, all, none, _organize);
        _actionControls.AddRange([_grouping, categories, all, none, _organize]);

        _summary.ItemChecked += (_, e) => OnCategoryChecked(e.Item);
        _moves.ItemChecked += (_, e) => OnMoveChecked(e.Item);
        AttachFileMenu(_moves, item => (item.Tag as PlannedMove)?.File.FullPath);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterDistance = 280 };
        split.Panel1.Controls.Add(_summary);
        split.Panel2.Controls.Add(_moves);

        var page = new TabPage("Organize") { Padding = new Padding(4) };
        page.Controls.Add(split);
        page.Controls.Add(bar);
        return page;
    }

    private TabPage BuildDuplicatesTab()
    {
        foreach (var choice in KeepChoices)
            _keepRule.Items.Add(choice.Text);
        _keepRule.SelectedIndexChanged += (_, _) => AutoSelectDuplicates();

        var auto = new Button { Text = "&Auto-tick", AutoSize = true };
        auto.Click += (_, _) => AutoSelectDuplicates();
        _findDupes.Click += async (_, _) => await FindDuplicatesAsync();
        _deleteDupes.Click += async (_, _) => await DeleteDuplicatesAsync();
        _permanent.CheckedChanged += (_, _) =>
            _deleteDupes.Text = _permanent.Checked ? "&Delete ticked copies permanently" : "&Delete ticked copies";

        var bar = Bar(_findDupes, _dupeSubfolders, Label("Keep:"), _keepRule, auto);
        var bottom = Bar(_dupeSummary, _permanent, _deleteDupes);
        bottom.Dock = DockStyle.Bottom;
        _actionControls.AddRange([_findDupes, _dupeSubfolders, _keepRule, auto, _permanent, _deleteDupes]);

        _dupes.ShowGroups = true;
        _dupes.ItemCheck += OnDuplicateCheck;
        _dupes.ItemChecked += (_, e) => { if (!_updating) OnDuplicateChecked(e.Item); };
        AttachFileMenu(_dupes, item => (item.Tag as DupeTag)?.File.FullPath);

        var page = new TabPage("Duplicates") { Padding = new Padding(4) };
        page.Controls.Add(_dupes);
        page.Controls.Add(bar);
        page.Controls.Add(bottom);
        return page;
    }

    private TabPage BuildSuggestionsTab()
    {
        _suggestionList.SelectedIndexChanged += (_, _) =>
        {
            var s = SelectedSuggestion();
            _suggestionDetail.Text = s?.Detail ?? "";
            _review.Enabled = s is not null && _work is null;
        };
        _suggestionList.DoubleClick += async (_, _) => await ReviewSuggestionAsync();
        _review.Click += async (_, _) => await ReviewSuggestionAsync();
        _actionControls.Add(_review);

        var detail = new Panel { Dock = DockStyle.Bottom, Height = 70 };
        detail.Controls.Add(_suggestionDetail);
        var page = new TabPage("Suggestions") { Padding = new Padding(4) };
        page.Controls.Add(_suggestionList);
        page.Controls.Add(detail);
        var bottom = Bar(_review);
        bottom.Dock = DockStyle.Bottom;
        page.Controls.Add(bottom);
        return page;
    }

    private TabPage BuildHistoryTab()
    {
        var open = new Button { Text = "Open &folder", AutoSize = true };
        var forget = new Button { Text = "Remove from list", AutoSize = true };
        _undo.Click += async (_, _) => await UndoAsync();
        open.Click += (_, _) => { if (SelectedJournal() is { } j) OpenInExplorer(j.Root); };
        forget.Click += (_, _) => ForgetJournal();
        _historyList.SelectedIndexChanged += (_, _) =>
            _undo.Enabled = SelectedJournal() is { UndoneAt: null } && _work is null;
        _actionControls.AddRange([open, forget]);

        var info = new Label
        {
            AutoSize = true, Margin = new Padding(12, 8, 3, 3), ForeColor = SystemColors.GrayText,
            Text = "Every Organize run is recorded here. Undo moves the files back to where they were.",
        };
        var page = new TabPage("History") { Padding = new Padding(4) };
        page.Controls.Add(_historyList);
        page.Controls.Add(Bar(_undo, open, forget, info));
        return page;
    }

    private static ListView NewList(bool checkBoxes, params (string Text, int Width)[] columns)
    {
        var list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = checkBoxes,
            HideSelection = false, GridLines = false,
        };
        foreach (var (text, width) in columns)
        {
            var right = text is "Files" or "Size" or "Items" or "Files moved";
            list.Columns.Add(text, width, right ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        }
        return list;
    }

    private static FlowLayoutPanel Bar(params Control[] controls)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 2, 0, 4) };
        bar.Controls.AddRange(controls);
        return bar;
    }

    private static Label Label(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) };

    // ------------------------------------------------------------------ scanning

    private async Task ScanAsync()
    {
        if (!TryGetFolder(out var root))
            return;
        var catalog = _settings.Catalog();
        var includeSubfolders = _subfolders.Checked;
        var suggestionOptions = new SuggestionOptions
        {
            OldInstallerDays = _settings.OldInstallerDays,
            OldFileDays = _settings.OldFileDays,
            LargeFileBytes = _settings.LargeFileMegabytes * 1024 * 1024,
        };

        var ok = await RunAsync("Scanning " + root + "...", async cancel =>
        {
            var (scan, suggestions) = await Task.Run(() =>
            {
                var scan = FolderScanner.Scan(root, new ScanOptions
                {
                    IncludeSubfolders = includeSubfolders,
                    ExcludedFolderNames = [.. catalog.FolderNames()],   // never re-sort the type folders
                }, cancel);
                return (scan, SuggestionEngine.Analyze(scan, catalog, suggestionOptions));
            }, cancel);
            _scanResult = scan;
            _suggestions = suggestions;
        });
        if (!ok)
            return;

        _settings.LastFolder = root;
        Text = $"VailITOrganizeIT - {root}";
        RebuildPlan();
        ShowSuggestions();
        await FindDuplicatesAsync();
    }

    private bool TryGetFolder(out string root)
    {
        root = "";
        var text = Environment.ExpandEnvironmentVariables(_folder.Text.Trim().Trim('"'));
        if (text.Length == 0 || !Directory.Exists(text))
        {
            MessageBox.Show(this, text.Length == 0 ? "Choose a folder first." : $"The folder {text} does not exist.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        root = Path.GetFullPath(text);
        var why = SafetyGuard.WhyProtected(root);
        if (why is not null)
        {
            MessageBox.Show(this, why, "This folder is protected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ organize tab

    private void RebuildPlan()
    {
        if (_scanResult is null)
            return;
        var grouping = GroupingChoices[Math.Max(0, _grouping.SelectedIndex)].Value;
        _plan = OrganizePlanner.CreatePlan(_scanResult, _settings.Catalog(), new OrganizeOptions { Grouping = grouping });

        _updating = true;
        _moves.BeginUpdate();
        _summary.BeginUpdate();
        try
        {
            _moves.Items.Clear();
            foreach (var move in _plan.Moves)
            {
                var item = new ListViewItem(
                [
                    move.File.Directory != _plan.Root
                        ? Path.GetRelativePath(_plan.Root, move.File.FullPath) : move.File.Name,
                    move.Category,
                    Path.GetRelativePath(_plan.Root, move.Destination) + (move.Renamed ? "   (renamed: name taken)" : ""),
                    Format.Bytes(move.File.Size),
                    move.File.Modified.ToString("g"),
                ]) { Tag = move, Checked = move.Selected };
                _moves.Items.Add(item);
            }

            _summary.Items.Clear();
            foreach (var (category, count, bytes) in _plan.Summary())
                _summary.Items.Add(new ListViewItem([category, count.ToString("N0"), Format.Bytes(bytes)]) { Tag = category, Checked = true });
        }
        finally
        {
            _summary.EndUpdate();
            _moves.EndUpdate();
            _updating = false;
        }
        UpdateOrganizeButton();

        var skipped = _scanResult.Skipped.Count;
        _status.Text = _planStatus = _plan.Moves.Count == 0
            ? $"Nothing to organize in {_plan.Root}: every file is already in its folder."
            : $"{_plan.Moves.Count:N0} files ({Format.Bytes(_plan.Moves.Sum(m => m.File.Size))}) can be sorted into " +
              $"{_plan.Summary().Count()} folders." + (skipped > 0 ? $" {skipped} left alone (hidden, system or still downloading)." : "");
    }

    private void OnCategoryChecked(ListViewItem item)
    {
        if (_updating || _plan is null)
            return;
        var category = (string)item.Tag!;
        _updating = true;
        _moves.BeginUpdate();
        foreach (ListViewItem row in _moves.Items)
        {
            var move = (PlannedMove)row.Tag!;
            if (move.Category == category)
                row.Checked = move.Selected = item.Checked;
        }
        _moves.EndUpdate();
        _updating = false;
        UpdateOrganizeButton();
    }

    private void OnMoveChecked(ListViewItem item)
    {
        if (_updating)
            return;
        var move = (PlannedMove)item.Tag!;
        move.Selected = item.Checked;
        // Keep the type's tick in step: ticked while any of its files is.
        _updating = true;
        foreach (ListViewItem row in _summary.Items)
        {
            if ((string)row.Tag! == move.Category)
                row.Checked = _plan!.Moves.Any(m => m.Category == move.Category && m.Selected);
        }
        _updating = false;
        UpdateOrganizeButton();
    }

    private void TickAllMoves(bool tick)
    {
        if (_plan is null)
            return;
        _updating = true;
        _moves.BeginUpdate();
        foreach (ListViewItem row in _moves.Items)
            row.Checked = ((PlannedMove)row.Tag!).Selected = tick;
        foreach (ListViewItem row in _summary.Items)
            row.Checked = tick;
        _moves.EndUpdate();
        _updating = false;
        UpdateOrganizeButton();
    }

    private void UpdateOrganizeButton()
    {
        var count = _plan?.Moves.Count(m => m.Selected) ?? 0;
        _organize.Text = count == 0 ? "&Organize" : $"&Organize {count:N0} file{(count == 1 ? "" : "s")}";
        _organize.Enabled = count > 0 && _work is null;
    }

    private async Task OrganizeAsync()
    {
        if (_plan is null)
            return;
        var selected = _plan.Moves.Where(m => m.Selected).ToList();
        if (selected.Count == 0)
            return;
        var folders = selected.Select(m => m.Category).Distinct().Count();
        var answer = MessageBox.Show(this,
            $"Move {selected.Count:N0} files into {folders} folder{(folders == 1 ? "" : "s")} inside\n{_plan.Root}?\n\n" +
            "Nothing is overwritten, and you can undo this on the History tab.",
            "Organize", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK)
            return;

        OrganizeResult? result = null;
        var plan = _plan;
        await RunAsync("Moving files...", async cancel =>
        {
            var progress = new Progress<(int Done, int Total)>(p => ShowProgress(p.Done, p.Total));
            result = await Task.Run(() => OrganizeExecutor.Execute(plan, _history, progress, cancel));
        });
        if (result is null)
            return;

        var message = $"{result.Moved:N0} file{(result.Moved == 1 ? "" : "s")} moved." + (result.Cancelled ? " (Cancelled part-way.)" : "");
        ShowFailures(message, result.Failures, "could not be moved");
        await ScanAsync();
        _status.Text = message + " Undo it on the History tab.";
    }

    private void EditCategories()
    {
        using var form = new CategoriesForm(_settings.Categories);
        if (form.ShowDialog(this) != DialogResult.OK)
            return;
        _settings.Categories = form.Result;
        _settings.Save();
        if (_scanResult is not null)
            RebuildPlan();
    }

    // ------------------------------------------------------------------ duplicates tab

    private sealed record DupeTag(DuplicateGroup Group, FileItem File);

    private async Task FindDuplicatesAsync()
    {
        if (!TryGetFolder(out var root))
            return;
        var recurse = _dupeSubfolders.Checked;
        List<DuplicateGroup>? groups = null;
        var ok = await RunAsync("Looking for duplicates...", async cancel =>
        {
            var progress = new Progress<DuplicateFinder.Progress>(p =>
            {
                _status.Text = $"{p.Stage}: {p.Done:N0} of {p.Total:N0}";
                ShowProgress(p.Done, p.Total);
            });
            groups = await Task.Run(() =>
            {
                var scan = FolderScanner.Scan(root, new ScanOptions { IncludeSubfolders = recurse }, cancel);
                return DuplicateFinder.Find(scan.Files, progress, cancel);
            }, cancel);
        });
        if (!ok || groups is null)
            return;
        _groups = groups;
        AutoSelectDuplicates();

        _tabs.TabPages[1].Text = groups.Count == 0 ? "Duplicates" : $"Duplicates ({groups.Count})";
        _status.Text = _planStatus + "  " + (groups.Count == 0
            ? "No duplicate files."
            : $"{groups.Count:N0} sets of duplicates: {Format.Bytes(groups.Sum(g => g.ReclaimableBytes))} can be freed.");
    }

    private void AutoSelectDuplicates()
    {
        var rule = KeepChoices[Math.Max(0, _keepRule.SelectedIndex)].Value;
        foreach (var group in _groups)
            group.Select(rule);
        ShowDuplicates();
    }

    private void ShowDuplicates()
    {
        _updating = true;
        _dupes.BeginUpdate();
        try
        {
            _dupes.Items.Clear();
            _dupes.Groups.Clear();
            foreach (var group in _groups)
            {
                var header = new ListViewGroup(
                    $"{group.Files.Count} copies of {group.Files[0].Name}  -  {Format.Bytes(group.Size)} each, " +
                    $"{Format.Bytes(group.ReclaimableBytes)} can be freed");
                _dupes.Groups.Add(header);
                foreach (var file in group.Files)
                {
                    _dupes.Items.Add(new ListViewItem(
                        [file.Name, file.Directory, Format.Bytes(file.Size), file.Modified.ToString("g")], header)
                    {
                        Tag = new DupeTag(group, file),
                        Checked = group.Delete.Contains(file),
                    });
                }
            }
        }
        finally
        {
            _dupes.EndUpdate();
            _updating = false;
        }
        UpdateDuplicateSummary();
    }

    /// <summary>Refuses to tick the last unticked copy of a group: one copy is always kept.</summary>
    private void OnDuplicateCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_updating || e.NewValue != CheckState.Checked)
            return;
        var tag = (DupeTag)_dupes.Items[e.Index].Tag!;
        if (tag.Group.Files.All(f => f == tag.File || tag.Group.Delete.Contains(f)))
        {
            e.NewValue = CheckState.Unchecked;
            _status.Text = "At least one copy is always kept: untick another copy first.";
            System.Media.SystemSounds.Beep.Play();
        }
    }

    private void OnDuplicateChecked(ListViewItem item)
    {
        var tag = (DupeTag)item.Tag!;
        if (item.Checked)
            tag.Group.Delete.Add(tag.File);
        else
            tag.Group.Delete.Remove(tag.File);
        UpdateDuplicateSummary();
    }

    private void UpdateDuplicateSummary()
    {
        var files = _groups.Sum(g => g.Delete.Count);
        var bytes = _groups.Sum(g => g.Delete.Sum(f => f.Size));
        _dupeSummary.Text = _groups.Count == 0
            ? "No duplicates listed. Press Find duplicates."
            : $"{_groups.Count:N0} sets. Ticked: {files:N0} copies, {Format.Bytes(bytes)}.";
        _deleteDupes.Enabled = files > 0 && _work is null;
    }

    private async Task DeleteDuplicatesAsync()
    {
        var groups = _groups.Where(g => g.Delete.Count > 0).ToList();
        var count = groups.Sum(g => g.Delete.Count);
        if (count == 0)
            return;
        var permanent = _permanent.Checked;
        var answer = MessageBox.Show(this,
            permanent
                ? $"Permanently delete {count:N0} duplicate copies ({Format.Bytes(groups.Sum(g => g.Delete.Sum(f => f.Size)))})?\n\nThey will NOT go to the Recycle Bin and cannot be restored."
                : $"Send {count:N0} duplicate copies ({Format.Bytes(groups.Sum(g => g.Delete.Sum(f => f.Size)))}) to the Recycle Bin?\n\nOne copy of each file is kept.",
            "Delete duplicates", MessageBoxButtons.OKCancel, permanent ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
            permanent ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1);
        if (answer != DialogResult.OK)
            return;

        IFileRemover remover = permanent ? new PermanentRemover() : _recycleBin;
        RemoveResult? result = null;
        await RunAsync("Deleting duplicates...", async cancel =>
        {
            var progress = new Progress<(int Done, int Total)>(p => ShowProgress(p.Done, p.Total));
            result = await Task.Run(() => FileRemoval.RemoveDuplicates(groups, remover, progress, cancel));
        });
        if (result is null)
            return;

        var message = $"{result.Removed:N0} copies {remover.Description}, {Format.Bytes(result.Bytes)} freed.";
        ShowFailures(message, result.Failures, "could not be deleted");
        await ScanAsync();
        _status.Text = message;
    }

    // ------------------------------------------------------------------ suggestions tab

    private void ShowSuggestions()
    {
        _suggestionList.BeginUpdate();
        _suggestionList.Items.Clear();
        foreach (var s in _suggestions)
            _suggestionList.Items.Add(new ListViewItem([s.Title, s.Count.ToString("N0"), s.Bytes > 0 ? Format.Bytes(s.Bytes) : ""]) { Tag = s });
        if (_suggestions.Count == 0)
            _suggestionList.Items.Add(new ListViewItem("Nothing to suggest: this folder is in good shape."));
        _suggestionList.EndUpdate();
        _suggestionDetail.Text = "";
        _review.Enabled = false;
        _tabs.TabPages[2].Text = _suggestions.Count == 0 ? "Suggestions" : $"Suggestions ({_suggestions.Count})";
    }

    private Suggestion? SelectedSuggestion() =>
        _suggestionList.SelectedItems.Count == 1 ? _suggestionList.SelectedItems[0].Tag as Suggestion : null;

    private async Task ReviewSuggestionAsync()
    {
        if (SelectedSuggestion() is not { } suggestion || _work is not null)
            return;
        using var form = new ReviewForm(suggestion, _recycleBin);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            await ScanAsync();
            _status.Text = form.Outcome;
        }
    }

    // ------------------------------------------------------------------ history tab

    private void LoadHistory()
    {
        _historyList.BeginUpdate();
        _historyList.Items.Clear();
        foreach (var journal in _history.Load())
        {
            _historyList.Items.Add(new ListViewItem(
            [
                journal.When.ToString("g"),
                journal.Root,
                journal.Entries.Count.ToString("N0"),
                journal.UndoneAt is { } undone ? $"Undone {undone:g}" : "Can be undone",
            ]) { Tag = journal, ForeColor = journal.UndoneAt is null ? SystemColors.WindowText : SystemColors.GrayText });
        }
        _historyList.EndUpdate();
        _undo.Enabled = false;
    }

    private OrganizeJournal? SelectedJournal() =>
        _historyList.SelectedItems.Count == 1 ? _historyList.SelectedItems[0].Tag as OrganizeJournal : null;

    private async Task UndoAsync()
    {
        if (SelectedJournal() is not { UndoneAt: null } journal)
            return;
        if (MessageBox.Show(this, $"Move the {journal.Entries.Count:N0} files of the {journal.When:g} run back to where they were?",
                "Undo", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        UndoResult? result = null;
        await RunAsync("Undoing...", async _ => result = await Task.Run(() => OrganizeExecutor.Undo(journal, _history)));
        if (result is null)
            return;
        var message = $"{result.Restored:N0} files moved back.";
        ShowFailures(message, result.Failures, "could not be moved back");
        LoadHistory();
        _status.Text = message;
        if (_scanResult is not null && string.Equals(_scanResult.Root, journal.Root, StringComparison.OrdinalIgnoreCase))
            await ScanAsync();
    }

    private void ForgetJournal()
    {
        if (SelectedJournal() is not { } journal)
            return;
        if (journal.UndoneAt is null &&
            MessageBox.Show(this, "This run can still be undone. Remove it from the list anyway? (The files stay where they are.)",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        _history.Delete(journal);
        LoadHistory();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Runs work off the UI thread with the controls disabled and Cancel shown. False if it failed or was cancelled.</summary>
    private async Task<bool> RunAsync(string status, Func<CancellationToken, Task> work)
    {
        if (_work is not null)
            return false;
        using var cts = new CancellationTokenSource();
        _work = cts;
        SetBusy(true, status);
        try
        {
            await work(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Cancelled.";
            return false;
        }
        catch (Exception ex)
        {
            _status.Text = "Something went wrong.";
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            _work = null;
            SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? status)
    {
        foreach (var control in _actionControls)
            control.Enabled = !busy;
        UseWaitCursor = busy;
        _progress.Visible = _cancel.Visible = busy;
        _progress.Style = ProgressBarStyle.Marquee;
        if (status is not null)
            _status.Text = status;
        if (!busy)
        {
            UpdateOrganizeButton();
            UpdateDuplicateSummary();
            _review.Enabled = SelectedSuggestion() is not null;
            _undo.Enabled = SelectedJournal() is { UndoneAt: null };
        }
    }

    private void ShowProgress(int done, int total)
    {
        if (total <= 0)
            return;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Maximum = total;
        _progress.Value = Math.Min(done, total);
    }

    private void ShowFailures(string message, List<MoveFailure> failures, string verb)
    {
        if (failures.Count == 0)
            return;
        var lines = failures.Take(25).Select(f => $"{Path.GetFileName(f.Source)}: {f.Reason}");
        var more = failures.Count > 25 ? $"\n...and {failures.Count - 25} more." : "";
        MessageBox.Show(this, $"{message}\n\n{failures.Count} {verb}:\n\n{string.Join("\n", lines)}{more}",
            Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the folder to organize",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : KnownFolders.Downloads,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _folder.Text = dialog.SelectedPath;
    }

    private void AttachFileMenu(ListView list, Func<ListViewItem, string?> pathOf)
    {
        var menu = new ContextMenuStrip();
        var open = menu.Items.Add("&Open");
        var show = menu.Items.Add("Show in &folder");
        open.Click += (_, _) => { if (Current() is { } p) Launch(p); };
        show.Click += (_, _) => { if (Current() is { } p) Process.Start("explorer.exe", $"/select,\"{p}\""); };
        menu.Opening += (_, e) => e.Cancel = Current() is null;
        list.ContextMenuStrip = menu;
        list.DoubleClick += (_, _) => { if (Current() is { } p) Launch(p); };
        string? Current() => list.SelectedItems.Count == 1 ? pathOf(list.SelectedItems[0]) : null;
    }

    private void Launch(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void OpenInExplorer(string folder)
    {
        if (Directory.Exists(folder))
            Launch(folder);
    }

    private void StoreSettings()
    {
        _settings.IncludeSubfolders = _subfolders.Checked;
        _settings.Grouping = GroupingChoices[Math.Max(0, _grouping.SelectedIndex)].Value;
        _settings.KeepRule = KeepChoices[Math.Max(0, _keepRule.SelectedIndex)].Value;
        _settings.Save();
    }
}

/// <summary>Where Windows keeps Downloads, Desktop and Documents (they can be moved, e.g. to OneDrive).</summary>
internal static class KnownFolders
{
    private const string ShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";

    public static string Downloads => FromRegistry("{374DE290-123F-4565-9164-39C4925E467B}") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    private static string? FromRegistry(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ShellFolders);
            return key?.GetValue(name) is string value ? Environment.ExpandEnvironmentVariables(value) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
