using System;
using System.Collections.Generic;
using System.Text;

namespace VailITTopDisk.Core
{
    /// <summary>
    /// A folder in the scan result. To keep memory small, only folders that matter are kept:
    /// folders at least the "map detail" size, folders holding one of the top files, and their
    /// parents. Smaller folders are folded into their parent's totals.
    /// </summary>
    public sealed class FolderNode
    {
        public string Name { get; internal set; }
        public FolderNode Parent { get; internal set; }
        /// <summary>Kept sub-folders (null when there are none). Not sorted until the scan finishes.</summary>
        public List<FolderNode> Children { get; internal set; }
        /// <summary>Bytes of matching files in this folder and everything below it.</summary>
        public long Size { get; internal set; }
        /// <summary>Number of matching files in this folder and everything below it.</summary>
        public long FileCount { get; internal set; }
        /// <summary>Bytes of matching files directly in this folder (not in sub-folders).</summary>
        public long DirectSize { get; internal set; }
        public long DirectCount { get; internal set; }
        /// <summary>For a root: the path as the user typed it ("C:\", "D:\Media"). Null otherwise.</summary>
        public string RootPath { get; internal set; }
        /// <summary>Path separator for this tree ('\\' on Windows).</summary>
        public char Separator { get; internal set; }

        internal int TopRefs;

        public bool IsRoot { get { return Parent == null; } }

        public FolderNode Root
        {
            get { var n = this; while (n.Parent != null) n = n.Parent; return n; }
        }

        public int Depth
        {
            get { int d = 0; var n = this; while (n.Parent != null) { d++; n = n.Parent; } return d; }
        }

        public string FullPath
        {
            get
            {
                if (Parent == null) return RootPath;
                var parts = new List<string>();
                var n = this;
                while (n.Parent != null) { parts.Add(n.Name); n = n.Parent; }
                var sb = new StringBuilder(n.RootPath);
                for (int i = parts.Count - 1; i >= 0; i--)
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != n.Separator) sb.Append(n.Separator);
                    sb.Append(parts[i]);
                }
                return sb.ToString();
            }
        }

        public string DisplayName { get { return Parent == null ? RootPath : Name; } }

        public override string ToString() { return FullPath; }
    }

    /// <summary>One of the largest files.</summary>
    public sealed class FileItem
    {
        public string Name { get; internal set; }
        public FolderNode Folder { get; internal set; }
        public long Size { get; internal set; }
        /// <summary>Last modified, local time (MinValue when unknown).</summary>
        public DateTime Modified { get; internal set; }
        /// <summary>Windows file attributes (FILE_ATTRIBUTE_*).</summary>
        public uint Attributes { get; internal set; }
        public string Extension { get; internal set; }
        public FileCategory Category { get; internal set; }

        public string FolderPath { get { return Folder.FullPath; } }

        public string FullPath
        {
            get
            {
                string f = Folder.FullPath;
                char sep = Folder.Root.Separator;
                return f.Length > 0 && f[f.Length - 1] == sep ? f + Name : f + sep + Name;
            }
        }

        public bool IsHidden { get { return (Attributes & FileAttr.Hidden) != 0; } }
        public bool IsSystem { get { return (Attributes & FileAttr.System) != 0; } }

        public override string ToString() { return FullPath; }
    }

    /// <summary>Totals for one file extension.</summary>
    public sealed class ExtStat
    {
        public string Extension { get; internal set; }
        public FileCategory Category { get; internal set; }
        public long Count { get; internal set; }
        public long Bytes { get; internal set; }
    }

    /// <summary>Totals for one file category.</summary>
    public sealed class CategoryStat
    {
        public FileCategory Category { get; internal set; }
        public long Count { get; internal set; }
        public long Bytes { get; internal set; }
        public string Name { get { return FileCategories.Info(Category).Name; } }
    }

    /// <summary>A folder or file that could not be read, and why.</summary>
    public sealed class SkippedItem
    {
        public string Path { get; internal set; }
        public string Reason { get; internal set; }
    }

    /// <summary>Capacity of a scanned drive, for the report header.</summary>
    public sealed class DriveSummary
    {
        public string Name { get; internal set; }
        public string Label { get; internal set; }
        public string Format { get; internal set; }
        public string DriveType { get; internal set; }
        public long TotalBytes { get; internal set; }
        public long FreeBytes { get; internal set; }
        public long UsedBytes { get { return TotalBytes - FreeBytes; } }
    }

    /// <summary>Windows FILE_ATTRIBUTE_* values used by the scanners.</summary>
    public static class FileAttr
    {
        public const uint ReadOnly = 0x1;
        public const uint Hidden = 0x2;
        public const uint System = 0x4;
        public const uint Directory = 0x10;
        public const uint Archive = 0x20;
        public const uint Normal = 0x80;
        public const uint Temporary = 0x100;
        public const uint SparseFile = 0x200;
        public const uint ReparsePoint = 0x400;
        public const uint Compressed = 0x800;
        public const uint Offline = 0x1000;
        public const uint Encrypted = 0x4000;
        public const uint RecallOnOpen = 0x40000;
        public const uint RecallOnDataAccess = 0x400000;

        /// <summary>True for OneDrive/cloud "online-only" placeholders that use no local space.</summary>
        public static bool IsCloudOnly(uint attributes)
        {
            return (attributes & (Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }
    }

    /// <summary>Live numbers while a scan runs.</summary>
    public sealed class ScanProgress
    {
        public long FilesSeen;
        public long FilesMatched;
        public long BytesMatched;
        public long FoldersScanned;
        public string CurrentPath;
        public string Phase;
        public TimeSpan Elapsed;
    }

    /// <summary>Everything a finished (or cancelled) scan found.</summary>
    public sealed class ScanResult
    {
        public ScanResult()
        {
            Roots = new List<FolderNode>();
            TopFiles = new List<FileItem>();
            Extensions = new List<ExtStat>();
            Categories = new List<CategoryStat>();
            Skipped = new List<SkippedItem>();
            Drives = new List<DriveSummary>();
            Notes = new List<string>();
        }

        public List<FolderNode> Roots { get; private set; }
        /// <summary>Largest files first.</summary>
        public List<FileItem> TopFiles { get; private set; }
        /// <summary>Largest first.</summary>
        public List<ExtStat> Extensions { get; private set; }
        /// <summary>Largest first.</summary>
        public List<CategoryStat> Categories { get; private set; }
        public List<SkippedItem> Skipped { get; private set; }
        public long SkippedTotal { get; internal set; }
        public List<DriveSummary> Drives { get; private set; }
        /// <summary>Things worth telling the user, e.g. "Fast scan not available on D:, used standard scan".</summary>
        public List<string> Notes { get; private set; }

        public long FilesSeen { get; internal set; }
        public long FilesMatched { get; internal set; }
        public long BytesMatched { get; internal set; }
        public long FoldersScanned { get; internal set; }
        public DateTime StartedLocal { get; internal set; }
        public TimeSpan Duration { get; internal set; }
        public bool Cancelled { get; internal set; }
        public bool RanAsAdministrator { get; internal set; }
        public string EngineUsed { get; internal set; }
        public string ComputerName { get; internal set; }
        public ScanOptions Options { get; internal set; }
        /// <summary>Peak working set of this process during the scan (bytes), 0 if unknown.</summary>
        public long PeakMemoryBytes { get; internal set; }
        public bool IsDemo { get; internal set; }
    }
}
