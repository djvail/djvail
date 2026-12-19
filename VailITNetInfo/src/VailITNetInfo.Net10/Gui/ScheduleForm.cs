using System.ComponentModel;
using System.Diagnostics;
using VailITNetInfo.Reporting;
using VailITNetInfo.Scheduling;

namespace VailITNetInfo.Gui;

/// <summary>
/// Creates or removes the scheduled task. It builds the same command line you could type yourself
/// (shown at the bottom, ready to copy) and runs it, elevated if Windows requires that.
/// </summary>
public sealed class ScheduleForm : Form
{
    private readonly SaveOptions _save;
    private readonly TextBox _taskName = new() { Text = TaskOptions.DefaultTaskName, Width = 220 };
    private readonly CheckBox _daily = new() { Text = "Every day at", AutoSize = true, Checked = true };
    private readonly DateTimePicker _time = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Width = 70 };
    private readonly CheckBox _weekly = new() { Text = "Every week on", AutoSize = true };
    private readonly ComboBox _day = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly CheckBox _interval = new() { Text = "Every", AutoSize = true };
    private readonly NumericUpDown _minutes = new() { Minimum = 5, Maximum = 1440, Value = 60, Width = 65 };
    private readonly CheckBox _startup = new() { Text = "When Windows starts", AutoSize = true, Checked = true };
    private readonly CheckBox _logon = new() { Text = "When someone signs in", AutoSize = true };
    private readonly CheckBox _network = new() { Text = "When a network connects or disconnects", AutoSize = true, Checked = true };
    private readonly RadioButton _asSystem = new() { Text = "SYSTEM (runs whether or not anyone is signed in)", AutoSize = true, Checked = true };
    private readonly RadioButton _asUser = new() { Text = $"Me ({Environment.UserName}, only while I am signed in)", AutoSize = true };
    private readonly RadioButton _asAccount = new() { Text = "This account:", AutoSize = true };
    private readonly TextBox _account = new() { Width = 220, PlaceholderText = @"DOMAIN\svc-netinfo" };
    private readonly CheckBox _changesOnly = new() { Text = "Only save when settings changed", AutoSize = true, Checked = true };
    private readonly CheckBox _history = new() { Text = "Keep history copies", AutoSize = true, Checked = true };
    private readonly CheckBox _changeLog = new() { Text = "Write a change log", AutoSize = true, Checked = true };
    private readonly TextBox _command = new()
    {
        Multiline = true, ReadOnly = true, Height = 70, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9f), BackColor = SystemColors.Window,
    };

    public ScheduleForm(SaveOptions save)
    {
        _save = save;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);   // scale the fixed sizes below on high-DPI screens
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Scheduled task";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(10);

        _time.Value = DateTime.Today.AddHours(8);
        foreach (var day in Enum.GetValues<DayOfWeek>())
            _day.Items.Add(day);
        _day.SelectedItem = DayOfWeek.Monday;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill, Width = 640 };
        layout.Controls.Add(Row(new Label { Text = "Task name:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }, _taskName));

        layout.Controls.Add(Heading("Run it"));
        layout.Controls.Add(Row(_daily, _time));
        layout.Controls.Add(Row(_weekly, _day, new Label { Text = "at the same time", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }));
        layout.Controls.Add(Row(_interval, _minutes, new Label { Text = "minutes", AutoSize = true, Margin = new Padding(3, 6, 3, 3) }));
        layout.Controls.Add(Row(_startup, _logon));
        layout.Controls.Add(Row(_network));

        layout.Controls.Add(Heading("Run as"));
        layout.Controls.Add(Row(_asSystem));
        layout.Controls.Add(Row(_asUser));
        layout.Controls.Add(Row(_asAccount, _account));

        layout.Controls.Add(Heading("Save"));
        var where = save.Path ?? SaveOptions.DefaultFolder;
        layout.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(620, 0),
            Text = $"To {where}\\{save.Name} as {Cli.CommandLine.FormatList(save.Formats)} (change these in the main window).",
        });
        layout.Controls.Add(Row(_changesOnly, _history, _changeLog));

        layout.Controls.Add(Heading("Command line (what the buttons run; copy it to set up other computers)"));
        var commandPanel = new Panel { Width = 620, Height = 72 };
        commandPanel.Controls.Add(_command);
        layout.Controls.Add(commandPanel);

        var create = new Button { Text = "&Create task", AutoSize = true };
        var remove = new Button { Text = "&Remove task", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        create.Click += (_, _) => RunCommand(BuildCreateArguments(out _), "created");
        remove.Click += (_, _) => RunCommand($"/task:delete /taskname:{ScheduledTask.Quote(_taskName.Text.Trim())}", "removed");
        layout.Controls.Add(Row(create, remove, close));
        CancelButton = close;
        Controls.Add(layout);

        // Keep the command line up to date as the choices change.
        foreach (var control in new Control[] { _taskName, _account })
            control.TextChanged += (_, _) => UpdateCommand();
        foreach (var box in new[] { _daily, _weekly, _interval, _startup, _logon, _network, _changesOnly, _history, _changeLog })
            box.CheckedChanged += (_, _) => UpdateCommand();
        foreach (var radio in new[] { _asSystem, _asUser, _asAccount })
            radio.CheckedChanged += (_, _) => UpdateCommand();
        _time.ValueChanged += (_, _) => UpdateCommand();
        _minutes.ValueChanged += (_, _) => UpdateCommand();
        _day.SelectedIndexChanged += (_, _) => UpdateCommand();
        ResumeLayout(false);
        PerformLayout();
        UpdateCommand();
    }

    private static Label Heading(string text) =>
        new() { Text = text, AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold), Margin = new Padding(0, 12, 0, 2) };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(12, 0, 0, 0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private TaskOptions ReadTaskOptions()
    {
        var triggers = new List<TaskTrigger>();
        if (_daily.Checked) triggers.Add(TaskTrigger.Daily);
        if (_weekly.Checked) triggers.Add(TaskTrigger.Weekly);
        if (_interval.Checked) triggers.Add(TaskTrigger.Interval);
        if (_startup.Checked) triggers.Add(TaskTrigger.Startup);
        if (_logon.Checked) triggers.Add(TaskTrigger.Logon);
        if (_network.Checked) triggers.Add(TaskTrigger.NetworkChange);

        return new TaskOptions
        {
            TaskName = string.IsNullOrWhiteSpace(_taskName.Text) ? TaskOptions.DefaultTaskName : _taskName.Text.Trim(),
            Triggers = triggers,
            Time = TimeOnly.FromDateTime(_time.Value),
            Day = (DayOfWeek)(_day.SelectedItem ?? DayOfWeek.Monday),
            EveryMinutes = (int)_minutes.Value,
            RunAs = _asSystem.Checked ? "SYSTEM" : _asUser.Checked ? "user" : _account.Text.Trim(),
        };
    }

    private string BuildCreateArguments(out TaskOptions task)
    {
        task = ReadTaskOptions();
        var save = new SaveOptions
        {
            Path = _save.Path, Name = _save.Name, Formats = _save.Formats,
            ChangesOnly = _changesOnly.Checked, History = _history.Checked, ChangeLog = _changeLog.Checked,
        };
        return ScheduledTask.BuildCreateArguments(task, save, Log.DefaultPath, []);
    }

    private void UpdateCommand() =>
        _command.Text = $"\"{ScheduledTask.ExecutablePath}\" {BuildCreateArguments(out _)}";

    /// <summary>Runs VailITNetInfo.exe with the given arguments, asking for elevation if needed.</summary>
    private void RunCommand(string arguments, string verb)
    {
        var task = ReadTaskOptions();
        if (verb == "created" && task.Triggers.Count == 0)
        {
            MessageBox.Show(this, "Tick at least one 'Run it' option.", Text);
            return;
        }
        if (verb == "created" && task.NeedsPassword && !task.RunAs.Contains('\\') && !task.RunAs.Contains('@'))
        {
            MessageBox.Show(this, @"Enter the account as DOMAIN\name or name@domain.", Text);
            return;
        }

        var needsElevation = (verb == "removed" || task.NeedsAdministrator) && !ScheduledTask.IsAdministrator();
        var start = new ProcessStartInfo(ScheduledTask.ExecutablePath, arguments)
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            Verb = needsElevation ? "runas" : "",
        };

        try
        {
            using var process = Process.Start(start)!;
            process.WaitForExit();
            if (process.ExitCode == 0)
                MessageBox.Show(this, $"The scheduled task was {verb}.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, $"The task was not {verb} (exit code {process.ExitCode}). Details are in {Log.DefaultPath}.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // 1223 = the person chose "No" at the UAC prompt.
        }
    }
}
