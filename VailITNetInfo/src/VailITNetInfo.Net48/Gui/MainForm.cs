using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using VailITNetInfo.Cli;
using VailITNetInfo.Collection;
using VailITNetInfo.Reporting;

namespace VailITNetInfo.Gui
{
    /// <summary>
    /// The main window: shows the report, saves it, and opens the Schedule window.
    /// The controls are created in code (no .Designer.cs file) so the whole form reads top to bottom.
    /// </summary>
    public sealed class MainForm : Form
    {
        private readonly TextBox _folder = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _name = new TextBox { Width = 180 };
        private readonly ComboBox _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
        private readonly CheckBox _changesOnly = new CheckBox { Text = "Only if changed", AutoSize = true };
        private readonly CheckBox _history = new CheckBox { Text = "Keep history", AutoSize = true };
        private readonly CheckBox _changeLog = new CheckBox { Text = "Change log", AutoSize = true };
        private readonly Button _save = new Button { Text = "&Save", AutoSize = true };
        private readonly TextBox _report = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both,
            WordWrap = false, Font = new Font("Consolas", 9.5f), BackColor = SystemColors.Window,
        };
        private readonly ToolStripStatusLabel _status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };

        private static readonly string[] FormatNames = { "Text (.txt)", "JSON (.json)", "HTML (.html)", "Text + HTML", "All three" };
        private static readonly ReportFormat[][] FormatChoices =
        {
            new[] { ReportFormat.Text },
            new[] { ReportFormat.Json },
            new[] { ReportFormat.Html },
            new[] { ReportFormat.Text, ReportFormat.Html },
            new[] { ReportFormat.Text, ReportFormat.Json, ReportFormat.Html },
        };

        private ReportDocument _document;
        private readonly GuiSettings _settings = GuiSettings.Load();

        public MainForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);   // scale the fixed sizes below on high-DPI screens
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "VailITNetInfo - " + Environment.MachineName;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(980, 680);
            MinimumSize = new Size(720, 420);
            StartPosition = FormStartPosition.CenterScreen;

            _format.Items.AddRange(FormatNames);

            // Row 1: where to save.  Row 2: file name, format, options, Save.
            var browse = new Button { Text = "&Browse...", AutoSize = true };
            var openFolder = new Button { Text = "&Open folder", AutoSize = true };
            browse.Click += (sender, e) => BrowseFolder();
            openFolder.Click += (sender, e) => OpenFolder();
            _save.Click += async (sender, e) => await SaveAsync();

            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(8, 8, 8, 2) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(MakeLabel("Save to folder:"), 0, 0);
            top.Controls.Add(_folder, 1, 0);
            top.Controls.Add(browse, 2, 0);
            top.Controls.Add(openFolder, 3, 0);

            var options = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            options.Controls.AddRange(new Control[] { _name, MakeLabel("Format:"), _format, _changesOnly, _history, _changeLog, _save });
            top.Controls.Add(MakeLabel("File name:"), 0, 1);
            top.Controls.Add(options, 1, 1);
            top.SetColumnSpan(options, 3);

            // Bottom: other actions.
            var refresh = new Button { Text = "&Refresh", AutoSize = true };
            var copy = new Button { Text = "&Copy", AutoSize = true };
            var schedule = new Button { Text = "Scheduled &task...", AutoSize = true };
            var help = new Button { Text = "Command &line...", AutoSize = true };
            refresh.Click += async (sender, e) => await CollectAsync();
            copy.Click += (sender, e) => { if (_report.TextLength > 0) Clipboard.SetText(_report.Text); };
            schedule.Click += (sender, e) =>
            {
                using (var f = new ScheduleForm(ReadSaveOptions()))
                    f.ShowDialog(this);
            };
            help.Click += (sender, e) => ShowHelp();
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 2, 6, 4) };
            bottom.Controls.AddRange(new Control[] { refresh, copy, schedule, help });

            var statusStrip = new StatusStrip();
            statusStrip.Items.Add(_status);

            var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 0) };
            middle.Controls.Add(_report);

            // Docked controls are laid out in reverse order of adding: add the Fill one first.
            Controls.Add(middle);
            Controls.Add(top);
            Controls.Add(bottom);
            Controls.Add(statusStrip);

            ApplySettings();
            AcceptButton = _save;
            Shown += async (sender, e) => await CollectAsync();
            FormClosing += (sender, e) => StoreSettings();
            ResumeLayout(false);
            PerformLayout();
        }

        private static Label MakeLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };
        }

        private async Task CollectAsync()
        {
            _status.Text = "Reading network settings...";
            UseWaitCursor = true;
            try
            {
                // Off the UI thread, so the window stays responsive.
                var watch = Stopwatch.StartNew();
                _document = await Task.Run(() => ReportDocument.Create(NetworkCollector.Collect()));
                _report.Text = TextReport.Write(_document);
                _status.Text = _document.Snapshot.Adapters.Count + " adapters, collected " +
                               _document.Snapshot.CollectedAt.ToString("HH:mm:ss") + " in " + watch.ElapsedMilliseconds + " ms";
            }
            catch (Exception ex)
            {
                _status.Text = "Could not read the network settings.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private async Task SaveAsync()
        {
            if (_document == null)
                return;
            var options = ReadSaveOptions();
            options.Retries = 0;   // a person is waiting: report problems straight away
            _save.Enabled = false;
            try
            {
                var document = _document;
                var result = await Task.Run(() => ReportSaver.Save(document, options));
                _settings.LastFolder = result.Folder;
                _status.Text = result.Files.All(f => f.Outcome == FileOutcome.Unchanged)
                    ? "No changes since the last save: nothing written."
                    : "Saved to " + result.Folder;
                MessageBox.Show(this, result.Summary(), "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _status.Text = "Save failed.";
                MessageBox.Show(this, ex.Message, "Save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _save.Enabled = true;
            }
        }

        private SaveOptions ReadSaveOptions()
        {
            return new SaveOptions
            {
                Path = string.IsNullOrWhiteSpace(_folder.Text) ? null : _folder.Text.Trim(),
                Name = string.IsNullOrWhiteSpace(_name.Text) ? SaveOptions.DefaultName : _name.Text.Trim(),
                Formats = FormatChoices[Math.Max(0, _format.SelectedIndex)].ToList(),
                ChangesOnly = _changesOnly.Checked,
                History = _history.Checked,
                ChangeLog = _changeLog.Checked,
            };
        }

        private void BrowseFolder()
        {
            // The Framework's FolderBrowserDialog is the older tree-style dialog
            // (.NET Core 3.0+ shows the modern Explorer-style one).
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Choose where to save the reports (a local folder, mapped drive or network share)",
                SelectedPath = Directory.Exists(_folder.Text) ? _folder.Text : "",
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    _folder.Text = dialog.SelectedPath;
            }
        }

        private void OpenFolder()
        {
            var folder = Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(_folder.Text) ? SaveOptions.DefaultFolder : _folder.Text);
            if (Directory.Exists(folder))
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            else
                MessageBox.Show(this, folder + " does not exist yet. It is created on the first save.", Text);
        }

        private void ShowHelp()
        {
            using (var form = new Form
            {
                Text = "VailITNetInfo command line", ClientSize = new Size(900, 640), StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, ShowIcon = false,
            })
            {
                form.Controls.Add(new TextBox
                {
                    Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                    Font = new Font("Consolas", 9.5f), Text = HelpText.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                    BackColor = SystemColors.Window,
                });
                form.ShowDialog(this);
            }
        }

        private void ApplySettings()
        {
            _folder.Text = _settings.LastFolder ?? SaveOptions.DefaultFolder;
            _name.Text = _settings.Name ?? SaveOptions.DefaultName;
            _format.SelectedIndex = Math.Min(Math.Max(_settings.FormatIndex, 0), FormatChoices.Length - 1);
            _changesOnly.Checked = _settings.ChangesOnly;
            _history.Checked = _settings.History;
            _changeLog.Checked = _settings.ChangeLog;
        }

        private void StoreSettings()
        {
            _settings.LastFolder = _folder.Text.Trim();
            _settings.Name = _name.Text.Trim();
            _settings.FormatIndex = _format.SelectedIndex;
            _settings.ChangesOnly = _changesOnly.Checked;
            _settings.History = _history.Checked;
            _settings.ChangeLog = _changeLog.Checked;
            _settings.Save();
        }
    }
}
