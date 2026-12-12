using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting;

namespace VailITTopDisk.UI
{
    /// <summary>Writes the chosen report formats for a scan result.</summary>
    public static class ReportExporter
    {
        /// <summary>Returns the files written. Runs fine on a background thread.</summary>
        public static List<string> Export(ScanResult result, AppSettings s, string folder, bool html, bool pdf, bool csv, bool xlsx)
        {
            Directory.CreateDirectory(folder);
            var model = new ReportModel(result, s.ReportRows, AppInfo.Version);
            string b = Path.Combine(folder, model.BaseFileName);
            var written = new List<string>();
            if (html) { HtmlReport.Write(model, b + ".html"); written.Add(b + ".html"); }
            if (pdf) { PdfReport.Write(model, b + ".pdf", s.PdfPageSize == "A4"); written.Add(b + ".pdf"); }
            if (xlsx)
            {
                var pics = new List<Tuple<string, byte[], int, int>>();
                pics.Add(Tuple.Create("Folder map", TreemapControl.RenderPng(model.FolderMap, 1400, 860), 1400, 860));
                pics.Add(Tuple.Create("File map (largest files by type)", TreemapControl.RenderPng(model.FileMap, 1400, 860), 1400, 860));
                XlsxReport.Write(model, b + ".xlsx", pics);
                written.Add(b + ".xlsx");
            }
            if (csv) written.AddRange(CsvReport.Write(model, b));
            return written;
        }
    }

    /// <summary>"Export report" dialog: pick formats and folder.</summary>
    public sealed class ExportDialog : Form
    {
        private readonly CheckBox _html = new CheckBox { Text = "Interactive HTML  (zoomable maps, sunburst, searchable tables)", AutoSize = true };
        private readonly CheckBox _pdf = new CheckBox { Text = "PDF  (printable: summary, maps, charts, tables)", AutoSize = true };
        private readonly CheckBox _xlsx = new CheckBox { Text = "Excel workbook (.xlsx)  (sheets, live charts, map pictures)", AutoSize = true };
        private readonly CheckBox _csv = new CheckBox { Text = "CSV  (files, folders and types, for scripts and other tools)", AutoSize = true };
        private readonly TextBox _folder = new TextBox { Width = 380 };
        private readonly CheckBox _open = new CheckBox { Text = "Open the report when done", AutoSize = true };
        private readonly AppSettings _s;

        public string Folder { get { return _folder.Text.Trim(); } }
        public bool Html { get { return _html.Checked; } }
        public bool Pdf { get { return _pdf.Checked; } }
        public bool Xlsx { get { return _xlsx.Checked; } }
        public bool Csv { get { return _csv.Checked; } }
        public bool OpenAfter { get { return _open.Checked; } }

        public ExportDialog(AppSettings s)
        {
            _s = s;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Export report";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            _html.Checked = s.ReportHtml; _pdf.Checked = s.ReportPdf; _xlsx.Checked = s.ReportXlsx; _csv.Checked = s.ReportCsv;
            _folder.Text = string.IsNullOrEmpty(s.ReportFolder) ? AppInfo.DefaultReportFolder : s.ReportFolder;
            _open.Checked = s.OpenAfterExport;

            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            t.Controls.Add(new Label { Text = "Formats", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 0, 3, 6) });
            t.Controls.Add(_html); t.Controls.Add(_pdf); t.Controls.Add(_xlsx); t.Controls.Add(_csv);
            t.Controls.Add(new Label { Text = "Save in", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 6) });
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            var browse = new Button { Text = "Browse...", AutoSize = true };
            browse.Click += (o, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = Folder, ShowNewFolderButton = true })
                    if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath;
            };
            row.Controls.Add(_folder); row.Controls.Add(browse);
            t.Controls.Add(row);
            t.Controls.Add(_open);
            t.Controls.Add(new Label { Text = "Report tables list the largest " + s.ReportRows + " files (change in Settings > Reports).", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 8, 3, 3) });

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var ok = new Button { Text = "Export", AutoSize = true };
            ok.Click += (o, e) =>
            {
                if (!Html && !Pdf && !Xlsx && !Csv) { MessageBox.Show(this, "Choose at least one format.", AppInfo.Name); return; }
                if (Folder.Length == 0) { MessageBox.Show(this, "Choose a folder to save in.", AppInfo.Name); return; }
                _s.ReportHtml = Html; _s.ReportPdf = Pdf; _s.ReportXlsx = Xlsx; _s.ReportCsv = Csv; _s.OpenAfterExport = OpenAfter;
                _s.ReportFolder = string.Equals(Folder, AppInfo.DefaultReportFolder, StringComparison.OrdinalIgnoreCase) ? "" : Folder;
                DialogResult = DialogResult.OK;
            };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
            t.Controls.Add(buttons);
            Controls.Add(t);
            AcceptButton = ok; CancelButton = cancel;
            ResumeLayout(false);
            PerformLayout();
        }
    }
}
