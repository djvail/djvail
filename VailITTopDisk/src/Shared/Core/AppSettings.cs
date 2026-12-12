using System;
using System.Collections.Generic;

namespace VailITTopDisk.Core
{
    /// <summary>What the app may do to the files it finds. Read-only is the default.</summary>
    public enum ActionMode
    {
        /// <summary>Never changes anything on disk. Open folder, copy path and Properties still work.</summary>
        ReadOnly = 0,
        /// <summary>Adds "Move to Recycle Bin" (after a confirmation). Nothing is deleted permanently.</summary>
        RecycleBin = 1,
        /// <summary>Adds "Delete permanently" and "Move to..." as well (each after a confirmation).</summary>
        Full = 2
    }

    /// <summary>
    /// Everything that is remembered between runs. Plain public properties only (no DateTime), so the
    /// .NET 10 edition (System.Text.Json) and the .NET 4.8 edition (DataContractJsonSerializer) read
    /// and write the same file. Defaults are the safest choices.
    /// </summary>
    public sealed class AppSettings
    {
        public AppSettings()
        {
            Engine = ScanEngine.Standard;
            IncludeHidden = true;
            IncludeSystem = false;
            IncludeCloudOnly = false;
            FollowReparsePoints = false;
            TopCount = 1000;
            MapDetailMB = 10;

            Actions = ActionMode.ReadOnly;
            ProtectWindowsFolders = true;

            ReportFolder = "";
            ReportHtml = true;
            ReportPdf = true;
            ReportCsv = false;
            ReportXlsx = false;
            OpenAfterExport = true;
            ReportRows = 500;
            PdfPageSize = "Letter";

            LastTargets = new List<string>();
            IncludeExtensions = "";
            ExcludeExtensions = "";
            NamePatterns = "";
            ExcludeFolders = "";
            MinSizeText = "";
            DatePreset = 0;
        }

        // ---- Scanning ----
        public ScanEngine Engine { get; set; }
        public bool IncludeHidden { get; set; }
        public bool IncludeSystem { get; set; }
        public bool IncludeCloudOnly { get; set; }
        public bool FollowReparsePoints { get; set; }
        public int TopCount { get; set; }
        public int MapDetailMB { get; set; }

        // ---- File actions ----
        public ActionMode Actions { get; set; }
        /// <summary>Refuse actions on files in the Windows folder, Program Files and on paging/hibernation files.</summary>
        public bool ProtectWindowsFolders { get; set; }

        // ---- Reports ----
        /// <summary>Empty = Documents\VailITTopDisk Reports.</summary>
        public string ReportFolder { get; set; }
        public bool ReportHtml { get; set; }
        public bool ReportPdf { get; set; }
        public bool ReportCsv { get; set; }
        public bool ReportXlsx { get; set; }
        public bool OpenAfterExport { get; set; }
        /// <summary>Rows in the "largest files" tables of PDF/Excel/CSV reports (HTML always gets them all).</summary>
        public int ReportRows { get; set; }
        /// <summary>"Letter" or "A4".</summary>
        public string PdfPageSize { get; set; }

        // ---- Last used filter panel ----
        public List<string> LastTargets { get; set; }
        public string IncludeExtensions { get; set; }
        public string ExcludeExtensions { get; set; }
        public string NamePatterns { get; set; }
        public string ExcludeFolders { get; set; }
        public string MinSizeText { get; set; }
        public int DatePreset { get; set; }

        // ---- Window ----
        public int WindowLeft { get; set; }
        public int WindowTop { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }

        /// <summary>Puts any out-of-range values (e.g. from a hand-edited file) back in range.</summary>
        public void Normalise()
        {
            if (!Enum.IsDefined(typeof(ScanEngine), Engine)) Engine = ScanEngine.Standard;
            if (!Enum.IsDefined(typeof(ActionMode), Actions)) Actions = ActionMode.ReadOnly;
            TopCount = Clamp(TopCount, 10, 100000, 1000);
            MapDetailMB = Clamp(MapDetailMB, 1, 10240, 10);
            ReportRows = Clamp(ReportRows, 10, 100000, 500);
            if (PdfPageSize != "A4") PdfPageSize = "Letter";
            if (LastTargets == null) LastTargets = new List<string>();
            if (ReportFolder == null) ReportFolder = "";
            if (IncludeExtensions == null) IncludeExtensions = "";
            if (ExcludeExtensions == null) ExcludeExtensions = "";
            if (NamePatterns == null) NamePatterns = "";
            if (ExcludeFolders == null) ExcludeFolders = "";
            if (MinSizeText == null) MinSizeText = "";
            if (DatePreset < 0) DatePreset = 0;
        }

        private static int Clamp(int v, int min, int max, int fallback)
        {
            if (v == 0) return fallback;
            return v < min ? min : v > max ? max : v;
        }
    }

    /// <summary>Loads and saves <see cref="AppSettings"/>. Each edition supplies its own JSON code.</summary>
    public interface ISettingsStore
    {
        AppSettings Load();
        void Save(AppSettings settings);
        /// <summary>Where the file lives (shown in Settings).</summary>
        string FilePath { get; }
    }
}

namespace VailITTopDisk.Core
{
    /// <summary>Where the settings file lives.</summary>
    public static class SettingsLocation
    {
        public const string FileName = "VailITTopDisk.settings.json";

        /// <summary>
        /// Portable mode: if a settings file already sits next to the program, use it (handy on a USB stick).
        /// Otherwise %APPDATA%\VailITTopDisk\VailITTopDisk.settings.json.
        /// </summary>
        public static string Resolve(string exeFolder)
        {
            try
            {
                string portable = System.IO.Path.Combine(exeFolder, FileName);
                if (System.IO.File.Exists(portable)) return portable;
            }
            catch { }
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return System.IO.Path.Combine(System.IO.Path.Combine(appData, "VailITTopDisk"), FileName);
        }
    }
}
