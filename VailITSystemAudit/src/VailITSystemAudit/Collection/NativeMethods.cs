using System.Runtime.InteropServices;

namespace VailITSystemAudit.Collection;

/// <summary>Win32 calls used to find a process's path and the account it runs as.</summary>
internal static partial class NativeMethods
{
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint TOKEN_QUERY = 0x0008;
    public const int TokenUser = 1;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool QueryFullProcessImageName(nint process, int flags, char* buffer, ref int size);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenProcessToken(nint process, uint access, out nint token);

    // Audit policy (what auditpol.exe shows). Returns a BOOLEAN (1 byte).
    [StructLayout(LayoutKind.Sequential)]
    public struct AUDIT_POLICY_INFORMATION
    {
        public Guid AuditSubCategoryGuid;
        public uint AuditingInformation;   // 1 = success, 2 = failure
        public Guid AuditCategoryGuid;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    public static unsafe partial byte AuditQuerySystemPolicy(Guid* subCategoryGuids, uint policyCount, AUDIT_POLICY_INFORMATION** policy);

    [LibraryImport("advapi32.dll")]
    public static unsafe partial void AuditFree(void* buffer);

    /// <summary>"Detailed File Share" audit subcategory.</summary>
    public static readonly Guid DetailedFileShare = new("0CCE9244-69AE-11D9-BED3-505054503030");

    /// <summary>True if success auditing is on for the subcategory; null if it can't be read.</summary>
    public static unsafe bool? IsSuccessAuditingEnabled(Guid subCategory)
    {
        AUDIT_POLICY_INFORMATION* info = null;
        if (AuditQuerySystemPolicy(&subCategory, 1, &info) == 0 || info == null) return null;
        try { return (info->AuditingInformation & 1) != 0; }
        finally { AuditFree(info); }
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool GetTokenInformation(nint token, int infoClass, void* info, int length, out int returned);
}
