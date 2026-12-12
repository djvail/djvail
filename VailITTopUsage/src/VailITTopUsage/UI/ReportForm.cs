using VailITTopUsage.Services;

namespace VailITTopUsage.UI;

/// <summary>Pick a period and file types, then create the report in the background.</summary>
internal sealed class ReportForm : Form
{
    private readonly MonitorEngine _engine;
    private readonly TrayAppContext _app;
    private readonly ComboBox _range = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly DateTimePicker _from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm", Width = 160 };
    private readonly DateTimePicker _to = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd HH:mm", Width = 160 };
    private readonly CheckBox _html = new() { Text = "HTML (interactive web page)", AutoSize = true };
    private readonly CheckBox _pdf = new() { Text = "PDF (print / email)", AutoSize = true };
    private readonly CheckBox _csv = new() { Text = "CSV (Excel / Power BI)", AutoSize = true };
    private readonly NumericUpDown _top = new() { Minimum = 5, Maximum = 40, Width = 60 };
    private readonly Button _go = new() { Text = "Create report", Width = 130, Height = 30 };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Theme.Text2 };
    private IReadOnlyList<string> _files = [];

    public ReportForm(MonitorEngine engine, TrayAppContext app, ReportRange preset = ReportRange.Last24Hours)
    {
        _engine = engine;
        _app = app;
        Text = "Generate report";
        Font = Theme.Normal;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var s = engine.Settings;
        foreach (var r in ReportRanges.Presets) _range.Items.Add(ReportRanges.Label(r));
        _range.Items.Add(ReportRanges.Label(ReportRange.Custom));
        _range.SelectedIndex = Array.IndexOf(ReportRanges.Presets, preset) is int i and >= 0 ? i : 1;
        _range.SelectedIndexChanged += (_, _) => SyncDates();
        _html.Checked = s.Reports.DefaultFormats.HasFlag(ReportFormats.Html);
        _pdf.Checked = s.Reports.DefaultFormats.HasFlag(ReportFormats.Pdf);
        _csv.Checked = s.Reports.DefaultFormats.HasFlag(ReportFormats.Csv);
        _top.Value = s.Reports.TopApps;
        SyncDates();

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(14), Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Row(string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 10, 0) });
            t.Controls.Add(c);
        }
        Row("Period:", _range);
        Row("From:", _from);
        Row("To:", _to);
        var formats = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        formats.Controls.AddRange([_html, _pdf, _csv]);
        Row("Formats:", formats);
        Row("Apps in charts:", _top);
        var buttons = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        var openFolder = new Button { Text = "Open reports folder", AutoSize = true, Height = 30 };
        openFolder.Click += (_, _) => _app.OpenFolder(_engine.Settings.ReportsFolder);
        buttons.Controls.AddRange([_go, openFolder]);
        t.Controls.Add(new Label());
        t.Controls.Add(buttons);
        t.Controls.Add(new Label());
        t.Controls.Add(_status);
        Controls.Add(t);
        AcceptButton = _go;
        _go.Click += async (_, _) => await GenerateAsync();
    }

    private ReportRange Selected => _range.SelectedIndex < ReportRanges.Presets.Length ? ReportRanges.Presets[_range.SelectedIndex] : ReportRange.Custom;

    private void SyncDates()
    {
        bool custom = Selected == ReportRange.Custom;
        _from.Enabled = _to.Enabled = custom;
        if (custom) return;
        var (f, to) = ReportRanges.Resolve(Selected, DateTime.Now);
        _from.Value = f;
        _to.Value = to;
    }

    private async Task GenerateAsync()
    {
        var formats = (_html.Checked ? ReportFormats.Html : 0) | (_pdf.Checked ? ReportFormats.Pdf : 0) | (_csv.Checked ? ReportFormats.Csv : 0);
        if (formats == ReportFormats.None)
        {
            _status.Text = "Tick at least one format.";
            return;
        }
        var (from, to) = Selected == ReportRange.Custom ? (_from.Value, _to.Value) : ReportRanges.Resolve(Selected, DateTime.Now);
        if (to <= from)
        {
            _status.Text = "'To' must be after 'From'.";
            return;
        }

        var settings = SettingsStore.Clone(_engine.Settings);
        settings.Reports.TopApps = (int)_top.Value;
        string title = Selected == ReportRange.Custom ? "Custom period" : ReportRanges.Label(Selected);

        _go.Enabled = false;
        UseWaitCursor = true;
        _status.Text = "Creating report…";
        try
        {
            _engine.SaveCurrentMinute();
            var store = _engine.Store;
            _files = await Task.Run(() => ReportService.Generate(store, settings, from, to, title, formats));
            _status.Text = "Created:\n" + string.Join("\n", _files.Select(Path.GetFileName));
            string? html = _files.FirstOrDefault(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase));
            string? first = html ?? _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            if (settings.Reports.OpenWhenDone && first is not null) _app.OpenFile(first);
        }
        catch (Exception ex)
        {
            Log.Error("Report failed", ex);
            _status.Text = "The report could not be created: " + ex.Message;
        }
        finally
        {
            _go.Enabled = true;
            UseWaitCursor = false;
        }
    }
}
