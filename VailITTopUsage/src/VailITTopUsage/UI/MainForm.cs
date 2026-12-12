using System.Diagnostics;
using VailITTopUsage.Platform;
using VailITTopUsage.Services;

namespace VailITTopUsage.UI;

/// <summary>
/// The status window. It only exists while it is open: closing it to the tray disposes it, so a hidden
/// VailITTopUsage holds no window, controls or drawing resources at all.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly TrayAppContext _app;
    private readonly MonitorEngine _engine;
    private readonly StatTile _cpu = new() { Title = "CPU", ColorSlot = 0, Max = 100 };
    private readonly StatTile _mem = new() { Title = "Memory", ColorSlot = 1, Max = 100 };
    private readonly StatTile _disk = new() { Title = "Disk", ColorSlot = 2 };
    private readonly StatTile _net = new() { Title = "Network", ColorSlot = 6 };
    private readonly AppList _list = new();
    private readonly TrendChart _trend = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _trendMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ToolStripStatusLabel _statusSampling = new();
    private readonly ToolStripStatusLabel _statusSelf = new();
    private readonly ToolStripStatusLabel _statusRights = new() { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly Queue<(double Cpu, double Mem, double Disk, double Net)> _tileHistory = new();
    private bool _exiting;

    public MainForm(TrayAppContext app, MonitorEngine engine)
    {
        _app = app;
        _engine = engine;
        Text = "VailITTopUsage";
        Icon = app.AppIcon;
        Font = Theme.Normal;
        BackColor = Theme.Page;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(960, 680);
        MinimumSize = new Size(640, 480);

        // ---- Menu
        var menu = new MenuStrip { BackColor = Theme.Surface };
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&Generate report…", null, (_, _) => _app.ShowReportDialog(this), Keys.Control | Keys.R));
        file.DropDownItems.Add("Open &reports folder", null, (_, _) => _app.OpenFolder(_engine.Settings.ReportsFolder));
        file.DropDownItems.Add("Open &data folder", null, (_, _) => _app.OpenFolder(_engine.Settings.ResolvedDataFolder));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Settings…", null, (_, _) => _app.ShowSettings(this), Keys.Control | Keys.Oemcomma));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("&Hide to tray", null, (_, _) => Close());
        file.DropDownItems.Add("E&xit VailITTopUsage", null, (_, _) => { _exiting = true; _app.ExitApplication(); });
        var view = new ToolStripMenuItem("&View");
        var onTop = new ToolStripMenuItem("Always on &top") { CheckOnClick = true };
        onTop.CheckedChanged += (_, _) => TopMost = onTop.Checked;
        view.DropDownItems.Add(onTop);
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add("&About VailITTopUsage", null, (_, _) => _app.ShowAbout(this));
        menu.Items.AddRange([file, view, help]);
        MainMenuStrip = menu;

        // ---- Tiles
        var tiles = new TableLayoutPanel { Dock = DockStyle.Top, Height = 118, ColumnCount = 4, RowCount = 1, Padding = new Padding(6, 6, 6, 0) };
        for (int i = 0; i < 4; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        foreach (var t in new[] { _cpu, _mem, _disk, _net })
        {
            t.Dock = DockStyle.Fill;
            tiles.Controls.Add(t);
        }

        // ---- App table + trend chart
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Panel1MinSize = 120, Panel2MinSize = 120, Padding = new Padding(12, 6, 12, 6) };
        _list.Dock = DockStyle.Fill;
        _list.SetNetworkColumn(engine.NetworkRunning);
        _list.ContextMenuStrip = BuildRowMenu();
        split.Panel1.Controls.Add(_list);

        var trendHeader = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, BackColor = Theme.Surface, Padding = new Padding(4, 4, 0, 0) };
        trendHeader.Controls.Add(new Label { Text = "Live trend:", AutoSize = true, Padding = new Padding(0, 4, 4, 0), ForeColor = Theme.Text2 });
        _trendMode.Items.AddRange(["Total CPU and memory", "Busiest apps (CPU)"]);
        _trendMode.SelectedIndex = 0;
        _trendMode.SelectedIndexChanged += (_, _) =>
        {
            _trend.Mode = _trendMode.SelectedIndex == 0 ? TrendChart.ChartMode.Machine : TrendChart.ChartMode.TopApps;
            _trend.SetData(_engine.Trend);
        };
        trendHeader.Controls.Add(_trendMode);
        split.Panel2.Controls.Add(_trend);
        split.Panel2.Controls.Add(trendHeader);
        split.Panel2.BackColor = Theme.Surface;

        // ---- Status bar
        var status = new StatusStrip { SizingGrip = true };
        status.Items.AddRange([_statusSampling, _statusSelf, _statusRights]);

        Controls.Add(split);
        Controls.Add(tiles);
        Controls.Add(menu);
        Controls.Add(status);

        Load += (_, _) =>
        {
            split.SplitterDistance = (int)(split.Height * 0.6);
            _trend.Minutes = _engine.Settings.Sampling.TrendMinutes;
            if (_engine.Latest is { } s) UpdateView(s);
            _trend.SetData(_engine.Trend);
        };
        _engine.SnapshotTaken += OnSnapshot;
        Resize += (_, _) => _engine.SetVisible(WindowState != FormWindowState.Minimized && Visible);
    }

    private ContextMenuStrip BuildRowMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Copy name", null, (_, _) => { if (_list.SelectedApp is { } a) Clipboard.SetText(a.Name); });
        m.Items.Add("Open file location", null, (_, _) =>
        {
            if (_list.SelectedApp is { } a && _engine.PathFor(a.Key) is { } path && File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else
                MessageBox.Show(this, "Windows does not allow reading where this program is (it may be a protected system process).",
                    "VailITTopUsage", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
        m.Items.Add("Alert me when this app is busy…", null, (_, _) =>
        {
            if (_list.SelectedApp is { } a) _app.ShowSettings(this, newAlertForApp: a.Key.Split('#')[0]);
        });
        m.Opening += (_, e) => e.Cancel = _list.SelectedApp is null;
        return m;
    }

    private void OnSnapshot(Snapshot s)
    {
        // Called on the engine's thread: hop to the window's thread, and skip the work if nobody can see it.
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(() => { if (Visible && WindowState != FormWindowState.Minimized) UpdateView(s); }); }
        catch (InvalidOperationException) { /* closing */ }
    }

    public void ApplySettings(AppSettings settings)
    {
        _trend.Minutes = settings.Sampling.TrendMinutes;
        _list.SetNetworkColumn(_engine.NetworkRunning);
    }

    private void UpdateView(Snapshot s)
    {
        var sys = s.System;
        int keep = Math.Max(30, (int)(_engine.Settings.Sampling.TrendMinutes * 60 / Math.Max(1, s.ElapsedSeconds)));
        _tileHistory.Enqueue((sys.CpuPercent, sys.MemoryPercent, sys.DiskReadBytesPerSec + sys.DiskWriteBytesPerSec, sys.NetRecvBytesPerSec + sys.NetSendBytesPerSec));
        while (_tileHistory.Count > Math.Min(keep, 120)) _tileHistory.Dequeue();
        var h = _tileHistory.ToArray();

        var topCpu = s.Apps.MaxBy(a => a.CpuPercent);
        _cpu.SetValues(h.Select(x => x.Cpu).ToArray(), Format.Percent(sys.CpuPercent),
            topCpu is null ? "" : $"Top: {topCpu.Name} {Format.Percent(topCpu.CpuPercent)}");
        _mem.SetValues(h.Select(x => x.Mem).ToArray(), Format.Percent(sys.MemoryPercent),
            $"{Format.Bytes(sys.MemoryUsedBytes)} of {Format.Bytes(sys.MemoryTotalBytes)}");
        _disk.SetValues(h.Select(x => x.Disk).ToArray(), Format.Rate(sys.DiskReadBytesPerSec + sys.DiskWriteBytesPerSec),
            $"R {Format.Rate(sys.DiskReadBytesPerSec)} · W {Format.Rate(sys.DiskWriteBytesPerSec)} · busy {Format.Percent(sys.DiskBusyPercent)}");
        _net.SetValues(h.Select(x => x.Net).ToArray(), Format.Rate(sys.NetRecvBytesPerSec + sys.NetSendBytesPerSec),
            $"In {Format.Rate(sys.NetRecvBytesPerSec)} · Out {Format.Rate(sys.NetSendBytesPerSec)}");

        _list.SetNetworkColumn(s.PerAppNetwork);
        _list.Show(s.Apps, _engine.Settings.Sampling.TopAppsShown);
        _trend.SetData(_engine.Trend);

        _statusSampling.Text = $"{sys.ProcessCount} processes · reading every {_engine.Interval.TotalSeconds:0} s";
        _statusSelf.Text = $"VailITTopUsage itself: {Format.Percent(sys.SelfCpuPercent)} CPU, {Format.Bytes(sys.SelfMemoryBytes)}";
        string rights = Elevation.IsAdministrator ? "Administrator" : "Standard user";
        string net = _engine.Settings.Network.PerAppNetwork
            ? (_engine.NetworkRunning ? "per-app network on" : $"per-app network unavailable ({_engine.NetworkError})")
            : "per-app network off";
        _statusRights.Text = $"{rights} · {net} · history {(_engine.Settings.History.Enabled ? "on" : "off")}";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing the window never stops monitoring unless the user chose Exit (or Windows is shutting down).
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && !_engine.Settings.General.CloseToTray)
        {
            _exiting = true;
            _app.ExitApplication();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _engine.SnapshotTaken -= OnSnapshot;
        base.Dispose(disposing);
    }
}
