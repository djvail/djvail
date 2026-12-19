using System.Text.Json;
using VailITQuickDeploy.Core.Crypto;

namespace VailITQuickDeploy.Core.Config;

/// <summary>Reads and writes configuration files: plain JSON, or encrypted .vqd.</summary>
public static class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string ToJson(DeployConfig config) => JsonSerializer.Serialize(config, JsonOptions);

    public static DeployConfig FromJson(string json) =>
        Normalize(JsonSerializer.Deserialize<DeployConfig>(json, JsonOptions) ?? new DeployConfig());

    public static DeployConfig Load(string path, string password)
    {
        byte[] data = File.ReadAllBytes(path);
        if (!VaultCrypto.LooksEncrypted(data))
            throw new InvalidDataException($"{path} is not an encrypted configuration. Use 'config import' to encrypt a JSON file.");
        return FromJson(VaultCrypto.DecryptString(data, password));
    }

    public static void Save(DeployConfig config, string path, string password) =>
        WriteAtomic(path, VaultCrypto.EncryptString(ToJson(config), password));

    /// <summary>Write to a temporary file then swap it in, so a reader never sees half a file.</summary>
    public static void WriteAtomic(string path, byte[] data)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Older or hand-written files may leave sections out; fill them in.</summary>
    private static DeployConfig Normalize(DeployConfig c)
    {
        c.Jobs ??= [];
        c.NetworkInfo ??= new NetworkInfoSettings();
        foreach (var j in c.Jobs)
        {
            j.Id = string.IsNullOrWhiteSpace(j.Id) ? Guid.NewGuid().ToString("N")[..12] : j.Id;
            j.Schedule ??= new JobSchedule();
            j.RunAs ??= new RunAsAccount();
            j.Script ??= new ScriptStep();
            j.Sql ??= new SqlStep();
        }
        return c;
    }
}
