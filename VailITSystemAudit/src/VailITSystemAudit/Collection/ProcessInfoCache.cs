using System.Collections.Concurrent;
using System.Security.Principal;

namespace VailITSystemAudit.Collection;

public sealed record ProcessInfo(int Id, string Name, string Path, string User);

/// <summary>
/// Process ID → name, path and user account. Filled from ETW process-start events (looked up while the
/// process is still alive, so short-lived processes are named correctly) and on demand for anything else.
/// Entries for ended processes are kept briefly because their last file events can arrive after the exit.
/// </summary>
public sealed class ProcessInfoCache
{
    private static readonly TimeSpan KeepAfterExit = TimeSpan.FromMinutes(2);
    private const int MaxEntries = 10000;

    private readonly ConcurrentDictionary<int, ProcessInfo> _byPid = new();
    private readonly ConcurrentDictionary<int, DateTime> _exited = new();
    private readonly ConcurrentDictionary<string, string> _sidToName = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastCleanup = DateTime.UtcNow;

    public int Count => _byPid.Count;

    public void OnStart(int pid, string imageFileName)
    {
        _exited.TryRemove(pid, out _);
        _byPid[pid] = Resolve(pid, imageFileName);
    }

    public void OnStop(int pid) => _exited[pid] = DateTime.UtcNow;

    public ProcessInfo Get(int pid)
    {
        if (_byPid.TryGetValue(pid, out var info)) return info;
        info = Resolve(pid, null);
        if (_byPid.Count < MaxEntries) _byPid[pid] = info;
        return info;
    }

    /// <summary>Forgets processes that ended a while ago. Call periodically.</summary>
    public void Cleanup()
    {
        var now = DateTime.UtcNow;
        if (now - _lastCleanup < TimeSpan.FromSeconds(30)) return;
        _lastCleanup = now;
        foreach (var (pid, when) in _exited)
            if (now - when > KeepAfterExit && _exited.TryRemove(pid, out _)) _byPid.TryRemove(pid, out _);
        if (_byPid.Count >= MaxEntries) _byPid.Clear();
        if (_sidToName.Count > 5000) _sidToName.Clear();
    }

    private ProcessInfo Resolve(int pid, string? imageFileName)
    {
        switch (pid)
        {
            case 0: return new(0, "Idle", "", @"NT AUTHORITY\SYSTEM");
            case 4: return new(4, "System", "", @"NT AUTHORITY\SYSTEM");
        }

        string path = "", user = "";
        nint h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != 0)
        {
            try
            {
                path = ImagePath(h);
                user = TokenUser(h);
            }
            finally { NativeMethods.CloseHandle(h); }
        }

        string name = !string.IsNullOrEmpty(path) ? System.IO.Path.GetFileName(path)
                    : !string.IsNullOrEmpty(imageFileName) ? System.IO.Path.GetFileName(imageFileName)
                    : $"PID {pid}";
        return new ProcessInfo(pid, name, path, user.Length > 0 ? user : "(unknown)");
    }

    private static unsafe string ImagePath(nint process)
    {
        char* buffer = stackalloc char[1024];
        int size = 1024;
        return NativeMethods.QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, size) : "";
    }

    private unsafe string TokenUser(nint process)
    {
        if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token)) return "";
        try
        {
            byte* buffer = stackalloc byte[256];
            if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenUser, buffer, 256, out _)) return "";
            // TOKEN_USER starts with SID_AND_ATTRIBUTES, whose first field is the SID pointer.
            nint sidPtr = *(nint*)buffer;
            var sid = new SecurityIdentifier(sidPtr);
            return AccountName(sid);
        }
        catch (Exception) { return ""; }
        finally { NativeMethods.CloseHandle(token); }
    }

    private string AccountName(SecurityIdentifier sid)
    {
        string key = sid.Value;
        if (_sidToName.TryGetValue(key, out var name)) return name;
        try { name = sid.Translate(typeof(NTAccount)).Value; }
        catch (Exception) { name = key; }   // deleted / unresolvable account: keep the SID
        _sidToName[key] = name;
        return name;
    }
}
