namespace VailITOrganizeIT.Core;

/// <summary>One file found by a scan.</summary>
public sealed record FileItem(string FullPath, long Size, DateTime Created, DateTime Modified, FileAttributes Attributes)
{
    public string Name => Path.GetFileName(FullPath);
    public string Directory => Path.GetDirectoryName(FullPath)!;

    /// <summary>OneDrive and other cloud "online-only" files: reading them would download them.</summary>
    public bool IsCloudOnly =>
        (Attributes & FileAttributes.Offline) != 0 ||
        ((int)Attributes & (FolderScanner.RecallOnOpen | FolderScanner.RecallOnDataAccess)) != 0;

    public static FileItem From(FileInfo info) =>
        new(info.FullName, info.Length, info.CreationTime, info.LastWriteTime, info.Attributes);
}

/// <summary>A file the scan saw but will not touch, and why.</summary>
public sealed record SkippedFile(string FullPath, string Reason);

public sealed class ScanOptions
{
    /// <summary>Also look inside subfolders. Off by default: only the files directly in the folder.</summary>
    public bool IncludeSubfolders { get; init; }

    /// <summary>Folder names (not paths) never looked into, e.g. the category folders themselves.</summary>
    public IReadOnlyCollection<string> ExcludedFolderNames { get; init; } = [];
}

public sealed class ScanResult
{
    public required string Root { get; init; }
    public List<FileItem> Files { get; } = [];
    public List<SkippedFile> Skipped { get; } = [];
    public List<string> EmptyFolders { get; } = [];
    /// <summary>Unfinished downloads (also listed in <see cref="Skipped"/>), for the suggestions.</summary>
    public List<FileItem> PartialDownloads { get; } = [];
    public long TotalBytes => Files.Sum(f => f.Size);
}

/// <summary>
/// Lists the files of a folder that are safe to organize. Never changes anything.
/// </summary>
public static class FolderScanner
{
    // Windows cloud-file attributes that FileAttributes has no names for.
    internal const int RecallOnOpen = 0x40000;
    internal const int RecallOnDataAccess = 0x400000;

    /// <summary>Endings of files a browser is still downloading.</summary>
    public static readonly string[] PartialDownloadExtensions =
        [".crdownload", ".part", ".partial", ".download", ".opdownload", ".!ut", ".!qb", ".tmp"];

    private static readonly HashSet<string> IgnoredNames = new(StringComparer.OrdinalIgnoreCase)
        { "desktop.ini", "thumbs.db", ".ds_store", "folder.jpg" };

    public static bool IsPartialDownload(string fileName) =>
        PartialDownloadExtensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public static ScanResult Scan(string root, ScanOptions? options = null, CancellationToken cancel = default)
    {
        options ??= new ScanOptions();
        root = Path.GetFullPath(root);
        var reason = SafetyGuard.WhyProtected(root);
        if (reason is not null)
            throw new InvalidOperationException(reason);
        if (!System.IO.Directory.Exists(root))
            throw new DirectoryNotFoundException($"The folder {root} does not exist.");

        var result = new ScanResult { Root = root };
        var excluded = new HashSet<string>(options.ExcludedFolderNames, StringComparer.OrdinalIgnoreCase);
        ScanFolder(new DirectoryInfo(root), isRoot: true, options, excluded, result, cancel);
        return result;
    }

    private static void ScanFolder(DirectoryInfo folder, bool isRoot, ScanOptions options, HashSet<string> excluded,
        ScanResult result, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        FileSystemInfo[] entries;
        try
        {
            entries = folder.GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.Skipped.Add(new SkippedFile(folder.FullName, "Folder could not be read: " + ex.Message));
            return;
        }

        if (!isRoot && entries.Length == 0)
            result.EmptyFolders.Add(folder.FullName);

        foreach (var entry in entries)
        {
            if (entry is DirectoryInfo sub)
            {
                if (options.IncludeSubfolders && !IsSpecial(sub) && !(isRoot && excluded.Contains(sub.Name)))
                    ScanFolder(sub, isRoot: false, options, excluded, result, cancel);
                else if (!IsSpecial(sub) && IsEmpty(sub))
                    result.EmptyFolders.Add(sub.FullName);
                continue;
            }

            var file = (FileInfo)entry;
            var skip = WhySkip(file);
            if (skip is not null)
            {
                result.Skipped.Add(new SkippedFile(file.FullName, skip));
                if (IsPartialDownload(file.Name) && (file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                    result.PartialDownloads.Add(FileItem.From(file));
            }
            else
                result.Files.Add(FileItem.From(file));
        }
    }

    /// <summary>Hidden, system and linked folders are never entered.</summary>
    private static bool IsSpecial(FileSystemInfo entry) =>
        (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0;

    private static bool IsEmpty(DirectoryInfo folder)
    {
        try { return !folder.EnumerateFileSystemInfos().Any(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    private static string? WhySkip(FileInfo file)
    {
        if (IgnoredNames.Contains(file.Name))
            return "Windows folder file";
        if ((file.Attributes & FileAttributes.System) != 0)
            return "System file";
        if ((file.Attributes & FileAttributes.Hidden) != 0)
            return "Hidden file";
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0 && ((int)file.Attributes & (RecallOnOpen | RecallOnDataAccess)) == 0)
            return "Link";
        if (IsPartialDownload(file.Name))
            return "Still downloading (or an unfinished download)";
        if (file.Name.StartsWith("~$", StringComparison.Ordinal))
            return "Office lock file (the document is open)";
        return null;
    }
}

/// <summary>Refuses folders that must never be reorganized.</summary>
public static class SafetyGuard
{
    /// <summary>Null when the folder may be organized, otherwise the reason it may not.</summary>
    public static string? WhyProtected(string folder)
    {
        var full = Trim(Path.GetFullPath(folder));
        var root = Trim(Path.GetPathRoot(full) ?? "");
        if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return $"{folder} is the root of a drive. Choose a folder such as Downloads instead.";

        foreach (var (path, name) in ProtectedTrees())
        {
            if (IsSameOrInside(full, path))
                return $"{folder} is inside {name}, which must not be reorganized.";
        }
        foreach (var (path, name) in ProtectedExact())
        {
            if (string.Equals(full, path, StringComparison.OrdinalIgnoreCase))
                return $"{folder} is {name}. Choose one of its subfolders, such as Downloads, instead.";
        }
        return null;
    }

    private static IEnumerable<(string Path, string Name)> ProtectedTrees()
    {
        (Environment.SpecialFolder Folder, string Name)[] trees =
        [
            (Environment.SpecialFolder.Windows, "the Windows folder"),
            (Environment.SpecialFolder.ProgramFiles, "Program Files"),
            (Environment.SpecialFolder.ProgramFilesX86, "Program Files (x86)"),
            (Environment.SpecialFolder.CommonApplicationData, "ProgramData"),
            (Environment.SpecialFolder.ApplicationData, "AppData"),
            (Environment.SpecialFolder.LocalApplicationData, "AppData"),
        ];
        foreach (var (folder, name) in trees)
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length > 0 && OperatingSystem.IsWindows())   // on Linux these map to ordinary folders like ~/.config
                yield return (Trim(path), name);
        }
    }

    private static IEnumerable<(string Path, string Name)> ProtectedExact()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0)
        {
            yield return (Trim(profile), "your user profile folder");
            var users = Path.GetDirectoryName(Trim(profile));
            if (users is not null)
                yield return (Trim(users), "the folder that holds every user's profile");
        }
    }

    internal static bool IsSameOrInside(string path, string parent) =>
        string.Equals(path, parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string Trim(string path) =>
        path.Length > 1 ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;
}
