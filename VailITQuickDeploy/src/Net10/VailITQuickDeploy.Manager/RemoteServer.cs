using System.ServiceProcess;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Manager;

/// <summary>
/// Everything the manager does to one server. It only uses what Windows already provides for
/// administrators - the admin share (\\server\C$) for files and the Service Control Manager for the
/// service - so the agent needs no open network port of its own.
/// </summary>
public sealed class RemoteServer(string name, ManagerSettings settings)
{
    public string Name { get; } = name.Trim();

    public bool IsLocal => Name is "." or "localhost" || Name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>C:\Some\Folder on the server -> \\server\C$\Some\Folder (or the local path for this PC).</summary>
    public string ToAdminPath(string localPath)
    {
        if (IsLocal) return localPath;
        if (localPath.Length < 3 || localPath[1] != ':') throw new ArgumentException($"'{localPath}' must be a full path such as C:\\Folder.");
        return $@"\\{Name}\{char.ToUpperInvariant(localPath[0])}$\{localPath[3..]}";
    }

    public DataPaths Data => new(ToAdminPath(settings.RemoteDataFolder));
    private string MachineForScm => IsLocal ? "." : Name;

    public ServiceControllerStatus? GetServiceStatus()
    {
        using var sc = new ServiceController(AppInfo.ServiceName, MachineForScm);
        try { return sc.Status; }
        // 1060 = the service does not exist. Anything else (access denied, server offline) is thrown.
        catch (InvalidOperationException ex) when (ex.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 }) { return null; }
    }

    public AgentStatus? ReadStatus() => AgentStatus.TryRead(Data.StatusFile);

    public async Task InstallOrUpgradeAsync(Action<string> log, CancellationToken ct)
    {
        string package = settings.PackageFolder;
        if (!File.Exists(Path.Combine(package, AppInfo.ExeName)))
            throw new InvalidOperationException($"The service package was not found: {Path.Combine(package, AppInfo.ExeName)} (Tools > Settings).");

        var before = GetServiceStatus();
        if (before is not null and not ServiceControllerStatus.Stopped)
        {
            log("Stopping the service for the upgrade...");
            await StopAsync(ct);
        }

        string target = ToAdminPath(settings.InstallFolder);
        log($"Copying {package} -> {target}");
        int count = await Task.Run(() => CopyFolder(package, target, ct), ct);
        log($"Copied {count} file(s).");

        if (before is null)
        {
            log("Creating the service...");
            foreach (var command in ServiceControl.InstallCommands(Path.Combine(settings.InstallFolder, AppInfo.ExeName), IsLocal ? null : Name))
            {
                var (code, output) = await Task.Run(() => ServiceControl.RunSc(command), ct);
                if (code != 0) throw new InvalidOperationException($"sc.exe {command[IsLocal ? 0 : 1]} failed: {output}");
            }
        }

        log("Starting the service...");
        await StartAsync(ct);

        // The service writes public.key on its first start; the password push needs it.
        for (int i = 0; i < 20 && !File.Exists(Data.PublicKeyFile); i++) await Task.Delay(1000, ct);
        log(File.Exists(Data.PublicKeyFile) ? "Service is running." : "Service started, but public.key has not appeared yet.");
    }

    public async Task UninstallAsync(Action<string> log, CancellationToken ct)
    {
        if (GetServiceStatus() is null) { log("The service is not installed."); return; }
        await StopAsync(ct);
        var (code, output) = await Task.Run(() => ServiceControl.RunSc(ServiceControl.DeleteCommand(IsLocal ? null : Name)), ct);
        if (code != 0) throw new InvalidOperationException("sc.exe delete failed: " + output);
        log($"Service removed. Program files left in {ToAdminPath(settings.InstallFolder)}, data in {Data.Root}.");
    }

    public Task StartAsync(CancellationToken ct) => Task.Run(() =>
    {
        using var sc = new ServiceController(AppInfo.ServiceName, MachineForScm);
        if (sc.Status != ServiceControllerStatus.Running) sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
    }, ct);

    public Task StopAsync(CancellationToken ct) => Task.Run(() =>
    {
        using var sc = new ServiceController(AppInfo.ServiceName, MachineForScm);
        if (sc.Status != ServiceControllerStatus.Stopped) sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(90));
    }, ct);

    /// <summary>Copies the encrypted configuration to the server. It is already encrypted; it is never sent in clear text.</summary>
    public void PushConfig(byte[] encryptedConfig)
    {
        Directory.CreateDirectory(Data.Root);
        ConfigStore.WriteAtomic(Data.ConfigFile, encryptedConfig);
    }

    /// <summary>Encrypts the password with the server's public key (only that server can read it) and delivers it.</summary>
    public void PushPassword(string password)
    {
        if (!File.Exists(Data.PublicKeyFile))
            throw new InvalidOperationException("public.key was not found: install and start the service on this server first.");
        byte[] wrapped = MachineSecrets.WrapPasswordForServer(File.ReadAllText(Data.PublicKeyFile), password);
        ConfigStore.WriteAtomic(Data.PendingPasswordFile, wrapped);
    }

    public void Send(AgentCommand command, string password) => command.WriteTo(Data, password);

    public (int ExitCode, string Output) CreateScheduledTask(ScheduledTaskOptions options)
    {
        var args = ScheduledTaskBuilder.BuildCreateArguments(options);
        if (!IsLocal) args = ScheduledTaskBuilder.ForRemote(args, Name);
        return ServiceControl.RunSchtasks(args);
    }

    /// <summary>The newest service log and run log, for the details pane.</summary>
    public string ReadRecentLogs(int lines = 80)
    {
        var parts = new List<string>();
        foreach (var (folder, title) in new[] { (Data.LogFolder, "Service log"), (Data.RunLogFolder, "Latest run log") })
        {
            if (!Directory.Exists(folder)) continue;
            var newest = new DirectoryInfo(folder).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (newest is null) continue;
            var text = ReadShared(newest.FullName).ReplaceLineEndings("\n").Split('\n');
            parts.Add($"===== {title}: {newest.FullName}\r\n" + string.Join("\r\n", text.TakeLast(lines)));
        }
        return parts.Count == 0 ? "(no logs yet)" : string.Join("\r\n\r\n", parts);
    }

    private static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        return reader.ReadToEnd();
    }

    private static int CopyFolder(string source, string target, CancellationToken ct)
    {
        int count = 0;
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            for (int attempt = 1; ; attempt++)
            {
                try { File.Copy(file, dest, overwrite: true); break; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(2000); }   // the old exe may take a moment to unlock
            }
            count++;
        }
        return count;
    }
}
