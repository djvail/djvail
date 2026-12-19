using System.Reflection;

namespace VailITQuickDeploy.Core;

/// <summary>Names and folders used by every part of VailITQuickDeploy.</summary>
public static class AppInfo
{
    public const string ProductName = "VailITQuickDeploy";
    public const string ServiceName = "VailITQuickDeploy";
    public const string ServiceDisplayName = "VailIT QuickDeploy Agent";
    public const string ServiceDescription =
        "Runs encrypted VailITQuickDeploy jobs (batch/PowerShell and SQL scripts) and collects network settings.";
    public const string Edition = ".NET 10";
    public const string ExeName = "VailITQuickDeploy.exe";

    /// <summary>Where the service is installed (on every server).</summary>
    public const string DefaultInstallFolder = @"C:\Program Files\VailITQuickDeploy";

    /// <summary>Where the service keeps its configuration, keys, status and logs.</summary>
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductName);

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
}

/// <summary>The files inside a data folder. Used locally by the service and remotely (via \\server\C$) by the manager.</summary>
public sealed class DataPaths(string root)
{
    public string Root { get; } = root;
    public string ConfigFile => Path.Combine(Root, "config.vqd");
    public string StatusFile => Path.Combine(Root, "status.json");
    public string PublicKeyFile => Path.Combine(Root, "public.key");
    public string PrivateKeyFile => Path.Combine(Root, "service.key");
    public string PasswordFile => Path.Combine(Root, "password.dat");
    public string PendingPasswordFile => Path.Combine(Root, "password.vqk");
    public string InboxFolder => Path.Combine(Root, "inbox");
    public string LogFolder => Path.Combine(Root, "logs");
    public string RunLogFolder => Path.Combine(Root, "logs", "runs");
    public string WorkFolder => Path.Combine(Root, "work");
    public string NetInfoFolder => Path.Combine(Root, "NetInfo");

    public static DataPaths Local { get; } = new(AppInfo.DataFolder);
}
