namespace VailITOrganizeIT.Core;

/// <summary>A file type group, such as "Images", and the extensions that belong to it.</summary>
public sealed class Category
{
    public required string Name { get; set; }

    /// <summary>Extensions with the leading dot, lower case: ".jpg", ".tar.gz".</summary>
    public List<string> Extensions { get; set; } = [];

    public Category Clone() => new() { Name = Name, Extensions = [.. Extensions] };
}

/// <summary>
/// Decides which category a file belongs to, by its extension. Longer extensions win, so
/// "backup.tar.gz" is matched by ".tar.gz" before ".gz".
/// </summary>
public sealed class CategoryCatalog
{
    public const string OtherName = "Other";

    private readonly Dictionary<string, string> _byExtension = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _longestExtension;

    public IReadOnlyList<Category> Categories { get; }

    public CategoryCatalog(IEnumerable<Category> categories)
    {
        Categories = [.. categories.Select(c => c.Clone())];
        foreach (var category in Categories)
        {
            foreach (var raw in category.Extensions)
            {
                var ext = Normalize(raw);
                if (ext.Length > 1)
                    _byExtension.TryAdd(ext, category.Name);   // the first category listing an extension wins
            }
        }
        _longestExtension = _byExtension.Keys.Select(k => k.Count(ch => ch == '.')).DefaultIfEmpty(1).Max();
    }

    public static CategoryCatalog Default { get; } = new(DefaultCategories());

    /// <summary>The category name for a file name; "Other" when no category lists its extension.</summary>
    public string Classify(string fileName)
    {
        var name = Path.GetFileName(fileName);
        // Try ".tar.gz" (2 dots) before ".gz" (1 dot).
        for (var dots = _longestExtension; dots >= 1; dots--)
        {
            var ext = LastExtensions(name, dots);
            if (ext is not null && _byExtension.TryGetValue(ext, out var category))
                return category;
        }
        return OtherName;
    }

    /// <summary>All the folder names this catalog can create, so a scan can leave them alone.</summary>
    public IEnumerable<string> FolderNames() => Categories.Select(c => c.Name).Append(OtherName);

    public static string Normalize(string extension)
    {
        var ext = extension.Trim().ToLowerInvariant();
        if (ext.StartsWith('*'))
            ext = ext[1..];
        return ext.StartsWith('.') ? ext : "." + ext;
    }

    private static string? LastExtensions(string name, int dots)
    {
        var index = name.Length;
        for (var i = 0; i < dots; i++)
        {
            index = name.LastIndexOf('.', index - 1);
            if (index <= 0)   // no dot, or a name like ".gitignore" that is all extension
                return null;
        }
        return name[index..];
    }

    public static List<Category> DefaultCategories() =>
    [
        new() { Name = "Images", Extensions = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".svg", ".ico", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".psd", ".ai", ".eps", ".jfif"] },
        new() { Name = "PDFs", Extensions = [".pdf"] },
        new() { Name = "Documents", Extensions = [".doc", ".docx", ".docm", ".dot", ".dotx", ".odt", ".rtf", ".txt", ".md", ".pages", ".wpd", ".xps", ".oxps", ".epub", ".mobi", ".log"] },
        new() { Name = "Spreadsheets", Extensions = [".xls", ".xlsx", ".xlsm", ".xlsb", ".xltx", ".ods", ".csv", ".tsv", ".numbers"] },
        new() { Name = "Presentations", Extensions = [".ppt", ".pptx", ".pptm", ".potx", ".pps", ".ppsx", ".odp", ".key"] },
        new() { Name = "Archives", Extensions = [".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".tar.gz", ".bz2", ".tar.bz2", ".xz", ".tar.xz", ".zst", ".cab", ".lz", ".lzma"] },
        new() { Name = "Installers", Extensions = [".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".msp", ".apk", ".dmg", ".pkg", ".deb", ".rpm"] },
        new() { Name = "Disk Images", Extensions = [".iso", ".img", ".vhd", ".vhdx", ".vmdk", ".wim", ".esd"] },
        new() { Name = "Audio", Extensions = [".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif", ".mid", ".midi"] },
        new() { Name = "Video", Extensions = [".mp4", ".mkv", ".mov", ".avi", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".flv", ".3gp", ".ts", ".mts", ".m2ts"] },
        new() { Name = "Code", Extensions = [".cs", ".csproj", ".sln", ".slnx", ".vb", ".fs", ".js", ".mjs", ".tsx", ".jsx", ".json", ".xml", ".yml", ".yaml", ".html", ".htm", ".css", ".scss", ".sql", ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".sh", ".py", ".ipynb", ".java", ".c", ".cpp", ".h", ".hpp", ".go", ".rs", ".php", ".rb", ".ini", ".config", ".toml", ".reg"] },
        new() { Name = "Fonts", Extensions = [".ttf", ".otf", ".woff", ".woff2", ".fon", ".ttc"] },
        new() { Name = "Shortcuts", Extensions = [".lnk", ".url", ".website"] },
        new() { Name = "Email", Extensions = [".eml", ".msg", ".pst", ".ost", ".mbox", ".vcf", ".ics"] },
        new() { Name = "Torrents", Extensions = [".torrent"] },
    ];
}
