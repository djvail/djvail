using System;
using System.Drawing;
using System.Windows.Forms;
using VailITTopDisk.Core;

namespace VailITTopDisk.UI
{
    /// <summary>Settings: scanning, file actions and reports. Every default is the safest choice.</summary>
    public sealed class SettingsForm : Form
    {
        private readonly AppSettings _s;

        // Scanning
        private readonly RadioButton _engStd = new RadioButton { Text = "Standard scan (recommended): works on every drive, no special rights", AutoSize = true };
        private readonly RadioButton _engFast = new RadioButton { Text = "Fast NTFS scan: reads the drive's file table directly; much faster on big drives", AutoSize = true };
        private readonly CheckBox _hidden = new CheckBox { Text = "Include hidden files and folders (e.g. AppData, ProgramData)", AutoSize = true };
        private readonly CheckBox _system = new CheckBox { Text = "Include system files and folders (e.g. pagefile.sys, hiberfil.sys)", AutoSize = true };
        private readonly CheckBox _cloud = new CheckBox { Text = "Include OneDrive \"online-only\" files (they use no space on this PC)", AutoSize = true };
        private readonly CheckBox _links = new CheckBox { Text = "Follow junctions and folder links (can count the same files twice)", AutoSize = true };
        private readonly NumericUpDown _top = new NumericUpDown { Minimum = 10, Maximum = 100000, Increment = 100, Width = 90 };
        private readonly NumericUpDown _detail = new NumericUpDown { Minimum = 1, Maximum = 10240, Width = 90 };

        // Actions
        private readonly RadioButton _actRead = new RadioButton { Text = "Read-only (recommended): never change anything on disk", AutoSize = true };
        private readonly RadioButton _actRecycle = new RadioButton { Text = "Allow \"Move to Recycle Bin\" (can be undone from the Recycle Bin)", AutoSize = true };
        private readonly RadioButton _actFull = new RadioButton { Text = "Also allow \"Delete permanently\" and \"Move to...\"", AutoSize = true };
        private readonly CheckBox _protect = new CheckBox { Text = "Protect Windows and program folders (refuse actions on Windows, Program Files, ProgramData and system files)", AutoSize = true, MaximumSize = new Size(560, 0) };

        // Reports
        private readonly TextBox _folder = new TextBox { Width = 360 };
        private readonly CheckBox _rHtml = new CheckBox { Text = "HTML", AutoSize = true };
        private readonly CheckBox _rPdf = new CheckBox { Text = "PDF", AutoSize = true };
        private readonly CheckBox _rXlsx = new CheckBox { Text = "Excel", AutoSize = true };
        private readonly CheckBox _rCsv = new CheckBox { Text = "CSV", AutoSize = true };
        private readonly CheckBox _open = new CheckBox { Text = "Open the report when done", AutoSize = true };
        private readonly NumericUpDown _rows = new NumericUpDown { Minimum = 10, Maximum = 100000, Increment = 100, Width = 90 };
        private readonly ComboBox _page = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };

        public SettingsForm(AppSettings settings)
        {
            _s = settings;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 520);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(ScanPage());
            tabs.TabPages.Add(ActionsPage());
            tabs.TabPages.Add(ReportsPage());

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var ok = new Button { Text = "OK", AutoSize = true };
            ok.Click += (o, e) => { SaveValues(); DialogResult = DialogResult.OK; };
            var defaults = new Button { Text = "Restore defaults", AutoSize = true };
            defaults.Click += (o, e) => LoadValues(new AppSettings());
            var path = new Label
            {
                Text = "Saved in " + (AppInfo.Store != null ? AppInfo.Store.FilePath : ""),
                AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 8, 12, 3), MaximumSize = new Size(380, 0)
            };
            bottom.Controls.Add(cancel); bottom.Controls.Add(ok); bottom.Controls.Add(defaults); bottom.Controls.Add(path);

            Controls.Add(tabs);
            Controls.Add(bottom);
            AcceptButton = ok; CancelButton = cancel;
            _page.Items.AddRange(new object[] { "Letter", "A4" });
            LoadValues(_s);
            ResumeLayout(false);
            PerformLayout();
        }

        private static TableLayoutPanel Column()
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true, Padding = new Padding(10) };
        }

        private static Label Heading(string text, Font baseFont)
        {
            return new Label { Text = text, AutoSize = true, Font = new Font(baseFont, FontStyle.Bold), Margin = new Padding(3, 10, 3, 4) };
        }

        private static Label Note(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(580, 0), Margin = new Padding(22, 0, 3, 6) };
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
            foreach (var c in controls) { if (c is Label) c.Margin = new Padding(3, 6, 3, 3); f.Controls.Add(c); }
            return f;
        }

        private TabPage ScanPage()
        {
            var p = new TabPage("Scanning");
            var c = Column();
            c.Controls.Add(Heading("Scan engine", Font));
            c.Controls.Add(_engStd);
            c.Controls.Add(_engFast);
            c.Controls.Add(Note("The fast scan needs \"Run as administrator\" and an NTFS drive with a letter. Elsewhere (FAT/exFAT, network shares, " +
                               "or when not elevated) the standard scan is used automatically. It uses more memory while it runs."));
            c.Controls.Add(Heading("What to look at", Font));
            c.Controls.Add(_hidden); c.Controls.Add(_system); c.Controls.Add(_cloud); c.Controls.Add(_links);
            c.Controls.Add(Heading("Detail", Font));
            c.Controls.Add(Row(new Label { Text = "Keep the largest", AutoSize = true }, _top, new Label { Text = "files", AutoSize = true }));
            c.Controls.Add(Row(new Label { Text = "Show folders in the map from", AutoSize = true }, _detail, new Label { Text = "MB", AutoSize = true }));
            c.Controls.Add(Note("Smaller folders are added into their parent. Lower numbers show more detail but use more memory."));
            p.Controls.Add(c);
            return p;
        }

        private TabPage ActionsPage()
        {
            var p = new TabPage("File actions");
            var c = Column();
            c.Controls.Add(Heading("What VailITTopDisk may do to files it finds", Font));
            c.Controls.Add(_actRead); c.Controls.Add(_actRecycle); c.Controls.Add(_actFull);
            c.Controls.Add(Note("Every change asks for confirmation first. \"Open folder\", \"Copy path\" and \"Properties\" are always available because they change nothing."));
            c.Controls.Add(Heading("Safety", Font));
            c.Controls.Add(_protect);
            c.Controls.Add(Note("Leave this on unless you know exactly what a file is. Removing files that Windows or a program needs can stop them working."));
            p.Controls.Add(c);
            return p;
        }

        private TabPage ReportsPage()
        {
            var p = new TabPage("Reports");
            var c = Column();
            c.Controls.Add(Heading("Default folder", Font));
            var browse = new Button { Text = "Browse...", AutoSize = true };
            browse.Click += (o, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = _folder.Text, ShowNewFolderButton = true })
                    if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath;
            };
            c.Controls.Add(Row(_folder, browse));
            c.Controls.Add(Heading("Formats ticked by default", Font));
            c.Controls.Add(Row(_rHtml, _rPdf, _rXlsx, _rCsv));
            c.Controls.Add(_open);
            c.Controls.Add(Heading("Content", Font));
            c.Controls.Add(Row(new Label { Text = "List the largest", AutoSize = true }, _rows, new Label { Text = "files in PDF, Excel and CSV tables", AutoSize = true }));
            c.Controls.Add(Note("The HTML report always includes every file kept by the scan."));
            c.Controls.Add(Row(new Label { Text = "PDF page size", AutoSize = true }, _page));
            p.Controls.Add(c);
            return p;
        }

        private void LoadValues(AppSettings s)
        {
            _engStd.Checked = s.Engine == ScanEngine.Standard;
            _engFast.Checked = s.Engine == ScanEngine.FastNtfs;
            _hidden.Checked = s.IncludeHidden; _system.Checked = s.IncludeSystem;
            _cloud.Checked = s.IncludeCloudOnly; _links.Checked = s.FollowReparsePoints;
            _top.Value = Math.Max(_top.Minimum, Math.Min(_top.Maximum, s.TopCount));
            _detail.Value = Math.Max(_detail.Minimum, Math.Min(_detail.Maximum, s.MapDetailMB));
            _actRead.Checked = s.Actions == ActionMode.ReadOnly;
            _actRecycle.Checked = s.Actions == ActionMode.RecycleBin;
            _actFull.Checked = s.Actions == ActionMode.Full;
            _protect.Checked = s.ProtectWindowsFolders;
            _folder.Text = string.IsNullOrEmpty(s.ReportFolder) ? AppInfo.DefaultReportFolder : s.ReportFolder;
            _rHtml.Checked = s.ReportHtml; _rPdf.Checked = s.ReportPdf; _rXlsx.Checked = s.ReportXlsx; _rCsv.Checked = s.ReportCsv;
            _open.Checked = s.OpenAfterExport;
            _rows.Value = Math.Max(_rows.Minimum, Math.Min(_rows.Maximum, s.ReportRows));
            _page.SelectedItem = s.PdfPageSize == "A4" ? "A4" : "Letter";
        }

        private void SaveValues()
        {
            _s.Engine = _engFast.Checked ? ScanEngine.FastNtfs : ScanEngine.Standard;
            _s.IncludeHidden = _hidden.Checked; _s.IncludeSystem = _system.Checked;
            _s.IncludeCloudOnly = _cloud.Checked; _s.FollowReparsePoints = _links.Checked;
            _s.TopCount = (int)_top.Value; _s.MapDetailMB = (int)_detail.Value;
            _s.Actions = _actFull.Checked ? ActionMode.Full : _actRecycle.Checked ? ActionMode.RecycleBin : ActionMode.ReadOnly;
            _s.ProtectWindowsFolders = _protect.Checked;
            string f = _folder.Text.Trim();
            _s.ReportFolder = string.Equals(f, AppInfo.DefaultReportFolder, StringComparison.OrdinalIgnoreCase) ? "" : f;
            _s.ReportHtml = _rHtml.Checked; _s.ReportPdf = _rPdf.Checked; _s.ReportXlsx = _rXlsx.Checked; _s.ReportCsv = _rCsv.Checked;
            _s.OpenAfterExport = _open.Checked;
            _s.ReportRows = (int)_rows.Value;
            _s.PdfPageSize = (string)_page.SelectedItem ?? "Letter";
        }
    }
}
