using System;
using System.IO;
using System.Reflection;

namespace VailITQuickDeploy.Core
{
    /// <summary>Names and folders used by every part of VailITQuickDeploy.</summary>
    public static class AppInfo
    {
        public const string ProductName = "VailITQuickDeploy";
        public const string ServiceName = "VailITQuickDeploy";
        public const string ServiceDisplayName = "VailIT QuickDeploy Agent";
        public const string ServiceDescription =
            "Runs encrypted VailITQuickDeploy jobs (batch/PowerShell and SQL scripts) and collects network settings.";
        public const string Edition = ".NET Framework 4.8";
        public const string ExeName = "VailITQuickDeploy.exe";

        /// <summary>Where the service is installed (on every server).</summary>
        public const string DefaultInstallFolder = @"C:\Program Files\VailITQuickDeploy";

        /// <summary>Where the service keeps its configuration, keys, status and logs.</summary>
        public static readonly string DataFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductName);

        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    }

    /// <summary>The files inside a data folder. Used locally by the service and remotely (via \\server\C$) by the manager.</summary>
    public sealed class DataPaths
    {
        public DataPaths(string root) { Root = root; }

        public string Root { get; }
        public string ConfigFile { get { return Path.Combine(Root, "config.vqd"); } }
        public string StatusFile { get { return Path.Combine(Root, "status.json"); } }
        public string PublicKeyFile { get { return Path.Combine(Root, "public.key"); } }
        public string PrivateKeyFile { get { return Path.Combine(Root, "service.key"); } }
        public string PasswordFile { get { return Path.Combine(Root, "password.dat"); } }
        public string PendingPasswordFile { get { return Path.Combine(Root, "password.vqk"); } }
        public string InboxFolder { get { return Path.Combine(Root, "inbox"); } }
        public string LogFolder { get { return Path.Combine(Root, "logs"); } }
        public string RunLogFolder { get { return Path.Combine(Root, "logs", "runs"); } }
        public string WorkFolder { get { return Path.Combine(Root, "work"); } }
        public string NetInfoFolder { get { return Path.Combine(Root, "NetInfo"); } }

        public static readonly DataPaths Local = new DataPaths(AppInfo.DataFolder);
    }
}
