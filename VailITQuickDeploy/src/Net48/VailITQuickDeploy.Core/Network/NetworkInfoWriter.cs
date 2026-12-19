using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Network
{
    public sealed class NetInfoSaveResult
    {
        public NetInfoSaveResult(IReadOnlyList<string> files, bool firstCollection, IReadOnlyList<string> changes, string changeLogFile)
        {
            Files = files; FirstCollection = firstCollection; Changes = changes; ChangeLogFile = changeLogFile;
        }

        public IReadOnlyList<string> Files { get; }
        public bool FirstCollection { get; }
        public IReadOnlyList<string> Changes { get; }
        public string ChangeLogFile { get; }
    }

    /// <summary>
    /// Saves a network snapshot as text and/or JSON (default name: the computer name), to a local folder
    /// or a network share, and records what changed since the previous collection.
    /// The files are identical to the ones the .NET 10 edition writes.
    /// </summary>
    public static class NetworkInfoWriter
    {
        private const string SettingsMarker = "----- Settings -----";
        private const string IpconfigMarker = "----- ipconfig /all -----";
        private const string EndMarker = "----- End -----";
        private static readonly HashSet<string> NotCompared = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Speed" };

        public static NetInfoSaveResult Save(NetworkSnapshot snapshot, NetworkInfoSettings settings, string defaultFolder)
        {
            string folder = Environment.ExpandEnvironmentVariables(string.IsNullOrWhiteSpace(settings.OutputFolder) ? defaultFolder : settings.OutputFolder.Trim());
            string baseName = ExpandFileName(settings.FileName, snapshot.ComputerName);
            Directory.CreateDirectory(folder);
            string txtPath = Path.Combine(folder, baseName + ".txt");
            string jsonPath = Path.Combine(folder, baseName + ".json");

            List<string> previous = settings.TrackChanges ? ReadPreviousSettings(txtPath, jsonPath) : null;
            List<string> current = Flatten(RenderSettings(snapshot));

            var written = new List<string>();
            if (settings.Format == NetInfoFormat.Text || settings.Format == NetInfoFormat.Both)
            {
                ConfigStore.WriteAtomic(txtPath, Encoding.UTF8.GetBytes(RenderText(snapshot)));
                written.Add(txtPath);
            }
            if (settings.Format == NetInfoFormat.Json || settings.Format == NetInfoFormat.Both)
            {
                ConfigStore.WriteAtomic(jsonPath, Encoding.UTF8.GetBytes(Json.Serialize(snapshot)));
                written.Add(jsonPath);
            }

            var changes = new List<string>();
            string changeLog = null;
            if (previous != null)
            {
                changes.AddRange(previous.Except(current).Select(l => "- " + l));
                changes.AddRange(current.Except(previous).Select(l => "+ " + l));
                if (changes.Count > 0)
                {
                    changeLog = Path.Combine(folder, baseName + "_changes.log");
                    var sb = new StringBuilder();
                    sb.AppendLine(snapshot.CollectedAt + "  " + changes.Count + " change(s) on " + snapshot.ComputerName + "  (- before, + now)");
                    foreach (var c in changes) sb.AppendLine("    " + c);
                    sb.AppendLine();
                    File.AppendAllText(changeLog, sb.ToString());

                    if (settings.KeepHistory)
                    {
                        string history = Path.Combine(folder, "history");
                        Directory.CreateDirectory(history);
                        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                        foreach (var file in written)
                            File.Copy(file, Path.Combine(history, baseName + "_" + stamp + Path.GetExtension(file)), true);
                    }
                }
            }
            return new NetInfoSaveResult(written, previous == null, changes, changeLog);
        }

        public static string ExpandFileName(string pattern, string computerName)
        {
            string name = string.IsNullOrWhiteSpace(pattern) ? "{ComputerName}" : pattern.Trim();
            // .NET Framework's string.Replace has no StringComparison overload: use a case-insensitive helper.
            name = ReplaceIgnoreCase(name, "{ComputerName}", computerName);
            name = ReplaceIgnoreCase(name, "{Date}", DateTime.Now.ToString("yyyyMMdd"));
            name = ReplaceIgnoreCase(name, "{Time}", DateTime.Now.ToString("HHmmss"));
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        private static string ReplaceIgnoreCase(string text, string token, string value)
        {
            int i;
            while ((i = text.IndexOf(token, StringComparison.OrdinalIgnoreCase)) >= 0)
                text = text.Substring(0, i) + value + text.Substring(i + token.Length);
            return text;
        }

        public static string RenderText(NetworkSnapshot s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("VailITQuickDeploy - network settings");
            sb.AppendLine("Computer     : " + s.ComputerName);
            sb.AppendLine("OS           : " + s.OsVersion);
            sb.AppendLine("Collected    : " + s.CollectedAt);
            sb.AppendLine("Collected by : " + s.CollectedBy);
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
            sb.AppendLine("Computer: " + s.ComputerName);
            Line(sb, "Host name", s.HostName);
            Line(sb, "DNS domain", s.DomainName);
            sb.AppendLine();
            foreach (var a in s.Adapters)
            {
                sb.AppendLine("Adapter: " + a.Name);
                Line(sb, "Description", a.Description);
                Line(sb, "Type", a.Type);
                Line(sb, "Status", a.Status);
                Line(sb, "Speed", a.SpeedMbps > 0 ? a.SpeedMbps + " Mbps" : "");
                Line(sb, "MAC address", a.MacAddress);
                Line(sb, "DHCP enabled", a.DhcpEnabled == null ? "" : a.DhcpEnabled.Value ? "Yes" : "No");
                foreach (var x in a.IPv4Addresses) Line(sb, "IPv4 address", x);
                foreach (var x in a.IPv6Addresses) Line(sb, "IPv6 address", x);
                foreach (var x in a.Gateways) Line(sb, "Default gateway", x);
                foreach (var x in a.DnsServers) Line(sb, "DNS server", x);
                foreach (var x in a.DhcpServers) Line(sb, "DHCP server", x);
                foreach (var x in a.WinsServers) Line(sb, "WINS server", x);
                Line(sb, "DNS suffix", a.DnsSuffix);
                Line(sb, "Register in DNS", a.DynamicDnsRegistration ? "Yes" : "No");
                Line(sb, "MTU", a.Mtu.HasValue ? a.Mtu.Value.ToString() : "");
                Line(sb, "Adapter ID", a.Id);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static void Line(StringBuilder sb, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) sb.AppendLine("  " + key.PadRight(16) + ": " + value);
        }

        /// <summary>Turns the settings text into self-describing lines such as "[Adapter: Ethernet] IPv4 address : 10.0.0.5/24".</summary>
        public static List<string> Flatten(string settingsText)
        {
            var lines = new List<string>();
            string group = "";
            foreach (var raw in settingsText.Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Trim().Length == 0) continue;
                if (!raw.StartsWith(" ", StringComparison.Ordinal)) { group = raw.Trim(); continue; }
                int colon = raw.IndexOf(':');
                if (colon < 0) continue;
                string key = raw.Substring(0, colon).Trim(), value = raw.Substring(colon + 1).Trim();
                if (NotCompared.Contains(key)) continue;
                lines.Add("[" + group + "] " + key + " : " + value);
            }
            return lines;
        }

        private static List<string> ReadPreviousSettings(string txtPath, string jsonPath)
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
                        return Flatten(end < 0 ? text.Substring(start) : text.Substring(start, end - start));
                    }
                }
                if (File.Exists(jsonPath))
                {
                    var old = Json.Deserialize<NetworkSnapshot>(File.ReadAllText(jsonPath));
                    if (old != null) return Flatten(RenderSettings(old));
                }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is UnauthorizedAccessException)) throw;
                Log.Warn("The previous network settings file could not be read for comparison: " + ex.Message);
            }
            return null;
        }
    }
}
