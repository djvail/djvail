using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution
{
    /// <summary>Logs a Windows account on (LogonUser) and returns its access token.</summary>
    public static class UserLogon
    {
        public static bool IsLocalSystem
        {
            get
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return id.User != null && id.User.IsWellKnown(WellKnownSidType.LocalSystemSid);
            }
        }

        public static SafeAccessTokenHandle Logon(RunAsAccount account)
        {
            string domain, user;
            account.Resolve(out domain, out user);
            int type;
            switch (account.LogonType)
            {
                case LogonKind.Interactive: type = NativeMethods.LOGON32_LOGON_INTERACTIVE; break;
                case LogonKind.Service: type = NativeMethods.LOGON32_LOGON_SERVICE; break;
                default: type = NativeMethods.LOGON32_LOGON_BATCH; break;
            }

            IntPtr token;
            if (!NativeMethods.LogonUser(user, domain, account.Password, type, NativeMethods.LOGON32_PROVIDER_DEFAULT, out token))
            {
                int error = Marshal.GetLastWin32Error();
                // "Log on as a batch job" is not granted: fall back to an interactive logon.
                if (error == NativeMethods.ERROR_LOGON_TYPE_NOT_GRANTED && type == NativeMethods.LOGON32_LOGON_BATCH &&
                    NativeMethods.LogonUser(user, domain, account.Password, NativeMethods.LOGON32_LOGON_INTERACTIVE, NativeMethods.LOGON32_PROVIDER_DEFAULT, out token))
                {
                    return new SafeAccessTokenHandle(token);
                }
                throw new Win32Exception(error, "Could not log on as " + account + ": " + new Win32Exception(error).Message);
            }
            return new SafeAccessTokenHandle(token);
        }
    }
}
