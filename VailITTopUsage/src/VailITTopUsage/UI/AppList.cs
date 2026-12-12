namespace VailITTopUsage.UI;

/// <summary>
/// The table of busiest apps. Rows are reused between updates (only changed text is set), and the
/// list is double-buffered, so it refreshes without flicker and without creating new objects each time.
/// Click a column heading to sort by it.
/// </summary>
internal sealed class AppList : ListView
{
    private enum Col { App, Processes, Cpu, Memory, Io, Network }

    private Col _sort = Col.Cpu;
    private bool _hasNetwork = true;
    private IReadOnlyList<AppUsage> _last = [];
    private int _lastCount;

    public AppList()
    {
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        GridLines = false;
        BorderStyle = BorderStyle.None;
        HeaderStyle = ColumnHeaderStyle.Clickable;
        DoubleBuffered = true;
        Columns.Add("App", 300);
        Columns.Add("Processes", 80, HorizontalAlignment.Right);
        Columns.Add("CPU ▼", 80, HorizontalAlignment.Right);
        Columns.Add("Memory", 100, HorizontalAlignment.Right);
        Columns.Add("Disk / file I/O", 120, HorizontalAlignment.Right);
        Columns.Add("Network", 110, HorizontalAlignment.Right);
        ColumnClick += (_, e) =>
        {
            var col = (Col)e.Column;
            if (col == Col.Network && !_hasNetwork) return;
            _sort = col;
            for (int i = 0; i < Columns.Count; i++)
                Columns[i].Text = Columns[i].Text.TrimEnd(' ', '▼') + (i == e.Column ? " ▼" : "");
            Show(_last, _lastCount);
        };
    }

    public AppUsage? SelectedApp => SelectedItems.Count > 0 ? SelectedItems[0].Tag as AppUsage : null;

    public void SetNetworkColumn(bool on)
    {
        if (_hasNetwork == on) return;
        _hasNetwork = on;
        Columns[(int)Col.Network].Width = on ? 110 : 0;
        if (!on && _sort == Col.Network) _sort = Col.Cpu;
    }

    public void Show(IReadOnlyList<AppUsage> apps, int count)
    {
        _last = apps;
        _lastCount = count;
        IEnumerable<AppUsage> ordered = _sort switch
        {
            Col.App => apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            Col.Processes => apps.OrderByDescending(a => a.Instances),
            Col.Memory => apps.OrderByDescending(a => a.MemoryBytes),
            Col.Io => apps.OrderByDescending(a => a.IoBytesPerSec),
            Col.Network => apps.OrderByDescending(a => a.NetBytesPerSec),
            _ => apps.OrderByDescending(a => a.CpuPercent).ThenByDescending(a => a.MemoryBytes),
        };
        var rows = ordered.Take(count).ToList();
        string? selected = SelectedApp?.Key;

        BeginUpdate();
        try
        {
            while (Items.Count < rows.Count) Items.Add(new ListViewItem(["", "", "", "", "", ""]));
            while (Items.Count > rows.Count) Items.RemoveAt(Items.Count - 1);
            for (int i = 0; i < rows.Count; i++)
            {
                var a = rows[i];
                var item = Items[i];
                item.Tag = a;
                Set(item, 0, a.Name);
                Set(item, 1, a.Instances.ToString());
                Set(item, 2, Format.Percent(a.CpuPercent));
                Set(item, 3, Format.Bytes(a.MemoryBytes));
                Set(item, 4, a.IoBytesPerSec < 1 ? "–" : Format.Rate(a.IoBytesPerSec));
                Set(item, 5, _hasNetwork ? (a.NetBytesPerSec < 1 ? "–" : Format.Rate(a.NetBytesPerSec)) : "");
                bool sel = a.Key == selected;
                if (item.Selected != sel) item.Selected = sel;
            }
        }
        finally
        {
            EndUpdate();
        }
    }

    private static void Set(ListViewItem item, int index, string text)
    {
        if (item.SubItems[index].Text != text) item.SubItems[index].Text = text;
    }
}
