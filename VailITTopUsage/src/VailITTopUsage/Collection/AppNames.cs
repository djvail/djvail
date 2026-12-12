using System.Diagnostics;
using static VailITTopUsage.Native.NativeMethods;

namespace VailITTopUsage.Collection;

/// <summary>
/// Friendly app names ("Google Chrome" instead of "chrome"), read from the program file's description.
/// Looked up once per program and remembered, so the cost is paid only the first time an app is seen.
/// Some system processes can't be opened by a standard user; they keep their file name.
/// </summary>
internal sealed unsafe class AppNames
{
    private readonly Dictionary<string, (string Name, string? Path)> _cache = new(StringComparer.Ordinal);

    // Descriptions that are not useful as a name.
    private static readonly HashSet<string> Unhelpful = new(StringComparer.OrdinalIgnoreCase)
        { "", "Application", "Windows Application", "Main executable" };

    public string Get(string key, string fileName, int pid, bool friendly)
    {
        if (!friendly) return fileName;
        if (_cache.TryGetValue(key, out var hit)) return hit.Name;

        string name = fileName;
        string? path = PathOf(pid);
        if (path is not null)
        {
            try
            {
                string? desc = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                if (desc is not null && !Unhelpful.Contains(desc) && desc.Length <= 60) name = desc;
            }
            catch (Exception) { /* no version information */ }
        }
        _cache[key] = (name, path);
        return name;
    }

    /// <summary>The full path of the program, if known (used by "Open file location").</summary>
    public string? PathFor(string key) => _cache.TryGetValue(key, out var hit) ? hit.Path : null;

    public void Clear() => _cache.Clear();

    private static string? PathOf(int pid)
    {
        nint h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == 0) return null;
        try
        {
            char* buffer = stackalloc char[1024];
            int size = 1024;
            return QueryFullProcessImageName(h, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }
}
