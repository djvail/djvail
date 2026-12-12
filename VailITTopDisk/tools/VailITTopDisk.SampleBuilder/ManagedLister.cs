using System;
using System.Collections.Generic;
using System.IO;
using VailITTopDisk.Core;
using VailITTopDisk.Scanning;

namespace VailITTopDisk.SampleBuilder
{
    /// <summary>Portable folder lister (System.IO) so the scanner can be tried on Linux/macOS.</summary>
    internal sealed class ManagedLister : IDirectoryLister
    {
        public char Separator { get { return Path.DirectorySeparatorChar; } }

        public string List(string path, List<RawEntry> into)
        {
            into.Clear();
            try
            {
                var opts = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false };
                foreach (var fsi in new DirectoryInfo(path).EnumerateFileSystemInfos("*", opts))
                {
                    uint attrs = (uint)fsi.Attributes;
                    bool link = fsi.LinkTarget != null;
                    if (link) attrs |= FileAttr.ReparsePoint;
                    if (fsi.Name.StartsWith(".", StringComparison.Ordinal)) attrs |= FileAttr.Hidden;
                    var fi = fsi as FileInfo;
                    into.Add(new RawEntry
                    {
                        Name = fsi.Name,
                        Attributes = attrs,
                        Size = fi != null && !link ? fi.Length : 0,
                        LastWriteUtc = fsi.LastWriteTimeUtc.ToFileTimeUtc(),
                        ReparseTag = 0
                    });
                }
                return null;
            }
            catch (UnauthorizedAccessException) { return "Access denied"; }
            catch (IOException ex) { return ex.Message; }
        }

        public string ResolveLink(string path)
        {
            try
            {
                var t = new DirectoryInfo(path).ResolveLinkTarget(true);
                return t == null ? null : t.FullName;
            }
            catch { return null; }
        }
    }
}
