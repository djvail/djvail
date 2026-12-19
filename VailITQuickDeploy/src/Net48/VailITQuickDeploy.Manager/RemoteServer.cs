using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Scheduling;

namespace VailITQuickDeploy.Manager
{
    /// <summary>
    /// Everything the manager does to one server, through the admin share (\\server\C$) and the
    /// Service Control Manager only. Same as the .NET 10 edition.
    /// </summary>
    public sealed class RemoteServer
    {
        private readonly ManagerSettings _settings;

        public RemoteServer(string name, ManagerSettings settings)
        {
            Name = name.Trim();
            _settings = settings;
        }

        public string Name { get; }

        public bool IsLocal
        {
            get { return Name == "." || Name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || Name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase); }
        }

        public string ToAdminPath(string localPath)
        {
            if (IsLocal) return localPath;
            if (localPath.Length < 3 || localPath[1] != ':') throw new ArgumentException("'" + localPath + "' must be a full path such as C:\\Folder.");
            return @"\\" + Name + @"\" + char.ToUpperInvariant(localPath[0]) + @"$\" + localPath.Substring(3);
        }

        public DataPaths Data { get { return new DataPaths(ToAdminPath(_settings.RemoteDataFolder)); } }
        private string MachineForScm { get { return IsLocal ? "." : Name; } }

        public ServiceControllerStatus? GetServiceStatus()
        {
            using (var sc = new ServiceController(AppInfo.ServiceName, MachineForScm))
            {
                try { return sc.Status; }
                catch (InvalidOperationException ex)
                {
                    // 1060 = the service does not exist. Anything else (access denied, server offline) is thrown.
                    var win32 = ex.InnerException as System.ComponentModel.Win32Exception;
                    if (win32 != null && win32.NativeErrorCode == 1060) return null;
                    throw;
                }
            }
        }

        public AgentStatus ReadStatus() { return AgentStatus.TryRead(Data.StatusFile); }

        public async Task InstallOrUpgradeAsync(Action<string> log, CancellationToken ct)
        {
            string package = _settings.PackageFolder;
            if (!File.Exists(Path.Combine(package, AppInfo.ExeName)))
                throw new InvalidOperationException("The service package was not found: " + Path.Combine(package, AppInfo.ExeName) + " (Tools > Settings).");

            var before = GetServiceStatus();
            if (before != null && before != ServiceControllerStatus.Stopped)
            {
                log("Stopping the service for the upgrade...");
                await StopAsync(ct);
            }

            string target = ToAdminPath(_settings.InstallFolder);
            log("Copying " + package + " -> " + target);
            int count = await Task.Run(() => CopyFolder(package, target, ct), ct);
            log("Copied " + count + " file(s).");

            if (before == null)
            {
                log("Creating the service...");
                foreach (var command in ServiceControl.InstallCommands(Path.Combine(_settings.InstallFolder, AppInfo.ExeName), IsLocal ? null : Name))
                {
                    var result = await Task.Run(() => ServiceControl.RunSc(command), ct);
                    if (result.Item1 != 0) throw new InvalidOperationException("sc.exe " + command[IsLocal ? 0 : 1] + " failed: " + result.Item2);
                }
            }

            log("Starting the service...");
            await StartAsync(ct);

            for (int i = 0; i < 20 && !File.Exists(Data.PublicKeyFile); i++) await Task.Delay(1000, ct);
            log(File.Exists(Data.PublicKeyFile) ? "Service is running." : "Service started, but public.key has not appeared yet.");
        }

        public async Task UninstallAsync(Action<string> log, CancellationToken ct)
        {
            if (GetServiceStatus() == null) { log("The service is not installed."); return; }
            await StopAsync(ct);
            var result = await Task.Run(() => ServiceControl.RunSc(ServiceControl.DeleteCommand(IsLocal ? null : Name)), ct);
            if (result.Item1 != 0) throw new InvalidOperationException("sc.exe delete failed: " + result.Item2);
            log("Service removed. Program files left in " + ToAdminPath(_settings.InstallFolder) + ", data in " + Data.Root + ".");
        }

        public Task StartAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                using (var sc = new ServiceController(AppInfo.ServiceName, MachineForScm))
                {
                    if (sc.Status != ServiceControllerStatus.Running) sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
                }
            }, ct);
        }

        public Task StopAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                using (var sc = new ServiceController(AppInfo.ServiceName, MachineForScm))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped) sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(90));
                }
            }, ct);
        }

        public void PushConfig(byte[] encryptedConfig)
        {
            Directory.CreateDirectory(Data.Root);
            ConfigStore.WriteAtomic(Data.ConfigFile, encryptedConfig);
        }

        public void PushPassword(string password)
        {
            if (!File.Exists(Data.PublicKeyFile))
                throw new InvalidOperationException("public.key was not found: install and start the service on this server first.");
            byte[] wrapped = MachineSecrets.WrapPasswordForServer(File.ReadAllText(Data.PublicKeyFile), password);
            ConfigStore.WriteAtomic(Data.PendingPasswordFile, wrapped);
        }

        public void Send(AgentCommand command, string password) { command.WriteTo(Data, password); }

        public Tuple<int, string> CreateScheduledTask(ScheduledTaskOptions options)
        {
            var args = ScheduledTaskBuilder.BuildCreateArguments(options);
            if (!IsLocal) args = ScheduledTaskBuilder.ForRemote(args, Name);
            return ServiceControl.RunSchtasks(args);
        }

        public string ReadRecentLogs(int lines = 80)
        {
            var parts = new List<string>();
            foreach (var pair in new[] { Tuple.Create(Data.LogFolder, "Service log"), Tuple.Create(Data.RunLogFolder, "Latest run log") })
            {
                if (!Directory.Exists(pair.Item1)) continue;
                var newest = new DirectoryInfo(pair.Item1).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (newest == null) continue;
                var text = ReadShared(newest.FullName).Replace("\r\n", "\n").Split('\n');
                // No TakeLast in .NET Framework 4.8.
                parts.Add("===== " + pair.Item2 + ": " + newest.FullName + "\r\n" + string.Join("\r\n", text.Skip(Math.Max(0, text.Length - lines))));
            }
            return parts.Count == 0 ? "(no logs yet)" : string.Join("\r\n\r\n", parts);
        }

        private static string ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fs))
                return reader.ReadToEnd();
        }

        private static int CopyFolder(string source, string target, CancellationToken ct)
        {
            int count = 0;
            string root = source.TrimEnd('\\') + "\\";
            Directory.CreateDirectory(target);
            foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(target, dir.Substring(root.Length)));   // no Path.GetRelativePath in 4.8
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                string dest = Path.Combine(target, file.Substring(root.Length));
                for (int attempt = 1; ; attempt++)
                {
                    try { File.Copy(file, dest, true); break; }
                    catch (IOException) when (attempt < 5) { Thread.Sleep(2000); }
                }
                count++;
            }
            return count;
        }
    }
}
