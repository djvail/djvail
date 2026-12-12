using System.Diagnostics;

namespace VailITTopUsage.UI;

/// <summary>
/// Every setting, in a property grid: pick a setting to see what it does at the bottom of the window.
/// Changes are made to a copy, so Cancel really cancels. OK saves settings.json and applies the
/// changes straight away (no restart needed, except to gain administrator rights).
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly PropertyGrid _grid;

    public SettingsForm(AppSettings current, string settingsPath, string? newAlertForApp = null)
    {
        Result = SettingsStore.Clone(current);
        Text = "VailITTopUsage settings";
        Font = Theme.Normal;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 640);
        MinimumSize = new Size(480, 420);
        ShowInTaskbar = false;
        MinimizeBox = false;

        if (newAlertForApp is not null)
        {
            Result.Alerts.Enabled = true;
            Result.Alerts.Rules.Add(new AlertRule { Name = $"{newAlertForApp} busy", App = newAlertForApp, Metric = AlertMetric.AppCpuPercent, Threshold = 50, ForSeconds = 120 });
        }

        _grid = new PropertyGrid
        {
            Dock = DockStyle.Fill,
            SelectedObject = Result,
            PropertySort = PropertySort.Categorized,
            ToolbarVisible = false,
            HelpVisible = true,
        };
        _grid.ExpandAllGridItems();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 44, Padding = new Padding(8) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        var defaults = new Button { Text = "Restore defaults", Width = 130 };
        defaults.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Put every setting back to its default value?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Result = new AppSettings();
            _grid.SelectedObject = Result;
            _grid.ExpandAllGridItems();
        };
        var openFile = new LinkLabel { Text = "Open settings.json", AutoSize = true, Padding = new Padding(0, 8, 20, 0) };
        openFile.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{settingsPath}\"") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        };
        buttons.Controls.AddRange([cancel, ok, defaults, openFile]);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(_grid);
        Controls.Add(buttons);

        if (newAlertForApp is not null)
            Shown += (_, _) => MessageBox.Show(this,
                $"An alert rule for '{newAlertForApp}' was added under 6. Alerts > Rules (CPU above 50 % for 2 minutes), and alerts were turned on. Adjust it, then click OK.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public AppSettings Result { get; private set; }
}
