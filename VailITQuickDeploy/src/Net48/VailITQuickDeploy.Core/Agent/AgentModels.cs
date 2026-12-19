using System;
using System.Collections.Generic;
using System.IO;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;

namespace VailITQuickDeploy.Core.Agent
{
    /// <summary>
    /// A request to the service ("run this job now", "collect network settings now"), written encrypted with
    /// the configuration password into the service's inbox folder. Same format as the .NET 10 edition.
    /// </summary>
    public sealed class AgentCommand
    {
        public const string RunJob = "run", RunAll = "run-all", NetInfo = "netinfo", Reload = "reload";

        public AgentCommand()
        {
            Action = RunJob;
            Job = RequestedBy = RequestedUtc = "";
            Nonce = Guid.NewGuid().ToString("N");
        }

        public string Action { get; set; }
        public string Job { get; set; }
        public string RequestedBy { get; set; }
        public string RequestedUtc { get; set; }
        public string Nonce { get; set; }

        public static AgentCommand Create(string action, string job = "")
        {
            return new AgentCommand
            {
                Action = action,
                Job = job,
                RequestedBy = Environment.UserDomainName + "\\" + Environment.UserName + " on " + Environment.MachineName,
                RequestedUtc = DateTime.UtcNow.ToString("o"),
            };
        }

        public void WriteTo(DataPaths paths, string password)
        {
            Directory.CreateDirectory(paths.InboxFolder);
            string name = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Nonce.Substring(0, 8) + ".vqc";
            ConfigStore.WriteAtomic(Path.Combine(paths.InboxFolder, name), VaultCrypto.EncryptString(Json.Serialize(this, false), password));
        }

        public static AgentCommand Read(byte[] data, string password)
        {
            var command = Json.Deserialize<AgentCommand>(VaultCrypto.DecryptString(data, password));
            if (command == null) throw new InvalidDataException("Empty command.");
            return command;
        }
    }

    /// <summary>What the service reports about itself in status.json (read by the manager). Contains no secrets.</summary>
    public sealed class AgentStatus
    {
        public AgentStatus()
        {
            ComputerName = Environment.MachineName;
            Edition = AppInfo.Edition;
            Version = AppInfo.Version;
            State = "Starting";
            ServiceStartedUtc = HeartbeatUtc = ConfigName = ConfigError = NetInfoLastUtc = NetInfoLastResult = "";
            RunningJobs = new List<string>();
            Jobs = new List<JobStatus>();
        }

        public string ComputerName { get; set; }
        public string Edition { get; set; }
        public string Version { get; set; }
        public string State { get; set; }
        public string ServiceStartedUtc { get; set; }
        public string HeartbeatUtc { get; set; }
        public bool PasswordSet { get; set; }
        public bool ConfigLoaded { get; set; }
        public string ConfigName { get; set; }
        public string ConfigError { get; set; }
        public int JobCount { get; set; }
        public List<string> RunningJobs { get; set; }
        public List<JobStatus> Jobs { get; set; }
        public string NetInfoLastUtc { get; set; }
        public string NetInfoLastResult { get; set; }

        public static AgentStatus TryRead(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var status = Json.Deserialize<AgentStatus>(File.ReadAllText(path));
                if (status != null && status.Jobs == null) status.Jobs = new List<JobStatus>();
                if (status != null && status.RunningJobs == null) status.RunningJobs = new List<string>();
                return status;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }          // bad JSON
            catch (InvalidOperationException) { return null; }  // bad JSON
        }
    }

    public sealed class JobStatus
    {
        public JobStatus() { JobId = JobName = LastStartUtc = LastEndUtc = Summary = Reason = LogFile = ""; }

        public string JobId { get; set; }
        public string JobName { get; set; }
        public string LastStartUtc { get; set; }
        public string LastEndUtc { get; set; }
        public bool? Success { get; set; }
        public string Summary { get; set; }
        public string Reason { get; set; }
        public string LogFile { get; set; }
    }
}
