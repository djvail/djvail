using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using VailITQuickDeploy.Core.Config;
using static VailITQuickDeploy.Core.Execution.NativeMethods;

namespace VailITQuickDeploy.Core.Execution;

public sealed record ProcessOutcome(int ExitCode, bool TimedOut);

/// <summary>
/// Starts a program, streams its output line by line, and enforces a timeout.
///
/// Three cases:
///  1. No Run-As user: the Process class, as the current account.
///  2. Run-As user and we are LocalSystem (the service): LogonUser + CreateProcessAsUser. This is the
///     only reliable way from a service; Process.Start with a user name uses CreateProcessWithLogonW,
///     which is not allowed from LocalSystem.
///  3. Run-As user from a normal (admin) console: Process.Start with UserName/Password.
/// </summary>
public static class ProcessLauncher
{
    /// <summary>The OEM code page: what cmd.exe reads batch files in and writes to pipes.</summary>
    internal static readonly Encoding ConsoleEncoding = GetOemEncoding();

    public static Task<ProcessOutcome> RunAsync(string fileName, string arguments, string workingDirectory,
        RunAsAccount? runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
    {
        if (runAs is { IsSet: true } && UserLogon.IsLocalSystem)
            return RunWithTokenAsync(fileName, arguments, workingDirectory, runAs, timeout, onLine, ct);
        return RunWithProcessClassAsync(fileName, arguments, workingDirectory, runAs, timeout, onLine, ct);
    }

    private static async Task<ProcessOutcome> RunWithProcessClassAsync(string fileName, string arguments, string workingDirectory,
        RunAsAccount? runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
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
        if (runAs is { IsSet: true })
        {
            var (domain, user) = runAs.Resolve();
            psi.UserName = user;
            psi.Domain = domain;
            psi.PasswordInClearText = runAs.Password;   // modern .NET; .NET Framework needs a SecureString
            psi.LoadUserProfile = true;
        }

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data); };
        process.Start();
        process.StandardInput.Close();   // scripts that wait for input (e.g. 'pause') carry on
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        bool timedOut = false;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout > TimeSpan.Zero) cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            onLine(timedOut ? $"*** Timed out after {timeout.TotalMinutes:0} min - stopping the script and its child processes." : "*** Cancelled.");
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
        }
        return new ProcessOutcome(process.ExitCode, timedOut);
    }

    private static async Task<ProcessOutcome> RunWithTokenAsync(string fileName, string arguments, string workingDirectory,
        RunAsAccount runAs, TimeSpan timeout, Action<string> onLine, CancellationToken ct)
    {
        using SafeAccessTokenHandle token = UserLogon.Logon(runAs);
        nint hToken = token.DangerousGetHandle();
        var (_, user) = runAs.Resolve();

        var profile = new PROFILEINFO { dwSize = Marshal.SizeOf<PROFILEINFO>(), dwFlags = PI_NOUI, lpUserName = Marshal.StringToHGlobalUni(user) };
        bool profileLoaded = LoadUserProfile(hToken, ref profile);   // so HKCU and %APPDATA% work in the script
        nint environment = 0, commandLine = 0, currentDir = 0;
        nint outRead = 0, outWrite = 0, inRead = 0, inWrite = 0;
        try
        {
            if (!CreateEnvironmentBlock(out environment, hToken, false)) ThrowLastError("CreateEnvironmentBlock");

            var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 1 };
            if (!CreatePipe(out outRead, out outWrite, ref sa, 0)) ThrowLastError("CreatePipe");
            SetHandleInformation(outRead, HANDLE_FLAG_INHERIT, 0);
            if (!CreatePipe(out inRead, out inWrite, ref sa, 0)) ThrowLastError("CreatePipe");
            SetHandleInformation(inWrite, HANDLE_FLAG_INHERIT, 0);

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                dwFlags = STARTF_USESTDHANDLES,
                hStdInput = inRead,
                hStdOutput = outWrite,
                hStdError = outWrite,
            };
            // CreateProcess may write into the command line buffer, so it must be our own memory.
            commandLine = Marshal.StringToHGlobalUni($"\"{fileName}\" {arguments}");
            currentDir = Marshal.StringToHGlobalUni(workingDirectory);

            if (!CreateProcessAsUser(hToken, 0, commandLine, 0, 0, true, CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW,
                    environment, currentDir, ref si, out PROCESS_INFORMATION pi))
                ThrowLastError("CreateProcessAsUser");

            CloseHandle(pi.hThread);
            // The child has its own copies of these now. Closing ours means the pipe ends when the child exits.
            CloseHandle(outWrite); outWrite = 0;
            CloseHandle(inRead); inRead = 0;
            CloseHandle(inWrite); inWrite = 0;

            using var processHandle = new SafeProcessHandle(pi.hProcess, ownsHandle: true);
            var pipe = new SafeFileHandle(outRead, ownsHandle: true);
            outRead = 0;
            Task reader = Task.Run(() => ReadLines(pipe, onLine), CancellationToken.None);

            // While we hold the process handle the process id cannot be reused, so this is safe.
            using var process = Process.GetProcessById(pi.dwProcessId);
            bool timedOut = false;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (timeout > TimeSpan.Zero) cts.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                timedOut = !ct.IsCancellationRequested;
                onLine(timedOut ? $"*** Timed out after {timeout.TotalMinutes:0} min - stopping the script and its child processes." : "*** Cancelled.");
                try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }

            // A background program started by the script can keep the pipe open; don't wait for it forever.
            await Task.WhenAny(reader, Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None));
            GetExitCodeProcess(processHandle.DangerousGetHandle(), out uint exitCode);
            return new ProcessOutcome(unchecked((int)exitCode), timedOut);
        }
        finally
        {
            foreach (var h in new[] { outRead, outWrite, inRead, inWrite }) if (h != 0) CloseHandle(h);
            if (environment != 0) DestroyEnvironmentBlock(environment);
            if (profileLoaded) UnloadUserProfile(hToken, profile.hProfile);
            Marshal.FreeHGlobal(profile.lpUserName);
            if (commandLine != 0) Marshal.FreeHGlobal(commandLine);
            if (currentDir != 0) Marshal.FreeHGlobal(currentDir);
        }
    }

    private static void ReadLines(SafeFileHandle pipe, Action<string> onLine)
    {
        using var stream = new FileStream(pipe, FileAccess.Read, 4096, isAsync: false);
        using var reader = new StreamReader(stream, ConsoleEncoding);
        try
        {
            while (reader.ReadLine() is { } line) onLine(line);
        }
        catch (IOException) { }   // broken pipe = the process has gone
    }

    private static void ThrowLastError(string api)
    {
        int error = Marshal.GetLastPInvokeError();
        throw new Win32Exception(error, $"{api} failed: {new Win32Exception(error).Message}");
    }

    /// <summary>cmd.exe and PowerShell write to a pipe in the console's OEM code page (e.g. 437 or 850).</summary>
    private static Encoding GetOemEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);   // code pages are opt-in in modern .NET
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }
}
