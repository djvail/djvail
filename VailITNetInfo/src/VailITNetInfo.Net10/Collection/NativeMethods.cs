using System.Runtime.InteropServices;

namespace VailITNetInfo.Collection;

/// <summary>
/// Direct calls into Windows for the few things .NET has no managed API for.
/// </summary>
/// <remarks>
/// [LibraryImport] (.NET 7+) generates the marshalling code at compile time instead of at run time,
/// which is faster and works with trimming/AOT. The .NET Framework edition uses the classic [DllImport].
/// </remarks>
internal static partial class NativeMethods
{
    internal const int ErrorSuccess = 0;
    internal const int ErrorInsufficientBuffer = 122;
    internal const int ErrorMoreData = 234;
    internal const int AttachParentProcess = -1;

    /// <summary>Reads the IPv4 routing table into a caller-supplied buffer.</summary>
    [LibraryImport("iphlpapi.dll")]
    internal static partial int GetIpForwardTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool sort);

    /// <summary>Turns a mapped drive letter ("Z:") into its network path ("\\server\share").</summary>
    [LibraryImport("mpr.dll", EntryPoint = "WNetGetConnectionW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int WNetGetConnection(string localName, [Out] char[] remoteName, ref int length);

    /// <summary>Lets this windowed (WinExe) program write to the console it was started from.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FreeConsole();
}
