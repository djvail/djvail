using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using VailITTopDisk.Core;

namespace VailITTopDisk.UI
{
    /// <summary>
    /// What the app may do to files, gated by Settings > File actions (read-only by default).
    /// Every change asks first, and protected Windows locations are refused unless that protection is turned off.
    /// </summary>
    public static class FileActions
    {
        public static bool CanRecycle(AppSettings s) { return s.Actions >= ActionMode.RecycleBin; }
        public static bool CanDeleteOrMove(AppSettings s) { return s.Actions >= ActionMode.Full; }

        private static readonly string[] ProtectedNames = { "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "ntldr" };

        /// <summary>Why a file must not be touched, or null when it may be.</summary>
        public static string ProtectionReason(FileItem f, AppSettings s)
        {
            if (!s.ProtectWindowsFolders) return null;
            string path = f.FullPath;
            foreach (var n in ProtectedNames)
                if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))
                    return f.Name + " is managed by Windows. Change its size in Windows settings instead.";
            if ((f.Attributes & FileAttr.System) != 0) return f.Name + " is a system file.";
            foreach (var folder in ProtectedFolders())
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string prefix = folder.TrimEnd('\\') + "\\";
                if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return "It is inside " + folder + ", which programs and Windows rely on. Uninstall the program or use Disk Cleanup instead.";
            }
            return null;
        }

        private static IEnumerable<string> ProtectedFolders()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Environment.GetEnvironmentVariable("ProgramW6432");
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        }

        private static List<FileItem> Allowed(IWin32Window owner, IList<FileItem> files, AppSettings s)
        {
            var ok = new List<FileItem>();
            var refused = new StringBuilder();
            foreach (var f in files)
            {
                string why = ProtectionReason(f, s);
                if (why == null) ok.Add(f);
                else if (refused.Length < 1500) refused.AppendLine("• " + f.Name + ": " + why);
            }
            if (refused.Length > 0)
            {
                MessageBox.Show(owner, "These files are protected and were left alone:\n\n" + refused +
                    "\n(Settings > File actions > \"Protect Windows and program folders\" controls this.)",
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return ok;
        }

        private static string Describe(IList<FileItem> files)
        {
            long total = 0;
            foreach (var f in files) total += f.Size;
            var sb = new StringBuilder();
            for (int i = 0; i < Math.Min(8, files.Count); i++) sb.AppendLine("• " + files[i].FullPath + "  (" + Fmt.Size(files[i].Size) + ")");
            if (files.Count > 8) sb.AppendLine("• ... and " + (files.Count - 8) + " more");
            sb.AppendLine();
            sb.Append(files.Count == 1 ? "1 file, " : files.Count + " files, ").Append(Fmt.Size(total)).Append('.');
            return sb.ToString();
        }

        /// <summary>Sends files to the Recycle Bin. Returns the files that are gone.</summary>
        public static List<FileItem> Recycle(IWin32Window owner, IList<FileItem> files, AppSettings s)
        {
            var done = new List<FileItem>();
            if (!CanRecycle(s)) return done;
            var list = Allowed(owner, files, s);
            if (list.Count == 0) return done;
            if (MessageBox.Show(owner, "Move to the Recycle Bin?\n\n" + Describe(list) +
                    "\n\nYou can restore them from the Recycle Bin. Space is only freed when it is emptied.",
                    AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return done;
            foreach (var f in list)
            {
                try
                {
                    // Windows' own dialogs: it warns if a file is too big for the Recycle Bin.
                    FileSystem.DeleteFile(f.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                    if (!File.Exists(f.FullPath)) done.Add(f);
                }
                catch (Exception ex) { if (!Report(owner, f, ex)) break; }
            }
            return done;
        }

        /// <summary>Deletes files permanently (Full mode only). Returns the files that are gone.</summary>
        public static List<FileItem> DeletePermanently(IWin32Window owner, IList<FileItem> files, AppSettings s)
        {
            var done = new List<FileItem>();
            if (!CanDeleteOrMove(s)) return done;
            var list = Allowed(owner, files, s);
            if (list.Count == 0) return done;
            if (MessageBox.Show(owner, "Delete PERMANENTLY?\n\n" + Describe(list) +
                    "\n\nThese files will NOT go to the Recycle Bin and cannot be restored.",
                    AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return done;
            foreach (var f in list)
            {
                try
                {
                    var fi = new FileInfo(f.FullPath);
                    if (fi.Exists && fi.IsReadOnly)
                    {
                        if (MessageBox.Show(owner, f.Name + " is read-only. Delete it anyway?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) continue;
                        fi.IsReadOnly = false;
                    }
                    fi.Delete();
                    done.Add(f);
                }
                catch (Exception ex) { if (!Report(owner, f, ex)) break; }
            }
            return done;
        }

        /// <summary>Moves files to a folder the user picks (Full mode only), e.g. to another drive.</summary>
        public static List<FileItem> MoveTo(IWin32Window owner, IList<FileItem> files, AppSettings s)
        {
            var done = new List<FileItem>();
            if (!CanDeleteOrMove(s)) return done;
            var list = Allowed(owner, files, s);
            if (list.Count == 0) return done;
            string target;
            using (var dlg = new FolderBrowserDialog { Description = "Move " + (list.Count == 1 ? list[0].Name : list.Count + " files") + " to:", ShowNewFolderButton = true })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return done;
                target = dlg.SelectedPath;
            }
            if (MessageBox.Show(owner, "Move to " + target + "?\n\n" + Describe(list), AppInfo.Name,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return done;
            foreach (var f in list)
            {
                string dest = Path.Combine(target, f.Name);
                if (File.Exists(dest))
                {
                    MessageBox.Show(owner, dest + " already exists, so " + f.Name + " was not moved.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    continue;
                }
                try
                {
                    // Shows Windows' progress dialog for big files and copies across drives.
                    FileSystem.MoveFile(f.FullPath, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                    if (!File.Exists(f.FullPath)) done.Add(f);
                }
                catch (Exception ex) { if (!Report(owner, f, ex)) break; }
            }
            return done;
        }

        private static bool Report(IWin32Window owner, FileItem f, Exception ex)
        {
            return MessageBox.Show(owner, "Could not change " + f.FullPath + "\n\n" + ex.Message + "\n\nContinue with the other files?",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        // ---------------------------------------------------------------- Properties dialog

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHELLEXECUTEINFO
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpVerb;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpParameters;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpDirectory;
            public int nShow;
            public IntPtr hInstApp;
            public IntPtr lpIDList;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpClass;
            public IntPtr hkeyClass;
            public uint dwHotKey;
            public IntPtr hIcon;
            public IntPtr hProcess;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO lpExecInfo);

        /// <summary>Shows Windows' Properties dialog for a file or folder (read-only action).</summary>
        public static void ShowProperties(IWin32Window owner, string path)
        {
            const uint SEE_MASK_INVOKEIDLIST = 0x0C, SEE_MASK_NOASYNC = 0x100;
            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf(typeof(SHELLEXECUTEINFO)),
                fMask = SEE_MASK_INVOKEIDLIST | SEE_MASK_NOASYNC,
                hwnd = owner != null ? owner.Handle : IntPtr.Zero,
                lpVerb = "properties",
                lpFile = path,
                nShow = 5
            };
            ShellExecuteEx(ref info);
        }
    }
}
