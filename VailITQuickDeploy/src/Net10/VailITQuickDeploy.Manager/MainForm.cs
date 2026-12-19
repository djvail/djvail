using System.ServiceProcess;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Network;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Manager;

/// <summary>
/// The manager window. The layout is built in code (no .Designer.cs) so the whole UI can be read in one file.
/// Left: the servers (tick the ones to act on). Right: the configuration editor, network settings,
/// a scheduled-task builder, server details and an activity log.
/// </summary>
public sealed class MainForm : Form
{
    private readonly ManagerSettings _settings = ManagerSettings.Load();

    // The open configuration. The password is kept in memory only while the manager is open.
    private DeployConfig? _config;
    private string? _configPath;
    private string? _password;
    private bool _dirty;
    private bool _busy;

    // Servers
    private readonly ListView _servers = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };

    // Jobs tab
    private readonly ListBox _jobs = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly PropertyGrid _jobGrid = new() { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
    private readonly TextBox _inlineScript = CodeBox();
    private readonly TextBox _inlineSql = CodeBox();

    // Network tab
    private readonly PropertyGrid _netGrid = new() { Dock = DockStyle.Fill, ToolbarVisible = false };

    // Scheduled task tab
    private readonly ComboBox _taskKind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly ComboBox _taskJob = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly ComboBox _taskEvery = new() { Width = 220 };
    private readonly TextBox _taskTime = new() { Width = 220, Text = "02:00" };
    private readonly TextBox _taskOut = new() { Width = 420 };
    private readonly TextBox _taskName = new() { Width = 420 };
    private readonly TextBox _taskRunAs = new() { Width = 220, Text = "SYSTEM" };
    private readonly NumericUpDown _taskDelay = new() { Width = 80, Maximum = 720 };
    private readonly TextBox _taskCommand = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f), Height = 130, Width = 640 };

    // Details and activity
    private readonly TextBox _details = CodeBox(readOnly: true);
    private readonly TextBox _activity = CodeBox(readOnly: true);
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };

    public MainForm()
    {
        Text = $"{AppInfo.ProductName} Manager ({AppInfo.Edition})";
        Size = new Size(1280, 800);
        StartPosition = FormStartPosition.CenterScreen;
        BuildMenu();
        BuildLayout();
        foreach (var s in _settings.Servers) AddServerRow(s);
        UpdateTitle();
        Shown += async (_, _) => await RefreshStatusAsync();
        FormClosing += (_, e) => { if (!ConfirmDiscard()) e.Cancel = true; else _settings.Save(); };
    }

    // ================================================================ layout

    private void BuildMenu()
    {
        var menu = new MenuStrip();
        menu.Items.Add(MenuOf("&File",
            Item("&New configuration...", NewConfig, Keys.Control | Keys.N),
            Item("&Open configuration...", OpenConfig, Keys.Control | Keys.O),
            Item("&Save", () => SaveConfig(false), Keys.Control | Keys.S),
            Item("Save &as...", () => SaveConfig(true)),
            Item("Change &password...", ChangePassword),
            new ToolStripSeparator(),
            Item("&Import JSON...", ImportJson),
            Item("&Export JSON (clear text)...", ExportJson),
            new ToolStripSeparator(),
            Item("E&xit", Close)));
        menu.Items.Add(MenuOf("&Servers",
            Item("&Add servers...", AddServers),
            Item("Import list from &file...", ImportServerList),
            Item("&Remove selected", RemoveServers),
            Item("Tick &all / none", ToggleAllServers),
            new ToolStripSeparator(),
            Item("Re&fresh status", async () => await RefreshStatusAsync(), Keys.F5)));
        menu.Items.Add(MenuOf("&Deploy",
            Item("&Install / upgrade service on ticked servers", async () => await InstallAsync()),
            Item("Push &configuration + password", async () => await PushAsync(config: true, password: true)),
            Item("Push configuration only", async () => await PushAsync(config: true, password: false)),
            Item("Push password only", async () => await PushAsync(config: false, password: true)),
            new ToolStripSeparator(),
            Item("&Start service", async () => await ForEachServerAsync("Start", (s, log, ct) => s.StartAsync(ct))),
            Item("S&top service", async () => await ForEachServerAsync("Stop", (s, log, ct) => s.StopAsync(ct))),
            Item("&Uninstall service", async () => await UninstallAsync())));
        menu.Items.Add(MenuOf("&Run",
            Item("Run &selected job on ticked servers", async () => await SendAsync(AgentCommand.RunJob), Keys.F9),
            Item("Run &all jobs on ticked servers", async () => await SendAsync(AgentCommand.RunAll)),
            Item("Collect &network settings on ticked servers", async () => await SendAsync(AgentCommand.NetInfo))));
        menu.Items.Add(MenuOf("&Tools",
            Item("Collect network settings on &this PC...", CollectLocalNetInfo),
            Item("&Settings...", EditSettings),
            Item("&About", () => MessageBox.Show(this,
                $"{AppInfo.ProductName} {AppInfo.Version}\n{AppInfo.Edition} edition\n\nConfiguration files are shared by both editions.", "About"))));
        MainMenuStrip = menu;

        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        tools.Items.AddRange([
            ToolButton("Open", OpenConfig), ToolButton("Save", () => SaveConfig(false)), new ToolStripSeparator(),
            ToolButton("Add servers", AddServers), ToolButton("Refresh", async () => await RefreshStatusAsync()), new ToolStripSeparator(),
            ToolButton("Install / upgrade", async () => await InstallAsync()),
            ToolButton("Push config + password", async () => await PushAsync(true, true)), new ToolStripSeparator(),
            ToolButton("Run selected job", async () => await SendAsync(AgentCommand.RunJob)),
            ToolButton("Collect network info", async () => await SendAsync(AgentCommand.NetInfo)),
        ]);

        var status = new StatusStrip();
        status.Items.Add(_statusText);

        Controls.Add(BuildMain());
        Controls.Add(tools);
        Controls.Add(menu);
        Controls.Add(status);
    }

    private void BuildLayout()
    {
        _servers.Columns.Add("Server", 130);
        _servers.Columns.Add("Service", 80);
        _servers.Columns.Add("Edition", 80);
        _servers.Columns.Add("Password", 70);
        _servers.Columns.Add("Configuration", 160);
        _servers.Columns.Add("Heartbeat", 120);
        _servers.Columns.Add("Last result", 260);
        _servers.SelectedIndexChanged += (_, _) => ShowSelectedServerDetails();

        _jobs.SelectedIndexChanged += (_, _) => ShowSelectedJob();
        _jobGrid.PropertyValueChanged += (_, _) => { MarkDirty(); RefreshJobList(keepSelection: true); };
        _netGrid.PropertyValueChanged += (_, _) => MarkDirty();
        _inlineScript.TextChanged += (_, _) => { if (SelectedJob is { } j && j.Script.Inline != _inlineScript.Text) { j.Script.Inline = _inlineScript.Text; MarkDirty(); } };
        _inlineSql.TextChanged += (_, _) => { if (SelectedJob is { } j && j.Sql.Inline != _inlineSql.Text) { j.Sql.Inline = _inlineSql.Text; MarkDirty(); } };
    }

    private Control BuildMain()
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 520, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(_servers);
        split.Panel1.Controls.Add(new Label { Text = "Servers - tick the ones to act on; select one to see its details", Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft });

        _tabs.TabPages.Add(JobsTab());
        _tabs.TabPages.Add(Tab("Network info", NetworkTab()));
        _tabs.TabPages.Add(Tab("Scheduled task", ScheduleTab()));
        _tabs.TabPages.Add(Tab("Server details", _details));
        _tabs.TabPages.Add(Tab("Activity", _activity));
        split.Panel2.Controls.Add(_tabs);
        return split;
    }

    private TabPage JobsTab()
    {
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 64, FlowDirection = FlowDirection.LeftToRight };
        buttons.Controls.AddRange([
            SmallButton("Add", AddJob), SmallButton("Duplicate", DuplicateJob), SmallButton("Remove", RemoveJob),
            SmallButton("Up", () => MoveJob(-1)), SmallButton("Down", () => MoveJob(1)),
        ]);
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_jobs);
        left.Controls.Add(buttons);

        var editors = new TabControl { Dock = DockStyle.Fill };
        editors.TabPages.Add(Tab("Settings", _jobGrid));
        editors.TabPages.Add(Tab("Inline script (used when Script > Path is empty)", _inlineScript));
        editors.TabPages.Add(Tab("Inline SQL (used when SQL > ScriptPath is empty)", _inlineSql));

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 220, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(editors);
        return Tab("Jobs", split);
    }

    private Control NetworkTab()
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40 };
        buttons.Controls.AddRange([
            SmallButton("Collect on this PC now...", CollectLocalNetInfo, 200),
            SmallButton("Collect on ticked servers now", async () => await SendAsync(AgentCommand.NetInfo), 220),
        ]);
        panel.Controls.Add(_netGrid);
        panel.Controls.Add(buttons);
        panel.Controls.Add(new Label
        {
            Dock = DockStyle.Top, Height = 40,
            Text = "How the service collects network settings (part of the configuration - push it to apply). " +
                   "For a share, give the computer accounts (DOMAIN\\SERVER$) write access, or use a scheduled task run as a user.",
        });
        return panel;
    }

    private Control ScheduleTab()
    {
        _taskKind.Items.AddRange(["Collect network settings (netinfo)", "Run a job (run)"]);
        _taskKind.SelectedIndex = 0;
        _taskEvery.Items.AddRange(["daily", "hourly", "hourly:4", "minute:30", "weekly:MON", "weekly:MON,WED,FRI", "monthly:1", "onstart", "onlogon"]);
        _taskEvery.Text = "daily";
        foreach (var c in new Control[] { _taskKind, _taskJob, _taskEvery, _taskTime, _taskOut, _taskName, _taskRunAs, _taskDelay })
        {
            c.TextChanged += (_, _) => UpdateTaskCommand();
            if (c is ComboBox cb) cb.SelectedIndexChanged += (_, _) => UpdateTaskCommand();
        }
        _taskDelay.ValueChanged += (_, _) => UpdateTaskCommand();

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(8) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control control)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) });
            grid.Controls.Add(control);
        }
        Row("Task", _taskKind);
        Row("Job (for 'run')", _taskJob);
        Row("Every", _taskEvery);
        Row("Start time (HH:mm)", _taskTime);
        Row("Random delay (minutes)", _taskDelay);
        Row("Save to (netinfo --out)", _taskOut);
        Row("Task name", _taskName);
        Row("Run as", _taskRunAs);
        Row("Command", _taskCommand);
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([
            SmallButton("Copy command", () => { if (_taskCommand.Text.Length > 0) Clipboard.SetText(_taskCommand.Text); }, 120),
            SmallButton("Create on ticked servers", async () => await CreateTasksAsync(), 190),
        ]);
        Row("", buttons);
        grid.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 12, 3, 3),
            Text = "The task runs VailITQuickDeploy.exe on each server. 'run' tasks use the password stored on the server (Push password). " +
                   "Running as a domain user? You will be asked for that user's password when the tasks are created. " +
                   "Same thing on one server from the command line: VailITQuickDeploy.exe schedule --task netinfo --every daily --time 02:00 --out \\\\server\\share",
        });
        grid.SetColumnSpan(grid.Controls[^1], 2);
        UpdateTaskCommand();
        return grid;
    }

    // ================================================================ configuration file

    private DeployJob? SelectedJob => _jobs.SelectedItem as DeployJob;

    private void NewConfig()
    {
        if (!ConfirmDiscard()) return;
        string? password = Dialogs.AskPassword(this, "New configuration", "Choose the password that protects this configuration. Every server needs the same password to run it.", confirm: true);
        if (password is null) return;
        _config = new DeployConfig { ConfigName = "New configuration" };
        _config.Jobs.Add(new DeployJob { Name = "Example job" });
        _password = password;
        _configPath = null;
        _dirty = true;
        LoadConfigIntoUi();
    }

    private void OpenConfig()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog { Filter = "VailITQuickDeploy configuration (*.vqd)|*.vqd|All files|*.*", FileName = _settings.LastConfigPath };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        OpenConfigFile(dlg.FileName);
    }

    private void OpenConfigFile(string path)
    {
        while (true)
        {
            string? password = Dialogs.AskPassword(this, "Open configuration", $"Password for {Path.GetFileName(path)}:", confirm: false);
            if (password is null) return;
            try
            {
                _config = ConfigStore.Load(path, password);
                _password = password;
                _configPath = path;
                _dirty = false;
                _settings.LastConfigPath = path;
                LoadConfigIntoUi();
                Activity($"Opened {path}");
                return;
            }
            catch (WrongPasswordException ex) { MessageBox.Show(this, ex.Message, "Open configuration"); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Open configuration");
                return;
            }
        }
    }

    private bool SaveConfig(bool saveAs)
    {
        if (_config is null || _password is null) return false;
        if (saveAs || _configPath is null)
        {
            using var dlg = new SaveFileDialog { Filter = "VailITQuickDeploy configuration (*.vqd)|*.vqd", FileName = _configPath ?? "config.vqd" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            _configPath = dlg.FileName;
        }
        ConfigStore.Save(_config, _configPath, _password);
        _settings.LastConfigPath = _configPath;
        _dirty = false;
        UpdateTitle();
        Activity($"Saved {_configPath}");
        return true;
    }

    private void ChangePassword()
    {
        if (!RequireConfig()) return;
        string? password = Dialogs.AskPassword(this, "Change password", "New password for this configuration. Push configuration + password to every server afterwards.", confirm: true);
        if (password is null) return;
        _password = password;
        MarkDirty();
    }

    private void ImportJson()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string? password = Dialogs.AskPassword(this, "Import JSON", "Choose the password that will protect this configuration:", confirm: true);
        if (password is null) return;
        try
        {
            _config = ConfigStore.FromJson(File.ReadAllText(dlg.FileName));
            _password = password;
            _configPath = null;
            _dirty = true;
            LoadConfigIntoUi();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { MessageBox.Show(this, ex.Message, "Import JSON"); }
    }

    private void ExportJson()
    {
        if (!RequireConfig()) return;
        if (MessageBox.Show(this, "The JSON file contains every password in clear text. Continue?", "Export JSON", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "config.json" };
        if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, ConfigStore.ToJson(_config!));
    }

    private void LoadConfigIntoUi()
    {
        RefreshJobList(keepSelection: false);
        _netGrid.SelectedObject = _config?.NetworkInfo;
        if (_jobs.Items.Count > 0) _jobs.SelectedIndex = 0; else ShowSelectedJob();
        UpdateTitle();
        UpdateTaskCommand();
    }

    private void RefreshJobList(bool keepSelection)
    {
        var selected = SelectedJob;
        _jobs.BeginUpdate();
        _jobs.Items.Clear();
        if (_config is not null) foreach (var j in _config.Jobs) _jobs.Items.Add(j);
        if (keepSelection && selected is not null) _jobs.SelectedItem = selected;
        _jobs.EndUpdate();

        string? currentJob = _taskJob.SelectedItem as string;
        _taskJob.Items.Clear();
        if (_config is not null) foreach (var j in _config.Jobs) _taskJob.Items.Add(j.Name);
        if (currentJob is not null && _taskJob.Items.Contains(currentJob)) _taskJob.SelectedItem = currentJob;
        else if (_taskJob.Items.Count > 0) _taskJob.SelectedIndex = 0;
    }

    private void ShowSelectedJob()
    {
        var job = SelectedJob;
        _jobGrid.SelectedObject = job;
        _inlineScript.Enabled = _inlineSql.Enabled = job is not null;
        _inlineScript.Text = job?.Script.Inline ?? "";
        _inlineSql.Text = job?.Sql.Inline ?? "";
    }

    private void AddJob()
    {
        if (!RequireConfig()) return;
        var job = new DeployJob { Name = $"Job {_config!.Jobs.Count + 1}" };
        _config.Jobs.Add(job);
        RefreshJobList(false);
        _jobs.SelectedItem = job;
        MarkDirty();
    }

    private void DuplicateJob()
    {
        if (SelectedJob is not { } job) return;
        var copy = ConfigStore.FromJson(ConfigStore.ToJson(new DeployConfig { Jobs = [job] })).Jobs[0];
        copy.Id = Guid.NewGuid().ToString("N")[..12];
        copy.Name = job.Name + " (copy)";
        _config!.Jobs.Insert(_config.Jobs.IndexOf(job) + 1, copy);
        RefreshJobList(false);
        _jobs.SelectedItem = copy;
        MarkDirty();
    }

    private void RemoveJob()
    {
        if (SelectedJob is not { } job) return;
        if (MessageBox.Show(this, $"Remove job '{job.Name}'?", "Remove job", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        _config!.Jobs.Remove(job);
        RefreshJobList(false);
        ShowSelectedJob();
        MarkDirty();
    }

    private void MoveJob(int delta)
    {
        if (SelectedJob is not { } job) return;
        int i = _config!.Jobs.IndexOf(job), j = i + delta;
        if (j < 0 || j >= _config.Jobs.Count) return;
        (_config.Jobs[i], _config.Jobs[j]) = (_config.Jobs[j], _config.Jobs[i]);   // tuple swap
        RefreshJobList(false);
        _jobs.SelectedItem = job;
        MarkDirty();
    }

    // ================================================================ servers

    private void AddServers()
    {
        string? text = Dialogs.AskText(this, "Add servers", "Server names, one per line (or separated by commas). Use '.' or this PC's name for this computer.", multiline: true);
        if (text is null) return;
        AddServerNames(text.Split(['\r', '\n', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    private void ImportServerList()
    {
        using var dlg = new OpenFileDialog { Filter = "Text or CSV (*.txt;*.csv)|*.txt;*.csv|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        // First column of each line; lines starting with # are ignored.
        AddServerNames(File.ReadAllLines(dlg.FileName).Where(l => !l.TrimStart().StartsWith('#')).Select(l => l.Split(',', ';', '\t')[0].Trim()).Where(s => s.Length > 0));
    }

    private void AddServerNames(IEnumerable<string> names)
    {
        foreach (var name in names.Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_settings.Servers.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            _settings.Servers.Add(name);
            AddServerRow(name);
        }
        _settings.Save();
        _ = RefreshStatusAsync();
    }

    private void AddServerRow(string name)
    {
        var item = new ListViewItem(name) { Checked = true, Tag = name };
        for (int i = 1; i < _servers.Columns.Count; i++) item.SubItems.Add("");
        _servers.Items.Add(item);
    }

    private void RemoveServers()
    {
        foreach (ListViewItem item in _servers.SelectedItems)
        {
            _settings.Servers.RemoveAll(s => s.Equals((string)item.Tag!, StringComparison.OrdinalIgnoreCase));
            _servers.Items.Remove(item);
        }
        _settings.Save();
    }

    private void ToggleAllServers()
    {
        bool check = _servers.Items.Cast<ListViewItem>().Any(i => !i.Checked);
        foreach (ListViewItem item in _servers.Items) item.Checked = check;
    }

    private List<RemoteServer> TickedServers() =>
        _servers.CheckedItems.Cast<ListViewItem>().Select(i => new RemoteServer((string)i.Tag!, _settings)).ToList();

    private ListViewItem? RowFor(string server) =>
        _servers.Items.Cast<ListViewItem>().FirstOrDefault(i => string.Equals((string)i.Tag!, server, StringComparison.OrdinalIgnoreCase));

    private async Task RefreshStatusAsync()
    {
        var all = _servers.Items.Cast<ListViewItem>().Select(i => new RemoteServer((string)i.Tag!, _settings)).ToList();
        SetStatus($"Refreshing {all.Count} server(s)...");
        using var gate = new SemaphoreSlim(Math.Max(1, _settings.MaxParallel));
        await Task.WhenAll(all.Select(async server =>
        {
            await gate.WaitAsync();
            try
            {
                var (service, status) = await Task.Run(() => (server.GetServiceStatus(), server.ReadStatus()));
                BeginInvoke(() => ShowServerRow(server.Name, service, status));
            }
            catch (Exception ex)
            {
                BeginInvoke(() => ShowUnreachable(server.Name, ex.InnerException?.Message ?? ex.Message));
            }
            finally { gate.Release(); }
        }));
        SetStatus($"Status refreshed at {DateTime.Now:T}.");
        ShowSelectedServerDetails();
    }

    private void ShowServerRow(string name, ServiceControllerStatus? service, AgentStatus? status)
    {
        if (RowFor(name) is not { } row) return;
        row.SubItems[1].Text = service?.ToString() ?? "not installed";
        row.SubItems[2].Text = status is null ? "" : $"{status.Edition} {status.Version}";
        row.SubItems[3].Text = status is null ? "" : status.PasswordSet ? "set" : "MISSING";
        row.SubItems[4].Text = status is null ? "" : status.ConfigLoaded ? $"{status.ConfigName} ({status.JobCount})" : status.ConfigError;
        row.SubItems[5].Text = Local(status?.HeartbeatUtc);
        var last = status?.Jobs.Where(j => j.LastStartUtc.Length > 0).OrderByDescending(j => j.LastStartUtc).FirstOrDefault();
        row.SubItems[6].Text = last is null ? status?.NetInfoLastResult ?? "" : $"{last.JobName}: {(last.Success is null ? "running" : last.Success.Value ? "OK" : "FAILED")} {last.Summary}";
        bool healthy = service == ServiceControllerStatus.Running && status is { PasswordSet: true, ConfigLoaded: true };
        row.ForeColor = service is null ? Color.Gray : healthy ? SystemColors.WindowText : Color.DarkRed;
    }

    private void ShowUnreachable(string name, string error)
    {
        if (RowFor(name) is not { } row) return;
        row.SubItems[1].Text = "unreachable";
        for (int i = 2; i < row.SubItems.Count; i++) row.SubItems[i].Text = "";
        row.SubItems[6].Text = error;
        row.ForeColor = Color.DarkRed;
    }

    private async void ShowSelectedServerDetails()
    {
        if (_servers.SelectedItems.Count == 0) return;
        var server = new RemoteServer((string)_servers.SelectedItems[0].Tag!, _settings);
        _details.Text = $"Reading {server.Name}...";
        string text = await Task.Run(() =>
        {
            try
            {
                var status = server.ReadStatus();
                var lines = new List<string> { $"Server       : {server.Name}", $"Data folder  : {server.Data.Root}" };
                if (status is null) lines.Add("No status.json (service not installed, never started, or no access).");
                else
                {
                    lines.Add($"Edition      : {status.Edition} {status.Version}   State: {status.State}");
                    lines.Add($"Started      : {Local(status.ServiceStartedUtc)}   Heartbeat: {Local(status.HeartbeatUtc)}");
                    lines.Add($"Password set : {status.PasswordSet}");
                    lines.Add($"Config       : {(status.ConfigLoaded ? $"{status.ConfigName}, {status.JobCount} job(s) for this server" : status.ConfigError)}");
                    lines.Add($"Running      : {string.Join(", ", status.RunningJobs)}");
                    lines.Add($"Net info     : {Local(status.NetInfoLastUtc)} {status.NetInfoLastResult}");
                    foreach (var j in status.Jobs)
                        lines.Add($"Job          : {j.JobName} | {(j.Success is null ? "running" : j.Success.Value ? "OK" : "FAILED")} | {Local(j.LastStartUtc)} | {j.Summary} | {j.LogFile}");
                }
                lines.Add("");
                lines.Add(server.ReadRecentLogs());
                return string.Join("\r\n", lines);
            }
            catch (Exception ex) { return $"{server.Name}: {ex.Message}"; }
        });
        _details.Text = text;
    }

    // ================================================================ actions on ticked servers

    private async Task InstallAsync()
    {
        bool push = _config is not null && _password is not null &&
            MessageBox.Show(this, "Also push the open configuration and its password after installing?", "Install / upgrade",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        byte[]? encrypted = push ? EncryptCurrent() : null;
        await ForEachServerAsync("Install / upgrade", async (server, log, ct) =>
        {
            await server.InstallOrUpgradeAsync(log, ct);
            if (encrypted is not null)
            {
                server.PushPassword(_password!);
                server.PushConfig(encrypted);
                log("Configuration and password delivered.");
            }
        });
    }

    private async Task UninstallAsync()
    {
        if (MessageBox.Show(this, "Remove the service from the ticked servers?", "Uninstall", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        await ForEachServerAsync("Uninstall", (s, log, ct) => s.UninstallAsync(log, ct));
    }

    private async Task PushAsync(bool config, bool password)
    {
        if (!RequireConfig()) return;
        if (_dirty && MessageBox.Show(this, "Save the configuration before pushing it?", "Push", MessageBoxButtons.YesNo) == DialogResult.Yes && !SaveConfig(false)) return;
        byte[]? encrypted = config ? EncryptCurrent() : null;
        string pw = _password!;
        await ForEachServerAsync("Push", (server, log, ct) =>
        {
            if (password) { server.PushPassword(pw); log("Password delivered (encrypted for this server only)."); }   // first, so the config opens at once
            if (encrypted is not null) { server.PushConfig(encrypted); log("Configuration delivered."); }
            return Task.CompletedTask;
        });
    }

    private async Task SendAsync(string action)
    {
        if (!RequireConfig()) return;
        string job = "";
        if (action == AgentCommand.RunJob)
        {
            if (SelectedJob is null) { MessageBox.Show(this, "Select a job on the Jobs tab first.", "Run job"); return; }
            job = SelectedJob.Id;
        }
        var command = AgentCommand.Create(action, job);
        string pw = _password!;
        string what = action == AgentCommand.RunJob ? $"job '{SelectedJob!.Name}'" : action;
        await ForEachServerAsync($"Run {what}", (server, log, ct) =>
        {
            server.Send(command, pw);
            log("Command delivered; the service starts it within a few seconds. Refresh (F5) to see the result.");
            return Task.CompletedTask;
        });
    }

    private async Task CreateTasksAsync()
    {
        var options = BuildTaskOptions();
        if (options is null) return;
        if (!options.RunAs.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase))
        {
            options.RunAsPassword = Dialogs.AskPassword(this, "Scheduled task", $"Password for {options.RunAs}:", confirm: false);
            if (options.RunAsPassword is null) return;
        }
        await ForEachServerAsync("Create scheduled task", async (server, log, ct) =>
        {
            var (code, output) = await Task.Run(() => server.CreateScheduledTask(options), ct);
            if (code != 0) throw new InvalidOperationException(output);
            log(output);
        });
    }

    /// <summary>Runs an action on every ticked server, several at a time, logging to the Activity tab.</summary>
    private async Task ForEachServerAsync(string title, Func<RemoteServer, Action<string>, CancellationToken, Task> action)
    {
        var servers = TickedServers();
        if (servers.Count == 0) { MessageBox.Show(this, "Tick at least one server.", title); return; }
        if (_busy) { MessageBox.Show(this, "Another operation is still running.", title); return; }
        _busy = true;
        _tabs.SelectedIndex = _tabs.TabPages.Count - 1;   // Activity
        Activity($"--- {title}: {servers.Count} server(s)");
        int ok = 0, failed = 0;
        using var gate = new SemaphoreSlim(Math.Max(1, _settings.MaxParallel));
        try
        {
            await Task.WhenAll(servers.Select(async server =>
            {
                await gate.WaitAsync();
                try
                {
                    void Log(string line) => BeginInvoke(() => Activity($"[{server.Name}] {line}"));
                    await action(server, Log, CancellationToken.None);
                    Interlocked.Increment(ref ok);
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    BeginInvoke(() => Activity($"[{server.Name}] FAILED: {ex.Message}"));
                }
                finally { gate.Release(); }
            }));
        }
        finally { _busy = false; }
        Activity($"--- {title} finished: {ok} succeeded, {failed} failed.");
        await RefreshStatusAsync();
    }

    // ================================================================ network info and scheduled tasks

    private void CollectLocalNetInfo()
    {
        using var dlg = new FolderBrowserDialog { Description = "Save the network settings to (local folder or network share):", UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var settings = _config?.NetworkInfo is { } n ? ConfigStore.FromJson(ConfigStore.ToJson(new DeployConfig { NetworkInfo = n })).NetworkInfo : new NetworkInfoSettings();
        settings.OutputFolder = dlg.SelectedPath;
        try
        {
            Cursor = Cursors.WaitCursor;
            var snapshot = NetworkInfoCollector.Collect(settings.IncludeAllAdapters, settings.IncludeIpconfigAll);
            var result = NetworkInfoWriter.Save(snapshot, settings, dlg.SelectedPath);
            Activity($"Network settings of {Environment.MachineName} saved: {string.Join(", ", result.Files)}" +
                     (result.Changes.Count > 0 ? $" ({result.Changes.Count} change(s) since last time)" : ""));
            _details.Text = NetworkInfoWriter.RenderText(snapshot).ReplaceLineEndings("\r\n");
            _tabs.SelectedIndex = 3;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Collect network settings"); }
        finally { Cursor = Cursors.Default; }
    }

    private ScheduledTaskOptions? BuildTaskOptions()
    {
        bool netinfo = _taskKind.SelectedIndex == 0;
        string job = _taskJob.SelectedItem as string ?? "";
        if (!netinfo && job.Length == 0) return null;
        string args = netinfo
            ? "netinfo --quiet" + (_taskOut.Text.Trim().Length > 0 ? " --out " + ScheduledTaskBuilder.QuoteArgument(_taskOut.Text.Trim().TrimEnd('\\')) : "")
            : $"run --stored-password --quiet --job {ScheduledTaskBuilder.QuoteArgument(job)}";
        string defaultName = netinfo ? @"VailITQuickDeploy\NetInfo" : $@"VailITQuickDeploy\Run {job}";
        if (_taskName.Tag as string != defaultName && (_taskName.Text.Length == 0 || _taskName.Text == _taskName.Tag as string))
        {
            _taskName.Tag = defaultName;
            _taskName.Text = defaultName;
        }
        return new ScheduledTaskOptions
        {
            TaskName = _taskName.Text.Trim().Length > 0 ? _taskName.Text.Trim() : defaultName,
            ExePath = Path.Combine(_settings.InstallFolder, AppInfo.ExeName),
            Arguments = args,
            Every = _taskEvery.Text.Trim(),
            StartTime = _taskTime.Text.Trim(),
            RunAs = _taskRunAs.Text.Trim().Length > 0 ? _taskRunAs.Text.Trim() : "SYSTEM",
            RandomDelayMinutes = (int)_taskDelay.Value,
        };
    }

    private void UpdateTaskCommand()
    {
        try
        {
            var o = BuildTaskOptions();
            if (o is null) { _taskCommand.Text = "(pick a job)"; return; }
            o.RunAsPassword = o.RunAs.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) ? null : "<password>";
            var create = ScheduledTaskBuilder.BuildCreateArguments(o, hidePassword: true);
            string run = ScheduledTaskBuilder.BuildTaskRun(o);
            _taskCommand.Text =
                "REM Create on this computer:\r\n" + ScheduledTaskBuilder.ToCommandLine(create) + "\r\n\r\n" +
                "REM Create on another server:\r\n" + ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.ForRemote(create, "SERVER01")) + "\r\n\r\n" +
                "REM Run now / remove:\r\n" + ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildRunArguments(o.TaskName)) + "\r\n" +
                ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildDeleteArguments(o.TaskName)) +
                (run.Length > ScheduledTaskBuilder.MaxTaskRunLength ? $"\r\n\r\nWARNING: the task command is {run.Length} characters; schtasks allows {ScheduledTaskBuilder.MaxTaskRunLength}." : "");
        }
        catch (ArgumentException ex) { _taskCommand.Text = ex.Message; }
    }

    private void EditSettings()
    {
        var copy = new ManagerSettings
        {
            Servers = _settings.Servers, PackageFolder = _settings.PackageFolder, InstallFolder = _settings.InstallFolder,
            RemoteDataFolder = _settings.RemoteDataFolder, MaxParallel = _settings.MaxParallel, LastConfigPath = _settings.LastConfigPath,
        };
        if (!Dialogs.EditObject(this, "Manager settings", copy)) return;
        _settings.PackageFolder = copy.PackageFolder;
        _settings.InstallFolder = copy.InstallFolder;
        _settings.RemoteDataFolder = copy.RemoteDataFolder;
        _settings.MaxParallel = Math.Clamp(copy.MaxParallel, 1, 64);
        _settings.Save();
        UpdateTaskCommand();
    }

    // ================================================================ helpers

    private byte[] EncryptCurrent() => VaultCrypto.EncryptString(ConfigStore.ToJson(_config!), _password!);

    private bool RequireConfig()
    {
        if (_config is not null && _password is not null) return true;
        MessageBox.Show(this, "Open or create a configuration first (File menu).", AppInfo.ProductName);
        return false;
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var answer = MessageBox.Show(this, "Save changes to the configuration?", AppInfo.ProductName, MessageBoxButtons.YesNoCancel);
        return answer == DialogResult.No || (answer == DialogResult.Yes && SaveConfig(false));
    }

    private void MarkDirty() { _dirty = true; UpdateTitle(); }

    private void UpdateTitle()
    {
        string name = _config is null ? "no configuration open" : $"{_config.ConfigName} - {_configPath ?? "(not saved)"}{(_dirty ? " *" : "")}";
        Text = $"{AppInfo.ProductName} Manager ({AppInfo.Edition}) - {name}";
        SetStatus(_config is null ? "File > Open configuration, or File > New configuration." : $"{_config.Jobs.Count} job(s).");
    }

    private void SetStatus(string text) => _statusText.Text = text;

    private void Activity(string line) => _activity.AppendText($"{DateTime.Now:HH:mm:ss} {line}\r\n");

    private static string Local(string? utc) =>
        DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime().ToString("g") : "";

    private static TextBox CodeBox(bool readOnly = false) => new()
    {
        Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true,
        Font = new Font("Consolas", 9.5f), ReadOnly = readOnly, BackColor = SystemColors.Window,
    };

    private static TabPage Tab(string title, Control content)
    {
        var page = new TabPage(title);
        page.Controls.Add(content);
        return page;
    }

    private static ToolStripMenuItem MenuOf(string text, params ToolStripItem[] items)
    {
        var menu = new ToolStripMenuItem(text);
        menu.DropDownItems.AddRange(items);
        return menu;
    }

    private static ToolStripMenuItem Item(string text, Action onClick, Keys keys = Keys.None) =>
        new(text, null, (_, _) => onClick()) { ShortcutKeys = keys };

    private static ToolStripButton ToolButton(string text, Action onClick) => new(text, null, (_, _) => onClick());

    private static Button SmallButton(string text, Action onClick, int width = 90)
    {
        var b = new Button { Text = text, Width = width, Height = 26 };
        b.Click += (_, _) => onClick();
        return b;
    }
}
