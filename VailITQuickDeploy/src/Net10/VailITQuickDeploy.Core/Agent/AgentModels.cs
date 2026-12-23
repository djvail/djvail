using System.Text.Json;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;

namespace VailITQuickDeploy.Core.Agent;

/// <summary>
/// A request to the service ("run this job now", "collect network settings now"). The manager or the
/// command line writes it, encrypted with the configuration password, into the service's inbox folder.
/// A command that does not open with the password is rejected, so only someone who knows the password
/// can make the service run anything.
/// </summary>
public sealed class AgentCommand
{
    public const string RunJob = "run", RunAll = "run-all", NetInfo = "netinfo", Reload = "reload";

    public string Action { get; set; } = RunJob;
    public string Job { get; set; } = "";              // job id or name, for "run"
    public string RequestedBy { get; set; } = "";
    public string RequestedUtc { get; set; } = "";    // ISO 8601
    public string Nonce { get; set; } = Guid.NewGuid().ToString("N");

    public static AgentCommand Create(string action, string job = "") => new()
    {
        Action = action,
        Job = job,
        RequestedBy = $"{Environment.UserDomainName}\\{Environment.UserName} on {Environment.MachineName}",
        RequestedUtc = DateTime.UtcNow.ToString("o"),
    };

    /// <summary>Drops the command into a data folder's inbox (local, or \\server\C$\ProgramData\VailITQuickDeploy).</summary>
    public void WriteTo(DataPaths paths, string password)
    {
        Directory.CreateDirectory(paths.InboxFolder);
        string name = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Nonce[..8]}.vqc";
        ConfigStore.WriteAtomic(Path.Combine(paths.InboxFolder, name), VaultCrypto.EncryptString(JsonSerializer.Serialize(this), password));
    }

    public static AgentCommand Read(byte[] data, string password) =>
        JsonSerializer.Deserialize<AgentCommand>(VaultCrypto.DecryptString(data, password)) ?? throw new InvalidDataException("Empty command.");
}

/// <summary>What the service reports about itself in status.json (read by the manager). Contains no secrets.</summary>
public sealed class AgentStatus
{
    public string ComputerName { get; set; } = Environment.MachineName;
    public string Edition { get; set; } = AppInfo.Edition;
    public string Version { get; set; } = AppInfo.Version;
    public string State { get; set; } = "Starting";
    public string ServiceStartedUtc { get; set; } = "";
    public string HeartbeatUtc { get; set; } = "";
    public bool PasswordSet { get; set; }
    public bool ConfigLoaded { get; set; }
    public string ConfigName { get; set; } = "";
    public string ConfigError { get; set; } = "";
    public int JobCount { get; set; }
    public List<string> RunningJobs { get; set; } = [];
    public List<JobStatus> Jobs { get; set; } = [];
    public string NetInfoLastUtc { get; set; } = "";
    public string NetInfoLastResult { get; set; } = "";

    public static AgentStatus? TryRead(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<AgentStatus>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
}

public sealed class JobStatus
{
    public string JobId { get; set; } = "";
    public string JobName { get; set; } = "";
    public string LastStartUtc { get; set; } = "";
    public string LastEndUtc { get; set; } = "";
    public bool? Success { get; set; }
    public string Summary { get; set; } = "";
    public string Reason { get; set; } = "";
    public string LogFile { get; set; } = "";
}
