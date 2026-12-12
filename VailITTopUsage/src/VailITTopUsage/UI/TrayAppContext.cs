using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using VailITTopUsage.Native;
using VailITTopUsage.Platform;
using VailITTopUsage.Services;

namespace VailITTopUsage.UI;

/// <summary>
/// Owns the app while it runs: the monitoring engine, the tray icon and its menu, and the main window
/// (created only while it is open).
/// </summary>
internal sealed class TrayAppContext : ApplicationContext
{
    private readonly SynchronizationContext _ui;
    private readonly MonitorEngine _engine;
    private readonly NotifyIcon _tray;
    private readonly string _settingsPath;
    private AppSettings _settings;
    private MainForm? _main;
    private Form? _dialog;
    private nint _iconHandle;
    private (int Cpu, int Mem) _iconBars = (-1, -1);
    private bool _exiting;

    public TrayAppContext(AppSettings settings, string settingsPath, bool startMinimized)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settings = settings;
        _settingsPath = settingsPath;
        AppIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;

        Footprint.SetEfficiencyMode(settings.General.EfficiencyMode);
        AutoStart.Apply(settings);

        _engine = new MonitorEngine(settings);
        _engine.SnapshotTaken += s => _ui.Post(_ => UpdateTray(s), null);
        _engine.AlertRaised += a => _ui.Post(_ => ShowAlert(a), null);

        _tray = new NotifyIcon
        {
            Icon = AppIcon,
            Text = "VailITTopUsage",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu(),
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

        if (!startMinimized) ShowMain();
        else if (settings.General.TrimMemoryWhenHidden) TrimSoon();

        if (settings.Network.PerAppNetwork && _engine.NetworkError is { } err)
            _tray.ShowBalloonTip(8000, "VailITTopUsage", err + " Set General > Elevation to WhenNeeded or Always.", ToolTipIcon.Warning);
    }

    public Icon AppIcon { get; }

    private ContextMenuStrip BuildTrayMenu()
    {
        var m = new ContextMenuStrip();
        var open = m.Items.Add("Open VailITTopUsage", null, (_, _) => ShowMain());
        open.Font = new Font(m.Font, FontStyle.Bold);
        var reports = new ToolStripMenuItem("Generate report");
        foreach (var r in new[] { ReportRange.LastHour, ReportRange.Today, ReportRange.Last24Hours, ReportRange.Last7Days })
            reports.DropDownItems.Add(ReportRanges.Label(r), null, (_, _) => ShowReportDialog(null, r));
        reports.DropDownItems.Add("Other period…", null, (_, _) => ShowReportDialog(null, ReportRange.Custom));
        m.Items.Add(reports);
        m.Items.Add("Open reports folder", null, (_, _) => OpenFolder(_engine.Settings.ReportsFolder));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Settings…", null, (_, _) => ShowSettings(null));
        m.Items.Add("About", null, (_, _) => ShowAbout(null));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Exit", null, (_, _) => ExitApplication());
        return m;
    }

    // ------------------------------------------------------------------ window

    public void ShowMain()
    {
        if (_exiting) return;
        if (_main is null || _main.IsDisposed)
        {
            _main = new MainForm(this, _engine);
            _main.FormClosed += (_, _) =>
            {
                _main = null;
                _engine.SetVisible(false);
                if (_engine.Settings.General.TrimMemoryWhenHidden) TrimSoon();
            };
        }
        _main.Show();
        if (_main.WindowState == FormWindowState.Minimized) _main.WindowState = FormWindowState.Normal;
        _main.Activate();
        _engine.SetVisible(true);
    }

    private void TrimSoon() =>
        Task.Delay(2000).ContinueWith(_ => { if (_main is null && !_exiting) Footprint.Trim(); }, TaskScheduler.Default);

    public void ShowReportDialog(IWin32Window? owner, ReportRange range = ReportRange.Last24Hours)
    {
        if (_dialog is { IsDisposed: false }) { _dialog.Activate(); return; }
        using var f = new ReportForm(_engine, this, range == ReportRange.Custom ? ReportRange.Custom : range);
        _dialog = f;
        f.ShowDialog(owner);
        _dialog = null;
    }

    public void ShowSettings(IWin32Window? owner, string? newAlertForApp = null)
    {
        if (_dialog is { IsDisposed: false }) { _dialog.Activate(); return; }
        using var f = new SettingsForm(_settings, _settingsPath, newAlertForApp);
        _dialog = f;
        var result = f.ShowDialog(owner);
        _dialog = null;
        if (result != DialogResult.OK) return;

        var old = _settings;
        var updated = f.Result;
        try
        {
            SettingsStore.Save(updated, _settingsPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The settings could not be saved: {ex.Message}", "VailITTopUsage", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        _settings = updated;
        Log.Initialize(updated.LogFolder);
        _engine.ApplySettings(updated);
        Footprint.SetEfficiencyMode(updated.General.EfficiencyMode);
        AutoStart.Apply(updated);
        _main?.ApplySettings(updated);
        _iconBars = (-1, -1);
        if (!updated.General.CpuInTrayIcon) SetTrayIcon(AppIcon, owned: false);

        if (updated.WantsAdministrator && !Elevation.IsAdministrator)
        {
            if (MessageBox.Show("These settings need administrator rights (per-app network, or Elevation = Always).\n\nRestart VailITTopUsage as administrator now?",
                    "VailITTopUsage", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes
                && Elevation.RestartAsAdministrator([]))
            {
                ExitApplication(restarting: true);
            }
        }
        else if (!old.Network.PerAppNetwork && updated.Network.PerAppNetwork && _engine.NetworkError is { } err)
        {
            MessageBox.Show(err, "VailITTopUsage", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void ShowAbout(IWin32Window? owner)
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        var s = _engine.Latest?.System;
        MessageBox.Show(owner,
            $"VailITTopUsage {v?.ToString(3)}\nA lightweight monitor of the apps using your PC's resources.\n\n" +
            $"Running as: {(Elevation.IsAdministrator ? "Administrator" : "Standard user")}\n" +
            $"Own use right now: {(s is null ? "–" : $"{Format.Percent(s.SelfCpuPercent)} CPU, {Format.Bytes(s.SelfMemoryBytes)}")}\n" +
            $"Settings: {_settingsPath}\nData: {_engine.Settings.ResolvedDataFolder}\n\n" +
            "PDF reports use QuestPDF (Community licence). Data is stored with SQLite.",
            "About VailITTopUsage", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenFile(folder);
    }

    public void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn($"Could not open {path}: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ tray icon

    private void UpdateTray(Snapshot s)
    {
        if (_exiting) return;
        var top = s.Apps.MaxBy(a => a.CpuPercent);
        string text = $"VailITTopUsage\nCPU {Format.Percent(s.System.CpuPercent)} · Memory {Format.Percent(s.System.MemoryPercent)}";
        if (top is not null) text += $"\nTop: {top.Name} {Format.Percent(top.CpuPercent)}";
        _tray.Text = text.Length > 127 ? text[..127] : text;

        if (!_engine.Settings.General.CpuInTrayIcon) return;
        int size = SystemInformation.SmallIconSize.Width;
        int inner = size - 4;
        var bars = ((int)Math.Round(s.System.CpuPercent / 100 * inner), (int)Math.Round(s.System.MemoryPercent / 100 * inner));
        if (bars == _iconBars) return;   // redraw only when a bar actually changes height
        _iconBars = bars;

        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(235, 25, 25, 25));
            g.FillRectangle(bg, 0, 0, size, size);
            int w = (inner - 1) / 2;
            using var cpu = new SolidBrush(Theme.Series[0]);
            using var mem = new SolidBrush(Theme.Series[2]);
            g.FillRectangle(cpu, 2, 2 + inner - bars.Item1, w + 1, Math.Max(1, bars.Item1));
            g.FillRectangle(mem, 2 + w + 2, 2 + inner - bars.Item2, w, Math.Max(1, bars.Item2));
        }
        SetTrayIcon(Icon.FromHandle(bmp.GetHicon()), owned: true);
    }

    private void SetTrayIcon(Icon icon, bool owned)
    {
        var oldHandle = _iconHandle;
        var oldIcon = _tray.Icon;
        _tray.Icon = icon;
        _iconHandle = owned ? icon.Handle : 0;
        if (oldHandle != 0)
        {
            oldIcon?.Dispose();
            NativeMethods.DestroyIcon(oldHandle);   // GetHicon handles must be freed by hand
        }
    }

    private void ShowAlert(AlertEvent a)
    {
        if (a.Notify && !_exiting)
            _tray.ShowBalloonTip(10000, "VailITTopUsage alert", a.Message, ToolTipIcon.Warning);
    }

    // ------------------------------------------------------------------ exit

    public void ExitApplication(bool restarting = false)
    {
        if (_exiting) return;
        _exiting = true;
        // Finish on the next message so a window that is closing can finish closing first.
        _ui.Post(_ =>
        {
            _tray.Visible = false;
            _engine.Dispose();
            _main?.Close();
            _tray.Dispose();
            if (_iconHandle != 0) NativeMethods.DestroyIcon(_iconHandle);
            Log.Info(restarting ? "Restarting as administrator." : "VailITTopUsage stopped.");
            ExitThread();
        }, null);
    }
}
