using System.Runtime.InteropServices;
using VailITOrganizeIT.Core;

namespace VailITOrganizeIT;

/// <summary>The Windows API calls the app needs, as source-generated P/Invoke ([LibraryImport]).</summary>
internal static partial class NativeMethods
{
    public const int AttachParentProcess = -1;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FreeConsole();

    // SHFileOperation: the shell's own delete, which can send files to the Recycle Bin.
    public const uint FO_DELETE = 0x0003;
    public const ushort FOF_SILENT = 0x0004;
    public const ushort FOF_NOCONFIRMATION = 0x0010;
    public const ushort FOF_ALLOWUNDO = 0x0040;          // = to the Recycle Bin
    public const ushort FOF_NOERRORUI = 0x0400;
    public const ushort FOF_WANTNUKEWARNING = 0x4000;    // ask first if a file can't be recycled (e.g. on a network share)

    [StructLayout(LayoutKind.Sequential)]
    public struct SHFILEOPSTRUCTW
    {
        public nint hwnd;
        public uint wFunc;
        public nint pFrom;        // double-NUL-terminated list of paths
        public nint pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public nint lpszProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    public static partial int SHFileOperationW(ref SHFILEOPSTRUCTW operation);
}

/// <summary>Sends files to the Recycle Bin, so a mistaken delete can be restored.</summary>
internal sealed class RecycleBinRemover : IFileRemover
{
    public string Description => "sent to the Recycle Bin";

    public void Remove(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("The file is no longer there.", path);

        var from = Marshal.StringToHGlobalUni(Path.GetFullPath(path) + "\0");   // + the string's own NUL = double NUL
        try
        {
            var op = new NativeMethods.SHFILEOPSTRUCTW
            {
                wFunc = NativeMethods.FO_DELETE,
                pFrom = from,
                fFlags = NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION | NativeMethods.FOF_SILENT |
                         NativeMethods.FOF_NOERRORUI | NativeMethods.FOF_WANTNUKEWARNING,
            };
            var code = NativeMethods.SHFileOperationW(ref op);
            if (op.fAnyOperationsAborted != 0)
                throw new OperationCanceledException("Cancelled: the file was not deleted.");
            if (code != 0)
                throw code is 0x20 or 0x21
                    ? new IOException("The file is open in another program.", code)
                    : new IOException($"Windows could not move the file to the Recycle Bin (code 0x{code:X}).", code);
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }
}
