using System.Collections.Concurrent;
using VailITSystemAudit.Configuration;

namespace VailITSystemAudit.Filtering;

/// <summary>
/// Decides which file paths and processes are ignored. Immutable: when settings change a new
/// instance is built (see <see cref="ExclusionProvider"/>). Results for paths are cached because the
/// same files are written over and over.
/// </summary>
public sealed class ExclusionMatcher
{
    private const int MaxCacheEntries = 8192;

    private readonly string[] _includedRoots;
    private readonly string[] _excludedFolders;
    private readonly string[] _excludedPatterns;
    private readonly HashSet<string> _excludedExtensions;
    private readonly string[] _excludedProcessNames;
    private readonly string[] _excludedProcessPatterns;
    private readonly ConcurrentDictionary<string, bool> _pathCache = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="options">The user's settings.</param>
    /// <param name="alwaysExcludedFolders">This program's own folders (install, data, reports) - never audited.</param>
    public ExclusionMatcher(FileMonitoringOptions options, IEnumerable<string> alwaysExcludedFolders)
    {
        _includedRoots = options.IncludedPaths.Select(NormalizeFolder).Where(f => f.Length > 0).ToArray();
        _excludedFolders = options.ExcludedFolders.Concat(alwaysExcludedFolders)
            .Select(NormalizeFolder).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _excludedPatterns = options.ExcludedPathPatterns
            .Select(p => AuditOptions.Expand(p).Replace('/', '\\')).Where(p => p.Length > 0).ToArray();
        _excludedExtensions = new HashSet<string>(
            options.ExcludedExtensions.Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().StartsWith('.') ? e.Trim() : "." + e.Trim()),
            StringComparer.OrdinalIgnoreCase);
        _excludedProcessNames = options.ExcludedProcesses.Where(p => !string.IsNullOrWhiteSpace(p) && !Wildcard.HasWildcards(p))
            .Select(p => p.Trim()).ToArray();
        _excludedProcessPatterns = options.ExcludedProcesses.Where(p => !string.IsNullOrWhiteSpace(p) && Wildcard.HasWildcards(p))
            .Select(p => p.Trim()).ToArray();
    }

    /// <summary>True when the path should NOT be recorded.</summary>
    public bool IsExcludedPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return true;
        if (_pathCache.TryGetValue(path, out bool cached)) return cached;

        bool result = Evaluate(path);
        if (_pathCache.Count >= MaxCacheEntries) _pathCache.Clear();
        _pathCache[path] = result;
        return result;
    }

    public bool IsExcludedProcess(string processName)
    {
        if (string.IsNullOrEmpty(processName)) return false;
        foreach (var n in _excludedProcessNames)
            if (string.Equals(n, processName, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var p in _excludedProcessPatterns)
            if (Wildcard.IsMatch(processName, p)) return true;
        return false;
    }

    private bool Evaluate(string path)
    {
        // Only local drive paths ("C:\..."): skips network redirector, shadow copy and raw device paths.
        if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || !char.IsAsciiLetter(path[0])) return true;

        if (_includedRoots.Length > 0 && !_includedRoots.Any(r => IsUnder(path, r))) return true;

        foreach (var folder in _excludedFolders)
            if (IsUnder(path, folder)) return true;

        if (_excludedExtensions.Count > 0)
        {
            var ext = GetExtension(path);
            if (ext.Length > 0 && _excludedExtensions.Contains(ext)) return true;
        }

        foreach (var pattern in _excludedPatterns)
            if (Wildcard.IsMatch(path, pattern)) return true;

        return false;
    }

    /// <summary>folder always ends in '\'. The folder itself counts as "under" it.</summary>
    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ||
        (path.Length == folder.Length - 1 && folder.StartsWith(path, StringComparison.OrdinalIgnoreCase));

    internal static string GetExtension(string path)
    {
        int dot = path.LastIndexOf('.');
        int slash = path.LastIndexOf('\\');
        return dot > slash && dot < path.Length - 1 ? path[dot..] : "";
    }

    internal static string NormalizeFolder(string folder)
    {
        var f = AuditOptions.Expand(folder).Replace('/', '\\');
        if (f.Length == 0) return "";
        return f.EndsWith('\\') ? f : f + "\\";
    }
}

/// <summary>Holds the current <see cref="ExclusionMatcher"/> and swaps it when settings change.</summary>
public sealed class ExclusionProvider
{
    private readonly IReadOnlyList<string> _alwaysExcluded;
    private volatile ExclusionMatcher _current;

    public ExclusionProvider(FileMonitoringOptions options, IReadOnlyList<string> alwaysExcludedFolders)
    {
        _alwaysExcluded = alwaysExcludedFolders;
        _current = new ExclusionMatcher(options, alwaysExcludedFolders);
    }

    public ExclusionMatcher Current => _current;

    public void Update(FileMonitoringOptions options) => _current = new ExclusionMatcher(options, _alwaysExcluded);
}
