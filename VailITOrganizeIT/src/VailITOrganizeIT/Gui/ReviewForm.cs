using System.Diagnostics;
using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Gui;

/// <summary>
/// Shows the files (or folders) of one suggestion with a tick box each, and removes the ticked ones:
/// files go to the Recycle Bin, empty folders are deleted. Leftovers start ticked; big and old files
/// start unticked, so each one is a conscious choice.
/// </summary>
public sealed class ReviewForm : Form
{
    private readonly Suggestion _suggestion;
    private readonly IFileRemover _remover;
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false,
    };
    private readonly Button _apply = new() { AutoSize = true };
    private readonly Label _summary = new() { AutoSize = true, Margin = new Padding(3, 8, 12, 3) };

    public string Outcome { get; private set; } = "";

    public ReviewForm(Suggestion suggestion, IFileRemover remover)
    {
        _suggestion = suggestion;
        _remover = remover;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = suggestion.Title;
        ClientSize = new Size(900, 520);
        MinimumSize = new Size(600, 320);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;

        var detail = new Label { Text = suggestion.Detail, Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 8, 8, 0) };
        _list.Columns.Add("Name", 300);
        _list.Columns.Add("Folder", 330);
        _list.Columns.Add("Size", 90, HorizontalAlignment.Right);
        _list.Columns.Add("Modified", 130);
        foreach (var file in suggestion.Files)
            _list.Items.Add(new ListViewItem([file.Name, file.Directory, Format.Bytes(file.Size), file.Modified.ToString("g")])
                { Tag = file, Checked = suggestion.TickedByDefault });
        foreach (var folder in suggestion.Folders)
            _list.Items.Add(new ListViewItem([Path.GetFileName(folder), Path.GetDirectoryName(folder) ?? "", "", ""])
                { Tag = folder, Checked = suggestion.TickedByDefault });
        _list.ItemChecked += (_, _) => UpdateSummary();
        _list.DoubleClick += (_, _) => ShowSelected();

        var all = new Button { Text = "Tick all", AutoSize = true };
        var none = new Button { Text = "Tick none", AutoSize = true };
        var show = new Button { Text = "Show in &folder", AutoSize = true };
        var cancel = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        all.Click += (_, _) => Tick(true);
        none.Click += (_, _) => Tick(false);
        show.Click += (_, _) => ShowSelected();
        _apply.Click += (_, _) => Apply();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 4, 6, 6) };
        bar.Controls.AddRange([all, none, show, _summary, _apply, cancel]);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 0) };
        middle.Controls.Add(_list);
        Controls.Add(middle);
        Controls.Add(detail);
        Controls.Add(bar);
        CancelButton = cancel;
        UpdateSummary();
    }

    private bool IsFolders => _suggestion.Kind == SuggestionKind.EmptyFolders;

    private void Tick(bool tick)
    {
        _list.BeginUpdate();
        foreach (ListViewItem item in _list.Items)
            item.Checked = tick;
        _list.EndUpdate();
    }

    private void UpdateSummary()
    {
        var items = _list.CheckedItems.Cast<ListViewItem>().ToList();
        var bytes = items.Select(i => i.Tag).OfType<FileItem>().Sum(f => f.Size);
        _summary.Text = $"Ticked: {items.Count:N0}" + (bytes > 0 ? $", {Format.Bytes(bytes)}" : "");
        _apply.Text = IsFolders ? "&Remove ticked folders" : "Send ticked to the &Recycle Bin";
        _apply.Enabled = items.Count > 0;
    }

    private void ShowSelected()
    {
        if (_list.SelectedItems.Count != 1)
            return;
        var path = _list.SelectedItems[0].Tag switch { FileItem f => f.FullPath, string folder => folder, _ => null };
        if (path is not null)
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void Apply()
    {
        var ticked = _list.CheckedItems.Cast<ListViewItem>().Select(i => i.Tag).ToList();
        var question = IsFolders
            ? $"Remove {ticked.Count:N0} empty folders?"
            : $"Send {ticked.Count:N0} files to the Recycle Bin?";
        if (MessageBox.Show(this, question, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        UseWaitCursor = true;
        RemoveResult result;
        try
        {
            result = IsFolders
                ? FileRemoval.RemoveEmptyFolders(ticked.OfType<string>())
                : FileRemoval.RemoveFiles(ticked.OfType<FileItem>(), _remover);
        }
        finally
        {
            UseWaitCursor = false;
        }

        Outcome = IsFolders
            ? $"{result.Removed:N0} empty folders removed."
            : $"{result.Removed:N0} files {_remover.Description}, {Format.Bytes(result.Bytes)} freed.";
        if (result.Failures.Count > 0)
        {
            var lines = string.Join("\n", result.Failures.Take(20).Select(f => $"{Path.GetFileName(f.Source)}: {f.Reason}"));
            MessageBox.Show(this, $"{Outcome}\n\n{result.Failures.Count} could not be removed:\n\n{lines}",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        DialogResult = DialogResult.OK;
    }
}
