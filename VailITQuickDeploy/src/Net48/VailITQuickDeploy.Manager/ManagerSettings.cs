using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using VailITQuickDeploy.Core;

namespace VailITQuickDeploy.Manager
{
    /// <summary>The manager's own settings (server list, folders). Saved in %APPDATA%\VailITQuickDeploy\manager.json.</summary>
    public sealed class ManagerSettings
    {
        public ManagerSettings()
        {
            Servers = new List<string>();
            PackageFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ServicePackage");
            InstallFolder = AppInfo.DefaultInstallFolder;
            RemoteDataFolder = @"C:\ProgramData\VailITQuickDeploy";
            LastConfigPath = "";
            MaxParallel = 8;
        }

        [Browsable(false)] public List<string> Servers { get; set; }
        [Description("Folder holding the service files (VailITQuickDeploy.exe ...) that 'Install / upgrade' copies to the servers.")]
        public string PackageFolder { get; set; }
        [Description("Where the service is installed on each server.")]
        public string InstallFolder { get; set; }
        [Description("The service's data folder on each server (fixed by the service: C:\\ProgramData\\VailITQuickDeploy).")]
        public string RemoteDataFolder { get; set; }
        [Browsable(false)] public string LastConfigPath { get; set; }
        [Description("How many servers are worked on at the same time.")]
        public int MaxParallel { get; set; }

        private static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.ProductName, "manager.json"); }
        }

        public static ManagerSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var settings = Json.Deserialize<ManagerSettings>(File.ReadAllText(FilePath));
                    if (settings != null) { if (settings.Servers == null) settings.Servers = new List<string>(); return settings; }
                }
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new ManagerSettings();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, Json.Serialize(this));
        }
    }
}
