using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Network;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Manager
{
    /// <summary>
    /// The manager window (same layout and features as the .NET 10 edition, written in C# 7.3).
    /// </summary>
    public sealed class MainForm : Form
    {
        private readonly ManagerSettings _settings = ManagerSettings.Load();

        private DeployConfig _config;
        private string _configPath;
        private string _password;
        private bool _dirty;
        private bool _busy;

        private readonly ListView _servers = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };

        private readonly ListBox _jobs = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly PropertyGrid _jobGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
        private readonly TextBox _inlineScript = CodeBox(false);
        private readonly TextBox _inlineSql = CodeBox(false);

        private readonly PropertyGrid _netGrid = new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false };

        private readonly ComboBox _taskKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        private readonly ComboBox _taskJob = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        private readonly ComboBox _taskEvery = new ComboBox { Width = 220 };
        private readonly TextBox _taskTime = new TextBox { Width = 220, Text = "02:00" };
        private readonly TextBox _taskOut = new TextBox { Width = 420 };
        private readonly TextBox _taskName = new TextBox { Width = 420 };
        private readonly TextBox _taskRunAs = new TextBox { Width = 220, Text = "SYSTEM" };
        private readonly NumericUpDown _taskDelay = new NumericUpDown { Width = 80, Maximum = 720 };
        private readonly TextBox _taskCommand = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f), Height = 130, Width = 640 };

        private readonly TextBox _details = CodeBox(true);
        private readonly TextBox _activity = CodeBox(true);
        private readonly ToolStripStatusLabel _statusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };

        public MainForm()
        {
            Text = AppInfo.ProductName + " Manager (" + AppInfo.Edition + ")";
            Size = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;
            BuildMenu();
            BuildLayout();
            foreach (var s in _settings.Servers) AddServerRow(s);
            UpdateTitle();
            Shown += async (s, e) => await RefreshStatusAsync();
            FormClosing += (s, e) => { if (!ConfirmDiscard()) e.Cancel = true; else _settings.Save(); };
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
                Item("Push &configuration + password", async () => await PushAsync(true, true)),
                Item("Push configuration only", async () => await PushAsync(true, false)),
                Item("Push password only", async () => await PushAsync(false, true)),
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
                    AppInfo.ProductName + " " + AppInfo.Version + "\n" + AppInfo.Edition + " edition\n\nConfiguration files are shared by both editions.", "About"))));
            MainMenuStrip = menu;

            var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            tools.Items.AddRange(new ToolStripItem[]
            {
                ToolButton("Open", OpenConfig), ToolButton("Save", () => SaveConfig(false)), new ToolStripSeparator(),
                ToolButton("Add servers", AddServers), ToolButton("Refresh", async () => await RefreshStatusAsync()), new ToolStripSeparator(),
                ToolButton("Install / upgrade", async () => await InstallAsync()),
                ToolButton("Push config + password", async () => await PushAsync(true, true)), new ToolStripSeparator(),
                ToolButton("Run selected job", async () => await SendAsync(AgentCommand.RunJob)),
                ToolButton("Collect network info", async () => await SendAsync(AgentCommand.NetInfo)),
            });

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
            _servers.SelectedIndexChanged += (s, e) => ShowSelectedServerDetails();

            _jobs.SelectedIndexChanged += (s, e) => ShowSelectedJob();
            _jobGrid.PropertyValueChanged += (s, e) => { MarkDirty(); RefreshJobList(true); };
            _netGrid.PropertyValueChanged += (s, e) => MarkDirty();
            _inlineScript.TextChanged += (s, e) =>
            {
                var j = SelectedJob;
                if (j != null && j.Script.Inline != _inlineScript.Text) { j.Script.Inline = _inlineScript.Text; MarkDirty(); }
            };
            _inlineSql.TextChanged += (s, e) =>
            {
                var j = SelectedJob;
                if (j != null && j.Sql.Inline != _inlineSql.Text) { j.Sql.Inline = _inlineSql.Text; MarkDirty(); }
            };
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
            buttons.Controls.AddRange(new Control[]
            {
                SmallButton("Add", AddJob), SmallButton("Duplicate", DuplicateJob), SmallButton("Remove", RemoveJob),
                SmallButton("Up", () => MoveJob(-1)), SmallButton("Down", () => MoveJob(1)),
            });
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
            buttons.Controls.AddRange(new Control[]
            {
                SmallButton("Collect on this PC now...", CollectLocalNetInfo, 200),
                SmallButton("Collect on ticked servers now", async () => await SendAsync(AgentCommand.NetInfo), 220),
            });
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
            _taskKind.Items.AddRange(new object[] { "Collect network settings (netinfo)", "Run a job (run)" });
            _taskKind.SelectedIndex = 0;
            _taskEvery.Items.AddRange(new object[] { "daily", "hourly", "hourly:4", "minute:30", "weekly:MON", "weekly:MON,WED,FRI", "monthly:1", "onstart", "onlogon" });
            _taskEvery.Text = "daily";
            foreach (var c in new Control[] { _taskKind, _taskJob, _taskEvery, _taskTime, _taskOut, _taskName, _taskRunAs, _taskDelay })
            {
                c.TextChanged += (s, e) => UpdateTaskCommand();
                var cb = c as ComboBox;
                if (cb != null) cb.SelectedIndexChanged += (s, e) => UpdateTaskCommand();
            }
            _taskDelay.ValueChanged += (s, e) => UpdateTaskCommand();

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(8) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Action<string, Control> row = (label, control) =>
            {
                grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 3) });
                grid.Controls.Add(control);
            };
            row("Task", _taskKind);
            row("Job (for 'run')", _taskJob);
            row("Every", _taskEvery);
            row("Start time (HH:mm)", _taskTime);
            row("Random delay (minutes)", _taskDelay);
            row("Save to (netinfo --out)", _taskOut);
            row("Task name", _taskName);
            row("Run as", _taskRunAs);
            row("Command", _taskCommand);
            var buttons = new FlowLayoutPanel { AutoSize = true };
            buttons.Controls.AddRange(new Control[]
            {
                SmallButton("Copy command", () => { if (_taskCommand.Text.Length > 0) Clipboard.SetText(_taskCommand.Text); }, 120),
                SmallButton("Create on ticked servers", async () => await CreateTasksAsync(), 190),
            });
            row("", buttons);
            var note = new Label
            {
                AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 12, 3, 3),
                Text = "The task runs VailITQuickDeploy.exe on each server. 'run' tasks use the password stored on the server (Push password). " +
                       "Running as a domain user? You will be asked for that user's password when the tasks are created. " +
                       "Same thing on one server from the command line: VailITQuickDeploy.exe schedule --task netinfo --every daily --time 02:00 --out \\\\server\\share",
            };
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
            UpdateTaskCommand();
            return grid;
        }

        // ================================================================ configuration file

        private DeployJob SelectedJob { get { return _jobs.SelectedItem as DeployJob; } }

        private void NewConfig()
        {
            if (!ConfirmDiscard()) return;
            string password = Dialogs.AskPassword(this, "New configuration", "Choose the password that protects this configuration. Every server needs the same password to run it.", true);
            if (password == null) return;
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
            using (var dlg = new OpenFileDialog { Filter = "VailITQuickDeploy configuration (*.vqd)|*.vqd|All files|*.*", FileName = _settings.LastConfigPath })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                OpenConfigFile(dlg.FileName);
            }
        }

        private void OpenConfigFile(string path)
        {
            while (true)
            {
                string password = Dialogs.AskPassword(this, "Open configuration", "Password for " + Path.GetFileName(path) + ":", false);
                if (password == null) return;
                try
                {
                    _config = ConfigStore.Load(path, password);
                    _password = password;
                    _configPath = path;
                    _dirty = false;
                    _settings.LastConfigPath = path;
                    LoadConfigIntoUi();
                    Activity("Opened " + path);
                    return;
                }
                catch (WrongPasswordException ex) { MessageBox.Show(this, ex.Message, "Open configuration"); }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)) throw;
                    MessageBox.Show(this, ex.Message, "Open configuration");
                    return;
                }
            }
        }

        private bool SaveConfig(bool saveAs)
        {
            if (_config == null || _password == null) return false;
            if (saveAs || _configPath == null)
            {
                using (var dlg = new SaveFileDialog { Filter = "VailITQuickDeploy configuration (*.vqd)|*.vqd", FileName = _configPath ?? "config.vqd" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    _configPath = dlg.FileName;
                }
            }
            ConfigStore.Save(_config, _configPath, _password);
            _settings.LastConfigPath = _configPath;
            _dirty = false;
            UpdateTitle();
            Activity("Saved " + _configPath);
            return true;
        }

        private void ChangePassword()
        {
            if (!RequireConfig()) return;
            string password = Dialogs.AskPassword(this, "Change password", "New password for this configuration. Push configuration + password to every server afterwards.", true);
            if (password == null) return;
            _password = password;
            MarkDirty();
        }

        private void ImportJson()
        {
            if (!ConfirmDiscard()) return;
            using (var dlg = new OpenFileDialog { Filter = "JSON (*.json)|*.json" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string password = Dialogs.AskPassword(this, "Import JSON", "Choose the password that will protect this configuration:", true);
                if (password == null) return;
                try
                {
                    _config = ConfigStore.FromJson(File.ReadAllText(dlg.FileName));
                    _password = password;
                    _configPath = null;
                    _dirty = true;
                    LoadConfigIntoUi();
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException)) throw;
                    MessageBox.Show(this, ex.Message, "Import JSON");
                }
            }
        }

        private void ExportJson()
        {
            if (!RequireConfig()) return;
            if (MessageBox.Show(this, "The JSON file contains every password in clear text. Continue?", "Export JSON", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            using (var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "config.json" })
                if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, ConfigStore.ToJson(_config));
        }

        private void LoadConfigIntoUi()
        {
            RefreshJobList(false);
            _netGrid.SelectedObject = _config == null ? null : _config.NetworkInfo;
            if (_jobs.Items.Count > 0) _jobs.SelectedIndex = 0; else ShowSelectedJob();
            UpdateTitle();
            UpdateTaskCommand();
        }

        private void RefreshJobList(bool keepSelection)
        {
            var selected = SelectedJob;
            _jobs.BeginUpdate();
            _jobs.Items.Clear();
            if (_config != null) foreach (var j in _config.Jobs) _jobs.Items.Add(j);
            if (keepSelection && selected != null) _jobs.SelectedItem = selected;
            _jobs.EndUpdate();

            string currentJob = _taskJob.SelectedItem as string;
            _taskJob.Items.Clear();
            if (_config != null) foreach (var j in _config.Jobs) _taskJob.Items.Add(j.Name);
            if (currentJob != null && _taskJob.Items.Contains(currentJob)) _taskJob.SelectedItem = currentJob;
            else if (_taskJob.Items.Count > 0) _taskJob.SelectedIndex = 0;
        }

        private void ShowSelectedJob()
        {
            var job = SelectedJob;
            _jobGrid.SelectedObject = job;
            _inlineScript.Enabled = _inlineSql.Enabled = job != null;
            _inlineScript.Text = job == null ? "" : job.Script.Inline;
            _inlineSql.Text = job == null ? "" : job.Sql.Inline;
        }

        private void AddJob()
        {
            if (!RequireConfig()) return;
            var job = new DeployJob { Name = "Job " + (_config.Jobs.Count + 1) };
            _config.Jobs.Add(job);
            RefreshJobList(false);
            _jobs.SelectedItem = job;
            MarkDirty();
        }

        private void DuplicateJob()
        {
            var job = SelectedJob;
            if (job == null) return;
            var holder = new DeployConfig();
            holder.Jobs.Add(job);
            var copy = ConfigStore.FromJson(ConfigStore.ToJson(holder)).Jobs[0];
            copy.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
            copy.Name = job.Name + " (copy)";
            _config.Jobs.Insert(_config.Jobs.IndexOf(job) + 1, copy);
            RefreshJobList(false);
            _jobs.SelectedItem = copy;
            MarkDirty();
        }

        private void RemoveJob()
        {
            var job = SelectedJob;
            if (job == null) return;
            if (MessageBox.Show(this, "Remove job '" + job.Name + "'?", "Remove job", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            _config.Jobs.Remove(job);
            RefreshJobList(false);
            ShowSelectedJob();
            MarkDirty();
        }

        private void MoveJob(int delta)
        {
            var job = SelectedJob;
            if (job == null) return;
            int i = _config.Jobs.IndexOf(job), j = i + delta;
            if (j < 0 || j >= _config.Jobs.Count) return;
            var temp = _config.Jobs[i];
            _config.Jobs[i] = _config.Jobs[j];
            _config.Jobs[j] = temp;
            RefreshJobList(false);
            _jobs.SelectedItem = job;
            MarkDirty();
        }

        // ================================================================ servers

        private void AddServers()
        {
            string text = Dialogs.AskText(this, "Add servers", "Server names, one per line (or separated by commas). Use '.' or this PC's name for this computer.", "", true);
            if (text == null) return;
            AddServerNames(text.Split(new[] { '\r', '\n', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private void ImportServerList()
        {
            using (var dlg = new OpenFileDialog { Filter = "Text or CSV (*.txt;*.csv)|*.txt;*.csv|All files|*.*" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                AddServerNames(File.ReadAllLines(dlg.FileName)
                    .Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal))
                    .Select(l => l.Split(',', ';', '\t')[0].Trim())
                    .Where(s => s.Length > 0));
            }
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
            var ignored = RefreshStatusAsync();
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
                string name = (string)item.Tag;
                _settings.Servers.RemoveAll(s => s.Equals(name, StringComparison.OrdinalIgnoreCase));
                _servers.Items.Remove(item);
            }
            _settings.Save();
        }

        private void ToggleAllServers()
        {
            bool check = _servers.Items.Cast<ListViewItem>().Any(i => !i.Checked);
            foreach (ListViewItem item in _servers.Items) item.Checked = check;
        }

        private List<RemoteServer> TickedServers()
        {
            return _servers.CheckedItems.Cast<ListViewItem>().Select(i => new RemoteServer((string)i.Tag, _settings)).ToList();
        }

        private ListViewItem RowFor(string server)
        {
            return _servers.Items.Cast<ListViewItem>().FirstOrDefault(i => string.Equals((string)i.Tag, server, StringComparison.OrdinalIgnoreCase));
        }

        private async Task RefreshStatusAsync()
        {
            var all = _servers.Items.Cast<ListViewItem>().Select(i => new RemoteServer((string)i.Tag, _settings)).ToList();
            SetStatus("Refreshing " + all.Count + " server(s)...");
            using (var gate = new SemaphoreSlim(Math.Max(1, _settings.MaxParallel)))
            {
                await Task.WhenAll(all.Select(async server =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        var service = await Task.Run(() => server.GetServiceStatus());
                        var status = await Task.Run(() => server.ReadStatus());
                        BeginInvoke((MethodInvoker)(() => ShowServerRow(server.Name, service, status)));   // .NET Framework needs the delegate type
                    }
                    catch (Exception ex)
                    {
                        string error = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                        BeginInvoke((MethodInvoker)(() => ShowUnreachable(server.Name, error)));
                    }
                    finally { gate.Release(); }
                }));
            }
            SetStatus("Status refreshed at " + DateTime.Now.ToString("T") + ".");
            ShowSelectedServerDetails();
        }

        private void ShowServerRow(string name, ServiceControllerStatus? service, AgentStatus status)
        {
            var row = RowFor(name);
            if (row == null) return;
            row.SubItems[1].Text = service.HasValue ? service.Value.ToString() : "not installed";
            row.SubItems[2].Text = status == null ? "" : status.Edition + " " + status.Version;
            row.SubItems[3].Text = status == null ? "" : status.PasswordSet ? "set" : "MISSING";
            row.SubItems[4].Text = status == null ? "" : status.ConfigLoaded ? status.ConfigName + " (" + status.JobCount + ")" : status.ConfigError;
            row.SubItems[5].Text = Local(status == null ? null : status.HeartbeatUtc);
            var last = status == null ? null : status.Jobs.Where(j => !string.IsNullOrEmpty(j.LastStartUtc)).OrderByDescending(j => j.LastStartUtc).FirstOrDefault();
            row.SubItems[6].Text = last == null ? (status == null ? "" : status.NetInfoLastResult)
                : last.JobName + ": " + (last.Success == null ? "running" : last.Success.Value ? "OK" : "FAILED") + " " + last.Summary;
            bool healthy = service == ServiceControllerStatus.Running && status != null && status.PasswordSet && status.ConfigLoaded;
            row.ForeColor = service == null ? Color.Gray : healthy ? SystemColors.WindowText : Color.DarkRed;
        }

        private void ShowUnreachable(string name, string error)
        {
            var row = RowFor(name);
            if (row == null) return;
            row.SubItems[1].Text = "unreachable";
            for (int i = 2; i < row.SubItems.Count; i++) row.SubItems[i].Text = "";
            row.SubItems[6].Text = error;
            row.ForeColor = Color.DarkRed;
        }

        private async void ShowSelectedServerDetails()
        {
            if (_servers.SelectedItems.Count == 0) return;
            var server = new RemoteServer((string)_servers.SelectedItems[0].Tag, _settings);
            _details.Text = "Reading " + server.Name + "...";
            string text = await Task.Run(() =>
            {
                try
                {
                    var status = server.ReadStatus();
                    var lines = new List<string> { "Server       : " + server.Name, "Data folder  : " + server.Data.Root };
                    if (status == null) lines.Add("No status.json (service not installed, never started, or no access).");
                    else
                    {
                        lines.Add("Edition      : " + status.Edition + " " + status.Version + "   State: " + status.State);
                        lines.Add("Started      : " + Local(status.ServiceStartedUtc) + "   Heartbeat: " + Local(status.HeartbeatUtc));
                        lines.Add("Password set : " + status.PasswordSet);
                        lines.Add("Config       : " + (status.ConfigLoaded ? status.ConfigName + ", " + status.JobCount + " job(s) for this server" : status.ConfigError));
                        lines.Add("Running      : " + string.Join(", ", status.RunningJobs));
                        lines.Add("Net info     : " + Local(status.NetInfoLastUtc) + " " + status.NetInfoLastResult);
                        foreach (var j in status.Jobs)
                            lines.Add("Job          : " + j.JobName + " | " + (j.Success == null ? "running" : j.Success.Value ? "OK" : "FAILED") + " | " + Local(j.LastStartUtc) + " | " + j.Summary + " | " + j.LogFile);
                    }
                    lines.Add("");
                    lines.Add(server.ReadRecentLogs());
                    return string.Join("\r\n", lines);
                }
                catch (Exception ex) { return server.Name + ": " + ex.Message; }
            });
            _details.Text = text;
        }

        // ================================================================ actions on ticked servers

        private async Task InstallAsync()
        {
            bool push = _config != null && _password != null &&
                MessageBox.Show(this, "Also push the open configuration and its password after installing?", "Install / upgrade",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            byte[] encrypted = push ? EncryptCurrent() : null;
            string pw = _password;
            await ForEachServerAsync("Install / upgrade", async (server, log, ct) =>
            {
                await server.InstallOrUpgradeAsync(log, ct);
                if (encrypted != null)
                {
                    server.PushPassword(pw);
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
            byte[] encrypted = config ? EncryptCurrent() : null;
            string pw = _password;
            await ForEachServerAsync("Push", (server, log, ct) =>
            {
                if (password) { server.PushPassword(pw); log("Password delivered (encrypted for this server only)."); }
                if (encrypted != null) { server.PushConfig(encrypted); log("Configuration delivered."); }
                return Task.FromResult(0);   // Task.CompletedTask exists from 4.6; FromResult is the older idiom
            });
        }

        private async Task SendAsync(string action)
        {
            if (!RequireConfig()) return;
            string job = "";
            string what = action;
            if (action == AgentCommand.RunJob)
            {
                if (SelectedJob == null) { MessageBox.Show(this, "Select a job on the Jobs tab first.", "Run job"); return; }
                job = SelectedJob.Id;
                what = "job '" + SelectedJob.Name + "'";
            }
            var command = AgentCommand.Create(action, job);
            string pw = _password;
            await ForEachServerAsync("Run " + what, (server, log, ct) =>
            {
                server.Send(command, pw);
                log("Command delivered; the service starts it within a few seconds. Refresh (F5) to see the result.");
                return Task.FromResult(0);
            });
        }

        private async Task CreateTasksAsync()
        {
            var options = BuildTaskOptions();
            if (options == null) return;
            if (!options.RunAs.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase))
            {
                options.RunAsPassword = Dialogs.AskPassword(this, "Scheduled task", "Password for " + options.RunAs + ":", false);
                if (options.RunAsPassword == null) return;
            }
            await ForEachServerAsync("Create scheduled task", async (server, log, ct) =>
            {
                var result = await Task.Run(() => server.CreateScheduledTask(options), ct);
                if (result.Item1 != 0) throw new InvalidOperationException(result.Item2);
                log(result.Item2);
            });
        }

        private async Task ForEachServerAsync(string title, Func<RemoteServer, Action<string>, CancellationToken, Task> action)
        {
            var servers = TickedServers();
            if (servers.Count == 0) { MessageBox.Show(this, "Tick at least one server.", title); return; }
            if (_busy) { MessageBox.Show(this, "Another operation is still running.", title); return; }
            _busy = true;
            _tabs.SelectedIndex = _tabs.TabPages.Count - 1;
            Activity("--- " + title + ": " + servers.Count + " server(s)");
            int ok = 0, failed = 0;
            using (var gate = new SemaphoreSlim(Math.Max(1, _settings.MaxParallel)))
            {
                try
                {
                    await Task.WhenAll(servers.Select(async server =>
                    {
                        await gate.WaitAsync();
                        try
                        {
                            Action<string> log = line => BeginInvoke((MethodInvoker)(() => Activity("[" + server.Name + "] " + line)));
                            await action(server, log, CancellationToken.None);
                            Interlocked.Increment(ref ok);
                        }
                        catch (Exception ex)
                        {
                            Interlocked.Increment(ref failed);
                            BeginInvoke((MethodInvoker)(() => Activity("[" + server.Name + "] FAILED: " + ex.Message)));
                        }
                        finally { gate.Release(); }
                    }));
                }
                finally { _busy = false; }
            }
            Activity("--- " + title + " finished: " + ok + " succeeded, " + failed + " failed.");
            await RefreshStatusAsync();
        }

        // ================================================================ network info and scheduled tasks

        private void CollectLocalNetInfo()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Save the network settings to (local folder or network share):", ShowNewFolderButton = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                NetworkInfoSettings settings;
                if (_config != null)
                {
                    var holder = new DeployConfig { NetworkInfo = _config.NetworkInfo };
                    settings = ConfigStore.FromJson(ConfigStore.ToJson(holder)).NetworkInfo;   // a copy
                }
                else settings = new NetworkInfoSettings();
                settings.OutputFolder = dlg.SelectedPath;
                try
                {
                    Cursor = Cursors.WaitCursor;
                    var snapshot = NetworkInfoCollector.Collect(settings.IncludeAllAdapters, settings.IncludeIpconfigAll);
                    var result = NetworkInfoWriter.Save(snapshot, settings, dlg.SelectedPath);
                    Activity("Network settings of " + Environment.MachineName + " saved: " + string.Join(", ", result.Files) +
                             (result.Changes.Count > 0 ? " (" + result.Changes.Count + " change(s) since last time)" : ""));
                    _details.Text = NetworkInfoWriter.RenderText(snapshot).Replace("\r\n", "\n").Replace("\n", "\r\n");
                    _tabs.SelectedIndex = 3;
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Collect network settings"); }
                finally { Cursor = Cursors.Default; }
            }
        }

        private ScheduledTaskOptions BuildTaskOptions()
        {
            bool netinfo = _taskKind.SelectedIndex == 0;
            string job = _taskJob.SelectedItem as string ?? "";
            if (!netinfo && job.Length == 0) return null;
            string args = netinfo
                ? "netinfo --quiet" + (_taskOut.Text.Trim().Length > 0 ? " --out " + ScheduledTaskBuilder.QuoteArgument(_taskOut.Text.Trim().TrimEnd('\\')) : "")
                : "run --stored-password --quiet --job " + ScheduledTaskBuilder.QuoteArgument(job);
            string defaultName = netinfo ? @"VailITQuickDeploy\NetInfo" : @"VailITQuickDeploy\Run " + job;
            string previousDefault = _taskName.Tag as string;
            if (previousDefault != defaultName && (_taskName.Text.Length == 0 || _taskName.Text == previousDefault))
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
                if (o == null) { _taskCommand.Text = "(pick a job)"; return; }
                o.RunAsPassword = o.RunAs.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) ? null : "<password>";
                var create = ScheduledTaskBuilder.BuildCreateArguments(o, true);
                string run = ScheduledTaskBuilder.BuildTaskRun(o);
                _taskCommand.Text =
                    "REM Create on this computer:\r\n" + ScheduledTaskBuilder.ToCommandLine(create) + "\r\n\r\n" +
                    "REM Create on another server:\r\n" + ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.ForRemote(create, "SERVER01")) + "\r\n\r\n" +
                    "REM Run now / remove:\r\n" + ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildRunArguments(o.TaskName)) + "\r\n" +
                    ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildDeleteArguments(o.TaskName)) +
                    (run.Length > ScheduledTaskBuilder.MaxTaskRunLength ? "\r\n\r\nWARNING: the task command is " + run.Length + " characters; schtasks allows " + ScheduledTaskBuilder.MaxTaskRunLength + "." : "");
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
            _settings.MaxParallel = Math.Max(1, Math.Min(64, copy.MaxParallel));
            _settings.Save();
            UpdateTaskCommand();
        }

        // ================================================================ helpers

        private byte[] EncryptCurrent() { return VaultCrypto.EncryptString(ConfigStore.ToJson(_config), _password); }

        private bool RequireConfig()
        {
            if (_config != null && _password != null) return true;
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
            string name = _config == null ? "no configuration open" : _config.ConfigName + " - " + (_configPath ?? "(not saved)") + (_dirty ? " *" : "");
            Text = AppInfo.ProductName + " Manager (" + AppInfo.Edition + ") - " + name;
            SetStatus(_config == null ? "File > Open configuration, or File > New configuration." : _config.Jobs.Count + " job(s).");
        }

        private void SetStatus(string text) { _statusText.Text = text; }

        private void Activity(string line) { _activity.AppendText(DateTime.Now.ToString("HH:mm:ss") + " " + line + "\r\n"); }

        private static string Local(string utc)
        {
            DateTime d;
            return DateTime.TryParse(utc, null, DateTimeStyles.RoundtripKind, out d) ? d.ToLocalTime().ToString("g") : "";
        }

        private static TextBox CodeBox(bool readOnly)
        {
            return new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true,
                Font = new Font("Consolas", 9.5f), ReadOnly = readOnly, BackColor = SystemColors.Window,
            };
        }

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

        private static ToolStripMenuItem Item(string text, Action onClick, Keys keys = Keys.None)
        {
            return new ToolStripMenuItem(text, null, (s, e) => onClick()) { ShortcutKeys = keys };
        }

        private static ToolStripButton ToolButton(string text, Action onClick)
        {
            return new ToolStripButton(text, null, (s, e) => onClick());
        }

        private static Button SmallButton(string text, Action onClick, int width = 90)
        {
            var b = new Button { Text = text, Width = width, Height = 26 };
            b.Click += (s, e) => onClick();
            return b;
        }
    }
}
