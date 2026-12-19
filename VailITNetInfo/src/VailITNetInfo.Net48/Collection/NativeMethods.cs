using System;
using System.Runtime.InteropServices;
using System.Text;

namespace VailITNetInfo.Collection
{
    /// <summary>
    /// Direct calls into Windows for the few things .NET has no managed API for.
    /// </summary>
    /// <remarks>
    /// Classic [DllImport]: the marshalling code is generated at run time, the first time each
    /// function is called. The .NET 10 edition uses [LibraryImport], which generates it at compile time.
    /// </remarks>
    internal static class NativeMethods
    {
        internal const int ErrorSuccess = 0;
        internal const int ErrorInsufficientBuffer = 122;
        internal const int AttachParentProcess = -1;

        /// <summary>Reads the IPv4 routing table into a caller-supplied buffer.</summary>
        [DllImport("iphlpapi.dll")]
        internal static extern int GetIpForwardTable(IntPtr table, ref int size, bool sort);

        /// <summary>Turns a mapped drive letter ("Z:") into its network path ("\\server\share").</summary>
        [DllImport("mpr.dll", EntryPoint = "WNetGetConnectionW", CharSet = CharSet.Unicode)]
        internal static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        /// <summary>Lets this windowed (WinExe) program write to the console it was started from.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll")]
        internal static extern bool FreeConsole();
    }
}
