using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
using VailITTopDisk.Core;

namespace VailITTopDisk.UI
{
    /// <summary>Things each edition's Program.cs sets up, and small Windows helpers used across the UI.</summary>
    public static class AppInfo
    {
        public const string Name = "VailITTopDisk";

        /// <summary>".NET 10 edition" or ".NET Framework 4.8 edition".</summary>
        public static string Edition { get; private set; }
        public static ISettingsStore Store { get; private set; }

        public static void Init(string edition, ISettingsStore store)
        {
            Edition = edition;
            Store = store;
        }

        public static string Version
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "1.0.0" : v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static string ExeFolder
        {
            get { return Path.GetDirectoryName(Application.ExecutablePath); }
        }

        private static bool? _admin;

        /// <summary>True when the app is running elevated ("as administrator").</summary>
        public static bool IsAdministrator
        {
            get
            {
                if (!_admin.HasValue)
                {
                    try
                    {
                        using (var id = WindowsIdentity.GetCurrent())
                            _admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                    }
                    catch { _admin = false; }
                }
                return _admin.Value;
            }
        }

        /// <summary>Starts a new elevated copy (Windows shows its UAC prompt). Returns false if the user said no.</summary>
        public static bool RestartAsAdministrator()
        {
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas", WorkingDirectory = ExeFolder };
                Process.Start(psi);
                return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;   // cancelled at the UAC prompt
            }
        }

        /// <summary>Opens a file or folder with its default program (Explorer for folders, the browser for .html).</summary>
        public static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Could not open " + path + "\n\n" + ex.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        /// <summary>Opens Explorer with the file selected.</summary>
        public static void ShowInExplorer(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
                else MessageBox.Show("This item no longer exists:\n" + path, Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        public static string DefaultReportFolder
        {
            get
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(docs, "VailITTopDisk Reports");
            }
        }
    }
}
