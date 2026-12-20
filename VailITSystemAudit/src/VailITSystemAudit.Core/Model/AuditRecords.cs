namespace VailITSystemAudit.Model;

/// <summary>Denied = a request to open a file through a network share was refused (event 5145 failure).</summary>
public enum FileAction { Created, Modified, Deleted, Renamed, Denied }

/// <summary>
/// One file action, or (Count &gt; 1) a summary of repeated identical actions between Time and LastTime.
/// Times are local time.
/// </summary>
public sealed record FileActivity(
    DateTime Time,
    FileAction Action,
    string Path,
    string Process,
    string ProcessPath,
    int ProcessId,
    string User)
{
    public DateTime LastTime { get; init; } = Time;
    public int Count { get; init; } = 1;
}

/// <summary>A logon-related event from the Security log.</summary>
public sealed record LogonRecord(
    DateTime Time,
    int EventId,
    string Action,
    string User,
    int LogonType,
    string LogonTypeName,
    string SourceAddress,
    string Workstation,
    string Process,
    string Status);

/// <summary>A Windows Update, driver or software install/remove event.</summary>
public sealed record UpdateRecord(
    DateTime Time,
    string Category,
    string Status,
    string Title,
    string Source,
    int EventId,
    string Details);

public static class LogonActions
{
    public const string Logon = "Logon";
    public const string Logoff = "Logoff";
    public const string Failed = "FailedLogon";
    public const string Lock = "Lock";
    public const string Unlock = "Unlock";
    public const string Reconnect = "RdpReconnect";
    public const string Disconnect = "RdpDisconnect";
    public const string LogCleared = "SecurityLogCleared";

    public static readonly string[] All = [Logon, Logoff, Failed, Lock, Unlock, Reconnect, Disconnect, LogCleared];
}

public static class UpdateCategories
{
    public const string WindowsUpdate = "Windows Update";
    public const string WindowsPackage = "Windows Package";
    public const string Driver = "Driver";
    public const string Software = "Software";
}
