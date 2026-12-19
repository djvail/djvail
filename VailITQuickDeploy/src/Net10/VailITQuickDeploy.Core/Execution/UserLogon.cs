using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using VailITQuickDeploy.Core.Config;
using static VailITQuickDeploy.Core.Execution.NativeMethods;

namespace VailITQuickDeploy.Core.Execution;

/// <summary>Logs a Windows account on (LogonUser) and returns its access token.</summary>
public static class UserLogon
{
    public static bool IsLocalSystem
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return id.User?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true;
        }
    }

    public static SafeAccessTokenHandle Logon(RunAsAccount account)
    {
        var (domain, user) = account.Resolve();
        int type = account.LogonType switch
        {
            LogonKind.Interactive => LOGON32_LOGON_INTERACTIVE,
            LogonKind.Service => LOGON32_LOGON_SERVICE,
            _ => LOGON32_LOGON_BATCH,
        };

        if (!NativeMethods.LogonUser(user, domain, account.Password, type, LOGON32_PROVIDER_DEFAULT, out nint token))
        {
            int error = Marshal.GetLastPInvokeError();
            // "Log on as a batch job" is not granted: fall back to an interactive logon.
            if (error == ERROR_LOGON_TYPE_NOT_GRANTED && type == LOGON32_LOGON_BATCH &&
                NativeMethods.LogonUser(user, domain, account.Password, LOGON32_LOGON_INTERACTIVE, LOGON32_PROVIDER_DEFAULT, out token))
            {
                return new SafeAccessTokenHandle(token);
            }
            throw new Win32Exception(error, $"Could not log on as {account}: {new Win32Exception(error).Message}");
        }
        return new SafeAccessTokenHandle(token);
    }
}
