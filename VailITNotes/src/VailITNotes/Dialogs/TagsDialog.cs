using VailITNotes.Core.Data;

namespace VailITNotes.Dialogs;

/// <summary>
/// Chooses the tags of one or more notes, and whether they are pinned or archived.
/// With several notes, a tag only some of them have shows as a partly filled box and is left as it is
/// unless you click it.
/// </summary>
internal sealed class TagsDialog : DialogBase
{
    private readonly CheckedListBox _list = new()
    {
        Width = 400,
        Height = 200,
        CheckOnClick = true,
        IntegralHeight = false,
        Margin = new Padding(3, 3, 3, 6),
    };
    private readonly TextBox _add = new() { Width = 300, PlaceholderText = "new tag, or several: work, home/garden" };
    private readonly Button _addButton = new() { Text = "Add", AutoSize = true, MinimumSize = new Size(80, 26), Margin = new Padding(6, 2, 3, 3) };
    private readonly CheckBox _pinned = new() { Text = "Pinned (shown at the top of lists)", AutoSize = true };
    private readonly CheckBox _archived = new() { Text = "Archived (hidden from lists, still found by searches)", AutoSize = true };

    public TagsDialog(string what, IReadOnlyList<NoteProps> current, IReadOnlyList<TagCount> allTags)
        : base("Tags")
    {
        Body.Controls.Add(Caption($"Tags for {what}:"));

        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TagCount t in allTags)
            names.Add(t.Tag);
        foreach (NoteProps p in current)
            foreach (string t in p.Tags)
                names.Add(t);
        foreach (string name in names)
        {
            int have = current.Count(p => p.Tags.Contains(name, StringComparer.OrdinalIgnoreCase));
            _list.Items.Add(name, have == 0 ? CheckState.Unchecked : have == current.Count ? CheckState.Checked : CheckState.Indeterminate);
        }
        if (names.Count == 0)
            Body.Controls.Add(Hint("No tags yet. Type one below and click Add."));
        Body.Controls.Add(_list);

        var addRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        addRow.Controls.AddRange([_add, _addButton]);
        Body.Controls.Add(addRow);
        Body.Controls.Add(Hint("Separate tags with commas. Use / to put a tag inside another, such as work/clients/acme: " +
                               "searching for tag:work then finds it too. Right-click a tag in the Open window to rename it or give it a colour."));

        SetTriState(_pinned, current.Count(p => p.Pinned), current.Count);
        SetTriState(_archived, current.Count(p => p.Archived), current.Count);
        Body.Controls.Add(_pinned);
        Body.Controls.Add(_archived);

        _addButton.Click += (_, _) => AddTyped();
        _add.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                AddTyped();
                e.SuppressKeyPress = true;
                e.Handled = true;
            }
        };
    }

    public override bool ShowsNoteContent => true;

    private static void SetTriState(CheckBox box, int count, int total)
    {
        box.ThreeState = count > 0 && count < total;
        box.CheckState = count == 0 ? CheckState.Unchecked : count == total ? CheckState.Checked : CheckState.Indeterminate;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _add.Focus();
    }

    /// <summary>Adds the tags typed in the box to the list, ticked.</summary>
    private void AddTyped()
    {
        foreach (string tag in NoteProps.ParseTagList(_add.Text))
        {
            int existing = -1;
            for (int i = 0; i < _list.Items.Count; i++)
                if (string.Equals((string)_list.Items[i], tag, StringComparison.OrdinalIgnoreCase))
                    existing = i;
            if (existing >= 0)
                _list.SetItemCheckState(existing, CheckState.Checked);
            else
                _list.Items.Add(tag, CheckState.Checked);
        }
        _add.Clear();
        _add.Focus();
    }

    protected override void OnOk()
    {
        AddTyped(); // anything still typed in the box counts too
        base.OnOk();
    }

    /// <summary>The note's new tags and flags: ticked tags are added, unticked removed, partly filled left as they were.</summary>
    public NoteProps Apply(NoteProps props)
    {
        var tags = new List<string>(props.Tags);
        for (int i = 0; i < _list.Items.Count; i++)
        {
            string tag = (string)_list.Items[i];
            switch (_list.GetItemCheckState(i))
            {
                case CheckState.Checked when !tags.Contains(tag, StringComparer.OrdinalIgnoreCase):
                    tags.Add(tag);
                    break;
                case CheckState.Unchecked:
                    tags.RemoveAll(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
                    break;
            }
        }
        bool pinned = _pinned.CheckState switch { CheckState.Checked => true, CheckState.Unchecked => false, _ => props.Pinned };
        bool archived = _archived.CheckState switch { CheckState.Checked => true, CheckState.Unchecked => false, _ => props.Archived };
        return new NoteProps(tags, pinned, archived);
    }
}
