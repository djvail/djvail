using System.Runtime.InteropServices;

namespace VailITTopUsage.Native;

/// <summary>
/// Direct calls into Windows. These are the cheapest ways to read usage: no WMI, no performance-counter
/// classes. [LibraryImport] generates the marshalling code at compile time (faster start, no reflection).
/// </summary>
internal static unsafe partial class NativeMethods
{
    // ------------------------------------------------------------------ processes

    /// <summary>
    /// With class 5 (SystemProcessInformation) this returns EVERY process on the machine in one call:
    /// name, CPU times, memory and I/O totals. It works for a standard user, including other users'
    /// processes and services, which is why VailITTopUsage does not need administrator rights.
    /// (Task Manager and Process Explorer read processes the same way.)
    /// </summary>
    [LibraryImport("ntdll.dll")]
    internal static partial int NtQuerySystemInformation(int infoClass, void* buffer, int length, out int returnLength);

    internal const int SystemProcessInformation = 5;
    internal const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    /// <summary>
    /// Byte offsets inside one SYSTEM_PROCESS_INFORMATION entry on 64-bit Windows (x64 and ARM64).
    /// The layout has been stable since Windows 7. Only the fields we use are listed.
    /// </summary>
    internal static class Spi
    {
        public const int NextEntryOffset = 0;        // ULONG
        public const int NumberOfThreads = 4;        // ULONG
        public const int WorkingSetPrivateSize = 8;  // LARGE_INTEGER (bytes) - Task Manager's "Memory"
        public const int CreateTime = 32;            // LARGE_INTEGER
        public const int UserTime = 40;              // LARGE_INTEGER (100 ns)
        public const int KernelTime = 48;            // LARGE_INTEGER (100 ns)
        public const int ImageNameLength = 56;       // UNICODE_STRING.Length (USHORT, bytes)
        public const int ImageNameBuffer = 64;       // UNICODE_STRING.Buffer (pointer)
        public const int UniqueProcessId = 80;       // HANDLE
        public const int HandleCount = 96;           // ULONG
        public const int WorkingSetSize = 144;       // SIZE_T
        public const int PagefileUsage = 184;        // SIZE_T (private bytes)
        public const int ReadTransferCount = 232;    // LARGE_INTEGER (bytes)
        public const int WriteTransferCount = 240;   // LARGE_INTEGER (bytes)
    }

    internal const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(nint process, int flags, char* buffer, ref int size);

    // ------------------------------------------------------------------ machine

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatusEx
    {
        public int Length;
        public int MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    // ------------------------------------------------------------------ PDH (disk counters)
    // Calling pdh.dll directly is far lighter than System.Diagnostics.PerformanceCounter.

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int PdhAddEnglishCounter(nint query, string counterPath, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    internal static partial int PdhCollectQueryData(nint query);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PdhFmtCounterValue
    {
        public int CStatus;
        private int _padding;
        public double DoubleValue;
    }

    internal const int PdhFmtDouble = 0x00000200;
    internal const int PdhFmtNoCap100 = 0x00008000;

    [LibraryImport("pdh.dll")]
    internal static partial int PdhGetFormattedCounterValue(nint counter, int format, out int type, out PdhFmtCounterValue value);

    [LibraryImport("pdh.dll")]
    internal static partial int PdhCloseQuery(nint query);

    // ------------------------------------------------------------------ this process

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    internal const int ProcessPowerThrottling = 4;
    internal const uint ProcessPowerThrottlingExecutionSpeed = 0x1;

    /// <summary>Windows 11 "efficiency mode" (EcoQoS): schedule this process on efficient cores at low clock speed.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessInformation(nint process, int infoClass, void* info, int size);

    /// <summary>With -1, -1: hand unused memory pages back to Windows.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessWorkingSetSize(nint process, nint min, nint max);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(nint icon);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AttachConsole(int processId);

    internal const int AttachParentProcess = -1;
}
