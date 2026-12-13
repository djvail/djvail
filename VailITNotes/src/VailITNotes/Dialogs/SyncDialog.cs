using System.Net;
using VailITNotes.Core.Sync;
using VailITNotes.UI;

namespace VailITNotes.Dialogs;

/// <summary>
/// Tools > Sync. Before connecting: the address of the sync service, the sync passphrase and this PC's name.
/// Once connected: the notes on the service (add them here, remove them, restore deleted ones) and the PCs using it.
/// </summary>
internal sealed class SyncDialog : ThemedForm
{
    private readonly NotesApp _app;
    private readonly SyncEngine _sync;

    // ---- not connected
    private readonly TableLayoutPanel _setup = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 2,
        Padding = new Padding(14, 12, 14, 8),
        AutoScroll = true,
    };
    private readonly TextBox _address = new() { Width = 320, PlaceholderText = "server-pc  or  https://server-pc:5443" };
    private readonly RadioButton _join = new() { Text = "Join: the sync service is already set up on another PC", AutoSize = true, Checked = true };
    private readonly RadioButton _create = new() { Text = "Create: this is the first PC to use a new sync service", AutoSize = true };
    private readonly TextBox _setupCode = new() { Width = 120, CharacterCasing = CharacterCasing.Upper, PlaceholderText = "XXXX-XXXX" };
    private readonly Label _setupCodeLabel = Caption("Setup code:");
    private readonly TextBox _passphrase = new() { Width = 320, UseSystemPasswordChar = true };
    private readonly TextBox _confirm = new() { Width = 320, UseSystemPasswordChar = true };
    private readonly Label _confirmLabel = Caption("Confirm passphrase:");
    private readonly TextBox _deviceName = new() { Width = 320 };
    private readonly CheckBox _syncExisting = new() { Text = "Sync the notes already on this PC (you can change each note later)", AutoSize = true, Checked = true };
    private readonly Label _setupHint = new() { AutoSize = true, Tag = "subtle", MaximumSize = new Size(520, 0), Margin = new Padding(3, 2, 3, 8) };
    private readonly Label _setupError = new() { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(3, 8, 3, 3) };
    private readonly Button _connect = new() { Text = "Connect", AutoSize = true, MinimumSize = new Size(100, 30) };

    // ---- connected
    private readonly TableLayoutPanel _manage = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        Padding = new Padding(12, 10, 12, 6),
    };
    private readonly Label _summary = new() { AutoSize = true, MaximumSize = new Size(720, 0), Margin = new Padding(3, 3, 3, 6) };
    private readonly ListView _notes = NewList();
    private readonly ListView _devices = NewList();
    private readonly Button _add = Btn("Add to This PC");
    private readonly Button _remove = Btn("Remove from Service…");
    private readonly Button _restore = Btn("Restore");
    private readonly Button _removeDevice = Btn("Remove PC…");
    private readonly Button _syncNow = Btn("Sync Now");
    private readonly Button _refresh = Btn("Refresh");
    private readonly Button _disconnect = Btn("Disconnect This PC…");
    private readonly Label _busy = new() { AutoSize = true, Tag = "subtle", Margin = new Padding(8, 9, 3, 3) };
    private List<ServerNoteView> _serverNotes = [];

    private readonly FlowLayoutPanel _bottom = new()
    {
        Dock = DockStyle.Bottom,
        FlowDirection = FlowDirection.RightToLeft,
        AutoSize = true,
        Padding = new Padding(10, 4, 10, 10),
    };
    private readonly Button _close = new() { Text = "Close", AutoSize = true, MinimumSize = new Size(84, 28), DialogResult = DialogResult.Cancel };
    private bool _working;

    public SyncDialog(NotesApp app)
    {
        _app = app;
        _sync = app.Sync;
        Text = "Sync";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 640);
        MinimumSize = new Size(640, 480);
        MinimizeBox = false;
        ShowIcon = false;
        CancelButton = _close;

        BuildSetup();
        BuildManage();

        _bottom.Controls.Add(_close);
        Controls.Add(_manage);
        Controls.Add(_setup);
        Controls.Add(_bottom);

        _sync.StatusChanged += Sync_Changed;
        _sync.NoteAdded += Sync_NotesChanged;
        _sync.NoteDeleted += Sync_NotesChanged;
    }

    public override bool ShowsNoteContent => true;

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) };

    private static Button Btn(string text) => new() { Text = text, AutoSize = true, MinimumSize = new Size(90, 28), Margin = new Padding(3, 3, 6, 3) };

    private static ListView NewList() => new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = true,
    };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ShowMode();
    }

    // ---------------------------------------------------------------- setting up

    private void BuildSetup()
    {
        _setup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _setup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var intro = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(620, 0),
            Margin = new Padding(3, 0, 3, 12),
            Text = "A VailITNotes Sync Service keeps the notes you choose the same on all your PCs. " +
                   "Notes are encrypted on this PC with your sync passphrase before they are sent, so the service " +
                   "(and anyone who gets its files) cannot read them. Every PC needs the same sync passphrase.",
        };
        _setup.Controls.Add(intro, 0, 0);
        _setup.SetColumnSpan(intro, 2);

        var mode = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
        mode.Controls.AddRange([_join, _create]);
        _setup.Controls.Add(mode, 0, 1);
        _setup.SetColumnSpan(mode, 2);

        AddRow(Caption("Service address:"), _address);
        AddRow(_setupCodeLabel, _setupCode);
        AddRow(Caption("Sync passphrase:"), _passphrase);
        AddRow(_confirmLabel, _confirm);
        AddRow(Caption("This PC's name:"), _deviceName);
        AddRow(new Label(), _setupHint);
        AddRow(new Label(), _syncExisting);
        var buttonRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        buttonRow.Controls.Add(_connect);
        AddRow(new Label(), buttonRow);
        AddRow(new Label(), _setupError);

        _deviceName.Text = Environment.MachineName;
        _address.Text = _sync.ServerAddress ?? "";
        _join.CheckedChanged += (_, _) => UpdateSetupMode();
        _connect.Click += async (_, _) => await ConnectAsync(pin: null);
        UpdateSetupMode();
    }

    private void AddRow(Control caption, Control field)
    {
        int row = _setup.RowCount++;
        _setup.Controls.Add(caption, 0, row);
        _setup.Controls.Add(field, 1, row);
    }

    private void UpdateSetupMode()
    {
        bool create = _create.Checked;
        _setupCode.Visible = _setupCodeLabel.Visible = create;
        _confirm.Visible = _confirmLabel.Visible = create;
        _setupHint.Text = create
            ? "The setup code is shown by the service when it starts (or run: VailITNotes.SyncService setup-code). " +
              "Choose a long sync passphrase and keep it safe: without it no PC can read the synced notes, and it cannot be recovered."
            : "Use the sync passphrase chosen when the service was set up. It can be different from this PC's vault password.";
        _connect.Text = create ? "Create and Connect" : "Connect";
    }

    private async Task ConnectAsync(string? pin)
    {
        if (_working)
            return;
        _setupError.Text = "";
        Uri server;
        try
        {
            server = SyncApiClient.ParseAddress(_address.Text);
        }
        catch (Exception ex) when (ex is FormatException or UriFormatException)
        {
            ShowSetupError(_address.Text.Trim().Length == 0 ? "Enter the address of the sync service." : ex.Message);
            return;
        }
        string pass = _passphrase.Text;
        string name = _deviceName.Text.Trim();
        string? code = null;
        if (pass.Length < 8)
        {
            ShowSetupError("The sync passphrase must be at least 8 characters.");
            return;
        }
        if (name.Length == 0)
        {
            ShowSetupError("Enter a name for this PC, so you can tell your PCs apart.");
            return;
        }
        if (_create.Checked)
        {
            code = _setupCode.Text.Trim();
            if (code.Length == 0)
            {
                ShowSetupError("Enter the setup code the sync service shows.");
                return;
            }
            if (pass != _confirm.Text)
            {
                ShowSetupError("The two passphrases are different.");
                return;
            }
        }

        SetWorking(true, "Connecting… (checking the passphrase takes a moment)");
        try
        {
            await _sync.ConnectAsync(server, pin, pass, name, code, _syncExisting.Checked);
            if (IsDisposed)
                return;
            _passphrase.Clear();
            _confirm.Clear();
            SetWorking(false, "");
            ShowMode();
        }
        catch (UntrustedCertificateException ex)
        {
            if (IsDisposed)
                return;
            SetWorking(false, "");
            if (AskToTrust(ex))
                await ConnectAsync(ex.Sha256Hex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (IsDisposed)
                return;
            SetWorking(false, "");
            ShowSetupError("Could not reach the sync service at " + server.Authority + ".\n\n" +
                           "Check that the service is running, the address and port are right, and the firewall on that PC allows it.\n\n" +
                           "(" + Describe(ex) + ")");
        }
        catch (Exception ex) when (ex is SyncServiceException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            if (IsDisposed)
                return;
            SetWorking(false, "");
            ShowSetupError(ex.Message);
        }
    }

    private static string Describe(Exception ex) =>
        ex is TaskCanceledException ? "it did not answer in time" : (ex.InnerException?.Message ?? ex.Message);

    private bool AskToTrust(UntrustedCertificateException ex)
    {
        string fp = SyncCrypto.FormatFingerprint(ex.Sha256Hex);
        string text = ex.PinMismatch
            ? "WARNING: the sync service's certificate is not the one this PC trusted before.\n\n" +
              "This is expected only if the service was reinstalled or its certificate was replaced. " +
              "Otherwise someone may be intercepting the connection.\n\n"
            : "This PC has not connected to this sync service before.\n\n";
        text += "Check that this fingerprint matches the one the service shows\n(on the service PC run: VailITNotes.SyncService fingerprint):\n\n" +
                fp + "\n\nTrust this service?";
        return MessageBox.Show(this, text, "Check the sync service", MessageBoxButtons.YesNo,
            ex.PinMismatch ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private void ShowSetupError(string text)
    {
        _setupError.ForeColor = Theme.Current.Warning;
        _setupError.Text = text;
    }

    // ---------------------------------------------------------------- connected

    private void BuildManage()
    {
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _manage.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _manage.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
        _manage.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6) };
        top.Controls.AddRange([_syncNow, _refresh, _disconnect, _busy]);

        _notes.Columns.Add("Note", 300);
        _notes.Columns.Add("On this PC", 110);
        _notes.Columns.Add("Last changed", 140);
        _notes.Columns.Add("By", 140);
        _devices.Columns.Add("PC", 260);
        _devices.Columns.Add("Connected", 140);
        _devices.Columns.Add("Last seen", 140);

        var noteButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        noteButtons.Controls.AddRange([_add, _remove, _restore]);
        var deviceButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        deviceButtons.Controls.Add(_removeDevice);

        _manage.Controls.Add(_summary, 0, 0);
        _manage.Controls.Add(top, 0, 1);
        _manage.Controls.Add(Section("Notes on the sync service"), 0, 2);
        _manage.Controls.Add(_notes, 0, 3);
        _manage.Controls.Add(noteButtons, 0, 4);
        _manage.Controls.Add(Section("PCs using the sync service"), 0, 5);
        _manage.Controls.Add(_devices, 0, 6);
        _manage.Controls.Add(deviceButtons, 0, 7);

        _notes.SelectedIndexChanged += (_, _) => UpdateButtons();
        _devices.SelectedIndexChanged += (_, _) => UpdateButtons();
        _notes.DoubleClick += async (_, _) => await AddSelectedAsync();
        _syncNow.Click += async (_, _) => await RunAsync("Syncing…", async () =>
        {
            await _sync.SyncNowAsync();
            await LoadListsAsync();
        });
        _refresh.Click += async (_, _) => await RunAsync("Loading…", LoadListsAsync);
        _disconnect.Click += async (_, _) => await DisconnectAsync();
        _add.Click += async (_, _) => await AddSelectedAsync();
        _remove.Click += async (_, _) => await RemoveSelectedAsync();
        _restore.Click += async (_, _) => await RestoreSelectedAsync();
        _removeDevice.Click += async (_, _) => await RemoveDeviceAsync();
    }

    private static Label Section(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI Semibold", 10f),
        Margin = new Padding(3, 10, 3, 4),
    };

    private void ShowMode()
    {
        bool connected = _sync.IsConfigured;
        _setup.Visible = !connected;
        _manage.Visible = connected;
        if (connected)
        {
            UpdateSummary();
            _ = RunAsync("Loading…", LoadListsAsync);
        }
        else
        {
            AcceptButton = _connect;
            (_address.Text.Length == 0 ? _address : _passphrase).Focus();
        }
    }

    private void UpdateSummary()
    {
        string fp = _sync.CertificatePin is { } pin ? "\nCertificate: " + SyncCrypto.FormatFingerprint(pin) : "";
        _summary.Text = $"{_sync.StatusText}\nService: {_sync.ServerAddress}    This PC: {_sync.DeviceName}" +
                        (_sync.LastSyncUtc is { } last ? $"    Last synced: {last.ToLocalTime():g}" : "") + fp;
        _summary.ForeColor = _sync.Status is SyncStatus.Error or SyncStatus.Offline ? Theme.Current.Warning : Theme.Current.Text;
    }

    private void Sync_Changed(object? sender, EventArgs e)
    {
        if (!IsDisposed && _manage.Visible)
            UpdateSummary();
    }

    private void Sync_NotesChanged(object? sender, RemoteChangeEventArgs e)
    {
        if (!IsDisposed && _manage.Visible && !_working)
            _ = RunAsync("Loading…", LoadListsAsync);
    }

    private async Task LoadListsAsync()
    {
        if (!_sync.IsRunning)
        {
            _notes.Items.Clear();
            _devices.Items.Clear();
            return;
        }
        _serverNotes = (await _sync.GetServerNotesAsync()).ToList();
        List<DeviceInfo> devices = await _sync.GetDevicesAsync();
        if (IsDisposed)
            return;
        var selected = new HashSet<Guid>(_notes.SelectedItems.Cast<ListViewItem>().Select(i => ((ServerNoteView)i.Tag!).Id));
        _notes.BeginUpdate();
        _notes.Items.Clear();
        foreach (ServerNoteView n in _serverNotes
                     .OrderBy(n => n.Deleted)
                     .ThenByDescending(n => n.UpdatedUtc))
        {
            var item = new ListViewItem(n.Title) { Tag = n };
            item.SubItems.Add(n.Deleted ? "Deleted" : n.OnThisPc ? "Yes" : "No");
            item.SubItems.Add(n.UpdatedUtc.ToLocalTime().ToString("g"));
            item.SubItems.Add(n.DeviceName);
            if (n.Deleted)
                item.ForeColor = Theme.Current.SubtleText;
            item.Selected = selected.Contains(n.Id);
            _notes.Items.Add(item);
        }
        _notes.EndUpdate();

        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (DeviceInfo d in devices.OrderByDescending(d => d.IsThisDevice).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new ListViewItem(d.IsThisDevice ? d.Name + "  (this PC)" : d.Name) { Tag = d };
            item.SubItems.Add(d.CreatedUtc.ToLocalTime().ToString("d"));
            item.SubItems.Add(d.LastSeenUtc?.ToLocalTime().ToString("g") ?? "");
            _devices.Items.Add(item);
        }
        _devices.EndUpdate();
        UpdateSummary();
        UpdateButtons();
    }

    private List<ServerNoteView> SelectedNotes => _notes.SelectedItems.Cast<ListViewItem>().Select(i => (ServerNoteView)i.Tag!).ToList();

    private void UpdateButtons()
    {
        List<ServerNoteView> sel = SelectedNotes;
        _add.Enabled = !_working && sel.Any(n => !n.Deleted && !n.OnThisPc);
        _remove.Enabled = !_working && sel.Any(n => !n.Deleted);
        _restore.Enabled = !_working && sel.Any(n => n.Deleted);
        _removeDevice.Enabled = !_working && _devices.SelectedItems.Count == 1
                                && !((DeviceInfo)_devices.SelectedItems[0].Tag!).IsThisDevice;
        _syncNow.Enabled = _refresh.Enabled = _disconnect.Enabled = !_working;
    }

    private async Task AddSelectedAsync()
    {
        var notes = SelectedNotes.Where(n => !n.Deleted && !n.OnThisPc).ToList();
        if (notes.Count == 0)
            return;
        await RunAsync("Adding…", async () =>
        {
            foreach (ServerNoteView n in notes)
                await _sync.AddToThisPcAsync(n);
            await LoadListsAsync();
        });
    }

    private async Task RemoveSelectedAsync()
    {
        var notes = SelectedNotes.Where(n => !n.Deleted).ToList();
        if (notes.Count == 0)
            return;
        string what = notes.Count == 1 ? $"\"{notes[0].Title}\"" : $"these {notes.Count} notes";
        if (MessageBox.Show(this,
                $"Remove {what} from the sync service?\n\n" +
                "This PC keeps its copy as a local-only note. Your other PCs remove their copy " +
                "(a PC with changes that were not synced yet keeps its copy as local-only).\n\n" +
                "The service keeps deleted notes for a while, so they can be restored here.",
                "Remove from sync service", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunAsync("Removing…", async () =>
        {
            foreach (ServerNoteView n in notes)
                await _sync.RemoveFromServerAsync(n);
            await LoadListsAsync();
        });
    }

    private async Task RestoreSelectedAsync()
    {
        var notes = SelectedNotes.Where(n => n.Deleted).ToList();
        if (notes.Count == 0)
            return;
        await RunAsync("Restoring…", async () =>
        {
            foreach (ServerNoteView n in notes)
                await _sync.RestoreAsync(n);
            await LoadListsAsync();
        });
    }

    private async Task RemoveDeviceAsync()
    {
        if (_devices.SelectedItems.Count != 1 || _devices.SelectedItems[0].Tag is not DeviceInfo d || d.IsThisDevice)
            return;
        if (MessageBox.Show(this,
                $"Remove \"{d.Name}\" from the sync service?\n\n" +
                "It stops syncing at once and keeps the notes it has. To use sync on it again, connect it again with the sync passphrase.\n\n" +
                "If that PC was lost or stolen, also consider changing the sync passphrase: set up the service again (reset) and reconnect your PCs.",
                "Remove PC", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunAsync("Removing…", async () =>
        {
            await _sync.RevokeDeviceAsync(d.Id);
            await LoadListsAsync();
        });
    }

    private async Task DisconnectAsync()
    {
        if (MessageBox.Show(this,
                "Disconnect this PC from the sync service?\n\n" +
                "All notes stay on this PC (as local-only notes). The service and your other PCs are not changed.",
                "Disconnect", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        await RunAsync("Disconnecting…", async () =>
        {
            await _sync.DisconnectAsync();
            if (!IsDisposed)
                ShowMode();
        });
    }

    /// <summary>Runs a call to the service with the buttons disabled, and shows any problem.</summary>
    private async Task RunAsync(string message, Func<Task> action)
    {
        if (_working)
            return;
        SetWorking(true, message);
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (!IsDisposed)
                MessageBox.Show(this, "The sync service could not be reached (" + Describe(ex) + ").\n\nChanges are kept and sent when it is back.",
                    "Sync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) when (ex is SyncServiceException or InvalidOperationException or UntrustedCertificateException
                                       or System.Security.Cryptography.CryptographicException)
        {
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, "Sync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed)
            {
                SetWorking(false, "");
                if (_manage.Visible)
                    UpdateSummary();
            }
        }
    }

    private void SetWorking(bool working, string message)
    {
        _working = working;
        UseWaitCursor = working;
        _busy.Text = message;
        _connect.Enabled = !working;
        _setupError.Text = working ? message : _setupError.Text;
        if (working)
            _setupError.ForeColor = Theme.Current.SubtleText;
        UpdateButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sync.StatusChanged -= Sync_Changed;
            _sync.NoteAdded -= Sync_NotesChanged;
            _sync.NoteDeleted -= Sync_NotesChanged;
        }
        base.Dispose(disposing);
    }
}
