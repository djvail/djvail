using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using VailITTopDisk.Core;

namespace VailITTopDisk.Scanning
{
    /// <summary>One entry of a folder listing.</summary>
    public struct RawEntry
    {
        public string Name;
        public uint Attributes;
        public long Size;
        /// <summary>FILETIME, UTC.</summary>
        public long LastWriteUtc;
        /// <summary>Reparse tag when <see cref="FileAttr.ReparsePoint"/> is set (junction, symlink, OneDrive...).</summary>
        public uint ReparseTag;
        public bool IsDirectory { get { return (Attributes & FileAttr.Directory) != 0; } }
    }

    /// <summary>Lists one folder. The Windows version is below; the sample builder has a portable one.</summary>
    public interface IDirectoryLister
    {
        /// <summary>Fills <paramref name="into"/> (cleared first). Returns null on success, or an error message.</summary>
        string List(string path, List<RawEntry> into);
        /// <summary>Path separator to use when joining names.</summary>
        char Separator { get; }
        /// <summary>
        /// For a junction or folder link: the real folder it points to (for loop detection), or null.
        /// </summary>
        string ResolveLink(string path);
    }

    /// <summary>
    /// Lists folders with FindFirstFileEx using the "basic" info level and large fetch: the fastest
    /// way the normal file API offers, and it never opens the files themselves. Paths are given the
    /// \\?\ prefix so folders deeper than 260 characters work.
    /// </summary>
    public sealed class Win32DirectoryLister : IDirectoryLister
    {
        public char Separator { get { return '\\'; } }

        public static string LongPath(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public string List(string path, List<RawEntry> into)
        {
            into.Clear();
            string search = LongPath(path);
            search = search.EndsWith("\\", StringComparison.Ordinal) ? search + "*" : search + "\\*";

            NativeMethods.WIN32_FIND_DATAW data;
            using (var h = NativeMethods.FindFirstFileExW(search, NativeMethods.FindExInfoBasic, out data,
                       NativeMethods.FindExSearchNameMatch, IntPtr.Zero, NativeMethods.FIND_FIRST_EX_LARGE_FETCH))
            {
                if (h.IsInvalid)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == NativeMethods.ERROR_FILE_NOT_FOUND || err == NativeMethods.ERROR_NO_MORE_FILES) return null; // empty
                    return NativeMethods.ErrorText(err);
                }
                do
                {
                    string name = data.cFileName;
                    if (name == "." || name == "..") continue;
                    into.Add(new RawEntry
                    {
                        Name = name,
                        Attributes = data.dwFileAttributes,
                        Size = ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow,
                        LastWriteUtc = ((long)data.ftLastWriteTimeHigh << 32) | data.ftLastWriteTimeLow,
                        ReparseTag = (data.dwFileAttributes & FileAttr.ReparsePoint) != 0 ? data.dwReserved0 : 0
                    });
                } while (NativeMethods.FindNextFileW(h, out data));

                int last = Marshal.GetLastWin32Error();
                if (last != NativeMethods.ERROR_NO_MORE_FILES && last != 0)
                    return "Listing stopped early: " + NativeMethods.ErrorText(last);
            }
            return null;
        }

        public string ResolveLink(string path)
        {
            using (var h = NativeMethods.CreateFileW(LongPath(path), NativeMethods.FILE_READ_ATTRIBUTES,
                       NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                       IntPtr.Zero, NativeMethods.OPEN_EXISTING, NativeMethods.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var buf = new char[32768];
                int n = NativeMethods.GetFinalPathNameByHandleW(h, buf, buf.Length, 0);
                if (n <= 0 || n >= buf.Length) return null;
                string s = new string(buf, 0, n);
                if (s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) s = @"\\" + s.Substring(8);
                else if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s.Substring(4);
                return s;
            }
        }
    }
}
