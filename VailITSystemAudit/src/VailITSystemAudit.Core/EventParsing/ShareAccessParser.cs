using VailITSystemAudit.Configuration;
using VailITSystemAudit.Filtering;
using VailITSystemAudit.Model;

namespace VailITSystemAudit.EventParsing;

/// <summary>The fields of a Security event 5145 ("A network share object was checked to see whether client can be granted desired access").</summary>
public sealed record ShareAccessEvent(
    DateTime Time,
    string UserName,
    string UserDomain,
    string ObjectType,
    string IpAddress,
    string ShareName,
    string ShareLocalPath,
    string RelativeTargetName,
    long AccessMask,
    bool Success)
{
    // Order of the event's data fields, used when reading EventRecord.Properties directly (cheaper than XML).
    public const int PropUserName = 1, PropUserDomain = 2, PropObjectType = 4, PropIpAddress = 5, PropShareName = 7,
                     PropShareLocalPath = 8, PropRelativeTargetName = 9, PropAccessMask = 10, PropertyCount = 11;

    public static ShareAccessEvent FromXml(EventXml e) => new(
        e.TimeCreatedLocal, e.Get("SubjectUserName"), e.Get("SubjectDomainName"), e.Get("ObjectType"), e.Get("IpAddress"),
        e.Get("ShareName"), e.Get("ShareLocalPath"), e.Get("RelativeTargetName"), ShareAccessParser.ParseMask(e.Get("AccessMask")),
        (e.Keywords & ShareAccessParser.AuditFailureKeyword) == 0);
}

/// <summary>
/// Turns share access checks (5145) into file actions with the remote user:
///   write / append data requested → Modified      DELETE requested → Deleted (also requested to rename or move)
///   refused (audit failure)       → Denied        read-only requests → ignored
/// Process is recorded as "SMB share"; the daily detail keeps the share and the client's IP address.
/// </summary>
public sealed class ShareAccessParser(FileShareOptions options)
{
    public const int EventId = 5145;
    public const string ProcessName = "SMB share";
    public const long AuditFailureKeyword = 0x10000000000000;

    private const long FILE_WRITE_DATA = 0x2, FILE_APPEND_DATA = 0x4, DELETE = 0x10000;

    public bool TryParse(ShareAccessEvent e, out FileActivity activity)
    {
        activity = null!;
        bool isDirectory = string.Equals(e.ObjectType, "Directory", StringComparison.OrdinalIgnoreCase);
        if (isDirectory && !options.TrackDirectories) return false;

        string relative = e.RelativeTargetName.Trim().Trim('\\');
        if (relative.Length == 0) return false;   // the share itself

        string share = e.ShareName.Trim();
        string shareShort = share.Contains('\\') ? share[(share.LastIndexOf('\\') + 1)..] : share;
        foreach (var pattern in options.IgnoredShares)
            if (!string.IsNullOrWhiteSpace(pattern) && (Wildcard.IsMatch(shareShort, pattern) || Wildcard.IsMatch(share, pattern))) return false;

        string user = Clean(e.UserName);
        if (user.Length == 0) return false;
        if (options.IgnoreMachineAccounts && user.EndsWith('$')) return false;
        string account = Clean(e.UserDomain) is { Length: > 0 } d ? $"{d}\\{user}" : user;
        foreach (var pattern in options.IgnoredAccounts)
            if (!string.IsNullOrWhiteSpace(pattern) && (Wildcard.IsMatch(user, pattern) || Wildcard.IsMatch(account, pattern))) return false;

        FileAction action;
        bool writes = (e.AccessMask & (FILE_WRITE_DATA | FILE_APPEND_DATA)) != 0;
        bool deletes = (e.AccessMask & DELETE) != 0;
        if (!e.Success)
        {
            if (!options.TrackDenied) return false;
            action = FileAction.Denied;
        }
        else if (writes) action = FileAction.Modified;
        else if (deletes) action = FileAction.Deleted;
        else return false;

        string path = LocalPath(e.ShareLocalPath, relative);
        if (path.Length == 0) return false;

        string source = Clean(e.IpAddress);
        string detail = source.Length > 0 ? $"{share} from {source}" : share;
        activity = new FileActivity(e.Time, action, path, ProcessName, detail, 0, account);
        return true;
    }

    /// <summary>"\??\D:\Shares\Finance" + "Budget\a.xlsx" → "D:\Shares\Finance\Budget\a.xlsx".</summary>
    public static string LocalPath(string shareLocalPath, string relative)
    {
        string root = shareLocalPath.Trim();
        if (root.StartsWith(@"\??\", StringComparison.Ordinal)) root = root[4..];
        if (root.Length < 2 || root[1] != ':') return "";   // not a local drive (e.g. a DFS link)
        return root.TrimEnd('\\') + "\\" + relative.Trim('\\');
    }

    public static long ParseMask(string text)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 0;
        return long.TryParse(text, out var v) ? v : 0;
    }

    private static string Clean(string v) => v is "-" ? "" : v.Trim();
}
