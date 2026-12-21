using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Gui;

/// <summary>
/// Edits the categories: a folder name and the extensions that go in it. Saved in settings.json.
/// A file whose extension is in no category goes to "Other".
/// </summary>
public sealed class CategoriesForm : Form
{
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersWidth = 28,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, SelectionMode = DataGridViewSelectionMode.CellSelect,
    };

    public List<Category> Result { get; private set; } = [];

    public CategoriesForm(IEnumerable<Category> categories)
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Categories";
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(560, 360);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Folder", HeaderText = "Folder name", Width = 150 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Extensions", HeaderText = "Extensions (separated by spaces or commas)",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True },
        });
        Fill(categories);

        var help = new Label
        {
            Dock = DockStyle.Top, Height = 46, Padding = new Padding(8, 8, 8, 0),
            Text = "Each row is a folder the files are sorted into. When two rows list the same extension, the higher row wins. " +
                   "Files with an extension that is in no row go to \"Other\". Delete a row with the Delete key.",
        };
        var reset = new Button { Text = "Reset to defaults", AutoSize = true };
        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(80, 0) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(80, 0), DialogResult = DialogResult.Cancel };
        reset.Click += (_, _) => Fill(CategoryCatalog.DefaultCategories());
        ok.Click += (_, _) => Accept();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        bar.Controls.AddRange([cancel, ok, reset]);
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 0) };
        middle.Controls.Add(_grid);
        Controls.Add(middle);
        Controls.Add(help);
        Controls.Add(bar);
        CancelButton = cancel;
    }

    private void Fill(IEnumerable<Category> categories)
    {
        _grid.Rows.Clear();
        foreach (var c in categories)
            _grid.Rows.Add(c.Name, string.Join(" ", c.Extensions));
    }

    private void Accept()
    {
        _grid.EndEdit();
        var result = new List<Category>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow)
                continue;
            var name = (row.Cells[0].Value as string ?? "").Trim();
            var extensions = (row.Cells[1].Value as string ?? "")
                .Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(CategoryCatalog.Normalize)
                .Where(e => e.Length > 1)
                .Distinct()
                .ToList();
            if (name.Length == 0 && extensions.Count == 0)
                continue;

            string? problem = null;
            if (name.Length == 0)
                problem = "Every row needs a folder name.";
            else if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
                problem = $"\"{name}\" can't be used as a folder name.";
            else if (!names.Add(name))
                problem = $"\"{name}\" is listed twice.";
            else if (string.Equals(name, CategoryCatalog.OtherName, StringComparison.OrdinalIgnoreCase))
                problem = "\"Other\" is used for files that fit no row. Choose another name.";
            if (problem is not null)
            {
                _grid.CurrentCell = row.Cells[0];
                MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            result.Add(new Category { Name = name, Extensions = extensions });
        }
        Result = result;
        DialogResult = DialogResult.OK;
    }
}
