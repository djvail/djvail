using VailITSystemAudit.Configuration;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.EventParsing;

/// <summary>
/// Turns Security-log events into <see cref="LogonRecord"/>s:
///   4624 logon, 4634 logoff, 4625 failed logon, 4800/4801 lock/unlock,
///   4778/4779 remote desktop reconnect/disconnect, 1102 Security log cleared.
/// </summary>
public sealed class LogonEventParser(LogonOptions options)
{
    public static readonly int[] LogonEventIds = [4624, 4634];
    public static readonly int[] FailedEventIds = [4625];
    public static readonly int[] SessionEventIds = [4800, 4801, 4778, 4779, 1102];

    public bool TryParse(EventXml e, out LogonRecord record)
    {
        record = null!;
        string action;
        string user;
        int type = 0;
        string source = "", workstation = "", process = "", status = "";

        switch (e.EventId)
        {
            case 4624:
            case 4634:
            case 4625:
                action = e.EventId switch { 4624 => LogonActions.Logon, 4634 => LogonActions.Logoff, _ => LogonActions.Failed };
                user = Account(e.Get("TargetDomainName"), e.Get("TargetUserName"));
                _ = int.TryParse(e.Get("LogonType"), out type);
                var allowed = e.EventId == 4625 ? options.FailedLogonTypes : options.LogonTypes;
                if (allowed.Count > 0 && !allowed.Contains(type)) return false;
                source = Source(e.Get("IpAddress"));
                workstation = Clean(e.Get("WorkstationName"));
                process = FileName(e.Get("ProcessName"));
                if (e.EventId == 4625) status = FailureText(e.Get("SubStatus"), e.Get("Status"));
                break;
            case 4800:
            case 4801:
                action = e.EventId == 4800 ? LogonActions.Lock : LogonActions.Unlock;
                user = Account(e.Get("TargetDomainName"), e.Get("TargetUserName"));
                break;
            case 4778:
            case 4779:
                action = e.EventId == 4778 ? LogonActions.Reconnect : LogonActions.Disconnect;
                user = Account(e.Get("AccountDomain"), e.Get("AccountName"));
                type = 10;
                source = Source(e.Get("ClientAddress"));
                workstation = Clean(e.Get("ClientName"));
                break;
            case 1102:
                action = LogonActions.LogCleared;
                user = Account(e.Get("SubjectDomainName"), e.Get("SubjectUserName"));
                break;
            default:
                return false;
        }

        if (user.Length == 0 || (e.EventId != 1102 && IsIgnored(user))) return false;

        record = new LogonRecord(e.TimeCreatedLocal, e.EventId, action, user, type, LogonTypeName(type),
                                 source, workstation, process, status);
        return true;
    }

    public bool IsIgnored(string account)
    {
        string name = account.Contains('\\') ? account[(account.LastIndexOf('\\') + 1)..] : account;
        if (options.IgnoreMachineAccounts && name.EndsWith('$')) return true;
        foreach (var pattern in options.IgnoredAccounts)
        {
            if (string.IsNullOrWhiteSpace(pattern)) continue;
            if (Wildcard.IsMatch(name, pattern) || Wildcard.IsMatch(account, pattern)) return true;
        }
        return false;
    }

    public static string LogonTypeName(int type) => type switch
    {
        0 => "",
        2 => "Interactive",
        3 => "Network",
        4 => "Batch",
        5 => "Service",
        7 => "Unlock",
        8 => "Network (clear text)",
        9 => "New credentials",
        10 => "Remote Desktop",
        11 => "Cached interactive",
        12 => "Cached Remote Desktop",
        13 => "Cached unlock",
        _ => $"Type {type}",
    };

    public static string FailureText(string subStatus, string status)
    {
        string code = (subStatus is "" or "0x0" ? status : subStatus).ToLowerInvariant();
        string reason = code switch
        {
            "0xc000006a" => "Wrong password",
            "0xc0000064" => "No such user",
            "0xc000006d" => "Bad user name or password",
            "0xc0000234" => "Account locked out",
            "0xc0000072" => "Account disabled",
            "0xc000006f" => "Outside allowed hours",
            "0xc0000070" => "Workstation not allowed",
            "0xc0000071" => "Password expired",
            "0xc0000193" => "Account expired",
            "0xc0000224" => "Must change password",
            "0xc000015b" => "Logon type not granted",
            "0xc0000133" => "Clock out of sync",
            _ => "Failed",
        };
        return code.Length > 0 ? $"{reason} ({code})" : reason;
    }

    private static string Account(string domain, string user)
    {
        user = Clean(user);
        domain = Clean(domain);
        if (user.Length == 0) return "";
        return domain.Length > 0 ? $"{domain}\\{user}" : user;
    }

    private static string Source(string ip)
    {
        ip = Clean(ip);
        return ip is "::1" or "127.0.0.1" ? "local" : ip;
    }

    private static string Clean(string v) => v is "-" or "" ? "" : v.Trim();

    private static string FileName(string path)
    {
        path = Clean(path);
        int i = path.LastIndexOf('\\');
        return i >= 0 ? path[(i + 1)..] : path;
    }
}
