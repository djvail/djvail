using System.Text;
using System.Text.Json;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Network;

public sealed record NetInfoSaveResult(IReadOnlyList<string> Files, bool FirstCollection, IReadOnlyList<string> Changes, string? ChangeLogFile);

/// <summary>
/// Saves a network snapshot as text and/or JSON (default name: the computer name), to a local folder
/// or a network share, and records what changed since the previous collection.
/// </summary>
public static class NetworkInfoWriter
{
    private const string SettingsMarker = "----- Settings -----";
    private const string IpconfigMarker = "----- ipconfig /all -----";
    private const string EndMarker = "----- End -----";
    private static readonly HashSet<string> NotCompared = new(StringComparer.OrdinalIgnoreCase) { "Speed" };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static NetInfoSaveResult Save(NetworkSnapshot snapshot, NetworkInfoSettings settings, string defaultFolder)
    {
        string folder = Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(settings.OutputFolder) ? defaultFolder : settings.OutputFolder.Trim());
        string baseName = ExpandFileName(settings.FileName, snapshot.ComputerName);
        Directory.CreateDirectory(folder);
        string txtPath = Path.Combine(folder, baseName + ".txt");
        string jsonPath = Path.Combine(folder, baseName + ".json");

        List<string>? previous = settings.TrackChanges ? ReadPreviousSettings(txtPath, jsonPath) : null;
        List<string> current = Flatten(RenderSettings(snapshot));

        var written = new List<string>();
        if (settings.Format is NetInfoFormat.Text or NetInfoFormat.Both)
        {
            ConfigStore.WriteAtomic(txtPath, Encoding.UTF8.GetBytes(RenderText(snapshot)));
            written.Add(txtPath);
        }
        if (settings.Format is NetInfoFormat.Json or NetInfoFormat.Both)
        {
            ConfigStore.WriteAtomic(jsonPath, JsonSerializer.SerializeToUtf8Bytes(snapshot, Json));
            written.Add(jsonPath);
        }

        var changes = new List<string>();
        string? changeLog = null;
        if (previous is not null)
        {
            changes.AddRange(previous.Except(current).Select(l => "- " + l));
            changes.AddRange(current.Except(previous).Select(l => "+ " + l));
            if (changes.Count > 0)
            {
                changeLog = Path.Combine(folder, baseName + "_changes.log");
                var sb = new StringBuilder();
                sb.AppendLine($"{snapshot.CollectedAt}  {changes.Count} change(s) on {snapshot.ComputerName}  (- before, + now)");
                foreach (var c in changes) sb.AppendLine("    " + c);
                sb.AppendLine();
                File.AppendAllText(changeLog, sb.ToString());

                if (settings.KeepHistory)
                {
                    string history = Path.Combine(folder, "history");
                    Directory.CreateDirectory(history);
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    foreach (var file in written)
                        File.Copy(file, Path.Combine(history, $"{baseName}_{stamp}{Path.GetExtension(file)}"), overwrite: true);
                }
            }
        }
        return new NetInfoSaveResult(written, previous is null, changes, changeLog);
    }

    public static string ExpandFileName(string? pattern, string computerName)
    {
        string name = string.IsNullOrWhiteSpace(pattern) ? "{ComputerName}" : pattern.Trim();
        name = name.Replace("{ComputerName}", computerName, StringComparison.OrdinalIgnoreCase)
                   .Replace("{Date}", DateTime.Now.ToString("yyyyMMdd"), StringComparison.OrdinalIgnoreCase)
                   .Replace("{Time}", DateTime.Now.ToString("HHmmss"), StringComparison.OrdinalIgnoreCase);
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    public static string RenderText(NetworkSnapshot s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("VailITQuickDeploy - network settings");
        sb.AppendLine($"Computer     : {s.ComputerName}");
        sb.AppendLine($"OS           : {s.OsVersion}");
        sb.AppendLine($"Collected    : {s.CollectedAt}");
        sb.AppendLine($"Collected by : {s.CollectedBy}");
        sb.AppendLine();
        sb.AppendLine(SettingsMarker);
        sb.Append(RenderSettings(s));
        if (!string.IsNullOrEmpty(s.IpconfigAll))
        {
            sb.AppendLine(IpconfigMarker);
            sb.AppendLine(s.IpconfigAll);
            sb.AppendLine();
        }
        sb.AppendLine(EndMarker);
        return sb.ToString();
    }

    /// <summary>The comparable part: one "Group:" line per adapter, then indented "Key : value" lines.</summary>
    public static string RenderSettings(NetworkSnapshot s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Computer: {s.ComputerName}");
        Line(sb, "Host name", s.HostName);
        Line(sb, "DNS domain", s.DomainName);
        sb.AppendLine();
        foreach (var a in s.Adapters)
        {
            sb.AppendLine($"Adapter: {a.Name}");
            Line(sb, "Description", a.Description);
            Line(sb, "Type", a.Type);
            Line(sb, "Status", a.Status);
            Line(sb, "Speed", a.SpeedMbps > 0 ? $"{a.SpeedMbps} Mbps" : "");
            Line(sb, "MAC address", a.MacAddress);
            Line(sb, "DHCP enabled", a.DhcpEnabled switch { true => "Yes", false => "No", null => "" });
            foreach (var x in a.IPv4Addresses) Line(sb, "IPv4 address", x);
            foreach (var x in a.IPv6Addresses) Line(sb, "IPv6 address", x);
            foreach (var x in a.Gateways) Line(sb, "Default gateway", x);
            foreach (var x in a.DnsServers) Line(sb, "DNS server", x);
            foreach (var x in a.DhcpServers) Line(sb, "DHCP server", x);
            foreach (var x in a.WinsServers) Line(sb, "WINS server", x);
            Line(sb, "DNS suffix", a.DnsSuffix);
            Line(sb, "Register in DNS", a.DynamicDnsRegistration ? "Yes" : "No");
            Line(sb, "MTU", a.Mtu?.ToString() ?? "");
            Line(sb, "Adapter ID", a.Id);
            sb.AppendLine();
        }
        return sb.ToString();

        static void Line(StringBuilder sb, string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) sb.AppendLine($"  {key,-16}: {value}");
        }
    }

    /// <summary>Turns the settings text into self-describing lines such as "[Adapter: Ethernet] IPv4 address : 10.0.0.5/24".</summary>
    public static List<string> Flatten(string settingsText)
    {
        var lines = new List<string>();
        string group = "";
        foreach (var raw in settingsText.ReplaceLineEndings("\n").Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            if (!raw.StartsWith(' ')) { group = raw.Trim(); continue; }
            int colon = raw.IndexOf(':');
            if (colon < 0) continue;
            string key = raw[..colon].Trim(), value = raw[(colon + 1)..].Trim();
            if (NotCompared.Contains(key)) continue;
            lines.Add($"[{group}] {key} : {value}");
        }
        return lines;
    }

    private static List<string>? ReadPreviousSettings(string txtPath, string jsonPath)
    {
        try
        {
            if (File.Exists(txtPath))
            {
                string text = File.ReadAllText(txtPath);
                int start = text.IndexOf(SettingsMarker, StringComparison.Ordinal);
                if (start >= 0)
                {
                    start += SettingsMarker.Length;
                    int end = text.IndexOf("\n-----", start, StringComparison.Ordinal);
                    return Flatten(end < 0 ? text[start..] : text[start..end]);
                }
            }
            if (File.Exists(jsonPath))
            {
                var old = JsonSerializer.Deserialize<NetworkSnapshot>(File.ReadAllText(jsonPath));
                if (old is not null) return Flatten(RenderSettings(old));
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"The previous network settings file could not be read for comparison: {ex.Message}");
        }
        return null;
    }
}
