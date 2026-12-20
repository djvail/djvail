using System.Text.RegularExpressions;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.EventParsing;

/// <summary>
/// Turns event-log entries about updates into <see cref="UpdateRecord"/>s:
///   System  / Microsoft-Windows-WindowsUpdateClient 19 installed, 20 failed
///   System  / Microsoft-Windows-UserPnp 20001, 20003 driver installed / updated
///   Setup   / Microsoft-Windows-Servicing 2 Windows package (KB) installed or removed outside Windows Update
///   Application / MsiInstaller 1033 installed, 1034 removed, 11708 install failed
/// </summary>
public static partial class UpdateEventParser
{
    public const string WindowsUpdateProvider = "Microsoft-Windows-WindowsUpdateClient";
    public const string PnpProvider = "Microsoft-Windows-UserPnp";
    public const string ServicingProvider = "Microsoft-Windows-Servicing";
    public const string MsiProvider = "MsiInstaller";

    /// <param name="message">The event's rendered message (used for drivers, whose data is not named consistently).</param>
    public static bool TryParse(EventXml e, string? message, out UpdateRecord record)
    {
        record = null!;
        string category, status, title, details = "";

        switch (e.Provider)
        {
            case WindowsUpdateProvider when e.EventId is 19 or 20:
                category = UpdateCategories.WindowsUpdate;
                status = e.EventId == 19 ? "Installed" : "Failed";
                title = e.Get("updateTitle");
                if (e.EventId == 20) details = $"Error {e.Get("errorCode")}";
                break;

            case PnpProvider when e.EventId is 20001 or 20003:
                category = UpdateCategories.Driver;
                title = FirstNonEmpty(e.Get("DriverDescription"), e.Get("DriverName"), e.Get("DeviceInstanceID"), e.Get("DeviceInstanceId"));
                var m = StatusRegex().Match(message ?? "");
                string code = m.Success ? m.Groups[1].Value : FirstNonEmpty(e.Get("InstallStatus"), e.Get("Status"));
                status = code is "" or "0x0" or "0" ? "Installed" : "Failed";
                details = message?.Trim() ?? "";
                if (title.Length == 0) title = Shorten(details, 200);
                break;

            case ServicingProvider when e.EventId == 2:
            {
                // Windows Update installs are already recorded via event 19; keep manual installs (wusa, DISM).
                string client = e.Get("Client");
                if (client.Contains("WindowsUpdate", StringComparison.OrdinalIgnoreCase) ||
                    client.Contains("UpdateAgent", StringComparison.OrdinalIgnoreCase)) return false;
                string state = e.Get("IntendedPackageState");
                if (state is not ("Installed" or "Absent")) return false;
                category = UpdateCategories.WindowsPackage;
                bool ok = e.Get("ErrorCode") is "" or "0x0";
                status = !ok ? "Failed" : state == "Installed" ? "Installed" : "Removed";
                title = e.Get("PackageIdentifier");
                details = $"Client: {client}; error {e.Get("ErrorCode")}";
                break;
            }

            case MsiProvider when e.EventId is 1033 or 1034:
            {
                category = UpdateCategories.Software;
                string product = At(e, 0), version = At(e, 1), resultCode = At(e, 3), maker = At(e, 4);
                bool ok = resultCode is "" or "0";
                status = !ok ? "Failed" : e.EventId == 1033 ? "Installed" : "Removed";
                title = version.Length > 0 ? $"{product} {version}" : product;
                details = (maker.Length > 0 ? $"Publisher: {maker}; " : "") + $"result {resultCode}";
                break;
            }

            case MsiProvider when e.EventId == 11708:
                category = UpdateCategories.Software;
                status = "Failed";
                title = At(e, 0).Replace("Product: ", "").Replace(" -- Installation failed.", "").Trim();
                break;

            default:
                return false;
        }

        if (title.Length == 0) title = $"{e.Provider} event {e.EventId}";
        record = new UpdateRecord(e.TimeCreatedLocal, category, status, title, e.Provider, e.EventId, details);
        return true;
    }

    private static string At(EventXml e, int i) => i < e.UnnamedData.Count ? e.UnnamedData[i] : "";

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static string Shorten(string s, int max)
    {
        s = s.ReplaceLineEndings(" ");
        return s.Length <= max ? s : s[..max] + "...";
    }

    [GeneratedRegex(@"status:\s*(0x[0-9A-Fa-f]+)", RegexOptions.IgnoreCase)]
    private static partial Regex StatusRegex();
}
