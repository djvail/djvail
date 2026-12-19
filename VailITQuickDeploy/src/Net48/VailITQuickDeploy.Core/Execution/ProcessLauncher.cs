using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution
{
    /// <summary>
    /// Starts a program, streams its output line by line, and enforces a timeout.
    ///  1. No Run-As user: the Process class, as the current account.
    ///  2. Run-As user and we are LocalSystem (the service): LogonUser + CreateProcessAsUser.
    ///  3. Run-As user from a normal (admin) console: Process.Start with UserName/Password.
    /// .NET Framework lacks Process.WaitForExitAsync and Kill(entireProcessTree), so both are done by hand here.
    /// </summary>
    public static class ProcessLauncher
    {
        /// <summary>The OEM code page: what cmd.exe reads batch files in and writes to pipes. (Built into .NET Framework.)</summary>
        internal static readonly Encoding ConsoleEncoding = GetOemEncoding();

        public static Task<ProcessOutcome> RunAsync(string fileName, string arguments, string workingDirectory,
            RunAsAccount runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
        {
            if (runAs != null && runAs.IsSet && UserLogon.IsLocalSystem)
                return RunWithTokenAsync(fileName, arguments, workingDirectory, runAs, timeout, onLine, ct);
            return RunWithProcessClassAsync(fileName, arguments, workingDirectory, runAs, timeout, onLine, ct);
        }

        private static async Task<ProcessOutcome> RunWithProcessClassAsync(string fileName, string arguments, string workingDirectory,
            RunAsAccount runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = ConsoleEncoding,
                StandardErrorEncoding = ConsoleEncoding,
                WorkingDirectory = workingDirectory,
            };
            if (runAs != null && runAs.IsSet)
            {
                string domain, user;
                runAs.Resolve(out domain, out user);
                psi.UserName = user;
                psi.Domain = domain;
                psi.Password = ToSecureString(runAs.Password);   // .NET Framework only accepts a SecureString
                psi.LoadUserProfile = true;
            }

            using (var process = new Process { StartInfo = psi })
            {
                process.OutputDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
                process.Start();
                process.StandardInput.Close();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                bool exited = await WaitForExitAsync(process, timeout, ct).ConfigureAwait(false);
                bool timedOut = false;
                if (!exited)
                {
                    timedOut = !ct.IsCancellationRequested;
                    onLine(timedOut ? "*** Timed out after " + timeout.TotalMinutes.ToString("0") + " min - stopping the script and its child processes." : "*** Cancelled.");
                    KillTree(process.Id);
                }
                process.WaitForExit();   // also waits for the output events to finish
                return new ProcessOutcome(process.ExitCode, timedOut);
            }
        }

        private static async Task<ProcessOutcome> RunWithTokenAsync(string fileName, string arguments, string workingDirectory,
            RunAsAccount runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
        {
            using (SafeAccessTokenHandle token = UserLogon.Logon(runAs))
            {
                IntPtr hToken = token.DangerousGetHandle();
                string domain, user;
                runAs.Resolve(out domain, out user);

                var profile = new NativeMethods.PROFILEINFO
                {
                    dwSize = Marshal.SizeOf(typeof(NativeMethods.PROFILEINFO)),
                    dwFlags = NativeMethods.PI_NOUI,
                    lpUserName = Marshal.StringToHGlobalUni(user),
                };
                bool profileLoaded = NativeMethods.LoadUserProfile(hToken, ref profile);
                IntPtr environment = IntPtr.Zero, commandLine = IntPtr.Zero, currentDir = IntPtr.Zero;
                IntPtr outRead = IntPtr.Zero, outWrite = IntPtr.Zero, inRead = IntPtr.Zero, inWrite = IntPtr.Zero;
                try
                {
                    if (!NativeMethods.CreateEnvironmentBlock(out environment, hToken, false)) ThrowLastError("CreateEnvironmentBlock");

                    var sa = new NativeMethods.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(NativeMethods.SECURITY_ATTRIBUTES)), bInheritHandle = 1 };
                    if (!NativeMethods.CreatePipe(out outRead, out outWrite, ref sa, 0)) ThrowLastError("CreatePipe");
                    NativeMethods.SetHandleInformation(outRead, NativeMethods.HANDLE_FLAG_INHERIT, 0);
                    if (!NativeMethods.CreatePipe(out inRead, out inWrite, ref sa, 0)) ThrowLastError("CreatePipe");
                    NativeMethods.SetHandleInformation(inWrite, NativeMethods.HANDLE_FLAG_INHERIT, 0);

                    var si = new NativeMethods.STARTUPINFO
                    {
                        cb = Marshal.SizeOf(typeof(NativeMethods.STARTUPINFO)),
                        dwFlags = NativeMethods.STARTF_USESTDHANDLES,
                        hStdInput = inRead,
                        hStdOutput = outWrite,
                        hStdError = outWrite,
                    };
                    commandLine = Marshal.StringToHGlobalUni("\"" + fileName + "\" " + arguments);
                    currentDir = Marshal.StringToHGlobalUni(workingDirectory);

                    NativeMethods.PROCESS_INFORMATION pi;
                    if (!NativeMethods.CreateProcessAsUser(hToken, IntPtr.Zero, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                            NativeMethods.CREATE_UNICODE_ENVIRONMENT | NativeMethods.CREATE_NO_WINDOW, environment, currentDir, ref si, out pi))
                        ThrowLastError("CreateProcessAsUser");

                    NativeMethods.CloseHandle(pi.hThread);
                    NativeMethods.CloseHandle(outWrite); outWrite = IntPtr.Zero;
                    NativeMethods.CloseHandle(inRead); inRead = IntPtr.Zero;
                    NativeMethods.CloseHandle(inWrite); inWrite = IntPtr.Zero;

                    using (var processHandle = new SafeProcessHandle(pi.hProcess, true))
                    {
                        var pipe = new SafeFileHandle(outRead, true);
                        outRead = IntPtr.Zero;
                        Task reader = Task.Run(() => ReadLines(pipe, onLine));

                        using (var process = Process.GetProcessById(pi.dwProcessId))
                        {
                            bool exited = await WaitForExitAsync(process, timeout, ct).ConfigureAwait(false);
                            bool timedOut = false;
                            if (!exited)
                            {
                                timedOut = !ct.IsCancellationRequested;
                                onLine(timedOut ? "*** Timed out after " + timeout.TotalMinutes.ToString("0") + " min - stopping the script and its child processes." : "*** Cancelled.");
                                KillTree(pi.dwProcessId);
                                process.WaitForExit();
                            }

                            await Task.WhenAny(reader, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
                            uint exitCode;
                            NativeMethods.GetExitCodeProcess(processHandle.DangerousGetHandle(), out exitCode);
                            return new ProcessOutcome(unchecked((int)exitCode), timedOut);
                        }
                    }
                }
                finally
                {
                    foreach (var h in new[] { outRead, outWrite, inRead, inWrite }) if (h != IntPtr.Zero) NativeMethods.CloseHandle(h);
                    if (environment != IntPtr.Zero) NativeMethods.DestroyEnvironmentBlock(environment);
                    if (profileLoaded) NativeMethods.UnloadUserProfile(hToken, profile.hProfile);
                    Marshal.FreeHGlobal(profile.lpUserName);
                    if (commandLine != IntPtr.Zero) Marshal.FreeHGlobal(commandLine);
                    if (currentDir != IntPtr.Zero) Marshal.FreeHGlobal(currentDir);
                }
            }
        }

        /// <summary>The Framework has no WaitForExitAsync: complete a task from the Exited event. True = exited, false = timeout/cancelled.</summary>
        private static async Task<bool> WaitForExitAsync(Process process, TimeSpan timeout, CancellationToken ct)
        {
            var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            process.EnableRaisingEvents = true;
            process.Exited += (s, e) => exited.TrySetResult(true);
            if (process.HasExited) exited.TrySetResult(true);

            Task delay = Task.Delay(timeout > TimeSpan.Zero ? timeout : Timeout.InfiniteTimeSpan, ct);
            Task first = await Task.WhenAny(exited.Task, delay).ConfigureAwait(false);
            return first == exited.Task;
        }

        /// <summary>The Framework has no Process.Kill(entireProcessTree): taskkill /T does the same.</summary>
        private static void KillTree(int processId)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + processId + " /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using (var p = Process.Start(psi)) p.WaitForExit(30000);
            }
            catch (Win32Exception) { }
        }

        private static void ReadLines(SafeFileHandle pipe, Action<string> onLine)
        {
            using (var stream = new FileStream(pipe, FileAccess.Read, 4096, false))
            using (var reader = new StreamReader(stream, ConsoleEncoding))
            {
                try
                {
                    string line;
                    while ((line = reader.ReadLine()) != null) onLine(line);
                }
                catch (IOException) { }
            }
        }

        private static SecureString ToSecureString(string text)
        {
            var secure = new SecureString();
            foreach (char c in text ?? "") secure.AppendChar(c);
            secure.MakeReadOnly();
            return secure;
        }

        private static void ThrowLastError(string api)
        {
            int error = Marshal.GetLastWin32Error();
            throw new Win32Exception(error, api + " failed: " + new Win32Exception(error).Message);
        }

        private static Encoding GetOemEncoding()
        {
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch (ArgumentException) { return Encoding.UTF8; }
            catch (NotSupportedException) { return Encoding.UTF8; }
        }
    }
}
