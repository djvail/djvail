using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution;

/// <summary>Runs the batch or PowerShell part of a job.</summary>
public static class ScriptRunner
{
    public static async Task<StepResult> RunAsync(ScriptStep step, RunAsAccount runAs, string workFolder,
        Action<string> onLine, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        string? tempFile = null;
        try
        {
            string path = step.Path.Trim().Trim('"');
            if (path.Length == 0)
            {
                tempFile = WriteInlineScript(step, runAs, workFolder);
                path = tempFile;
            }
            else if (!path.StartsWith(@"\\", StringComparison.Ordinal) && !File.Exists(path))
            {
                // (UNC paths are not checked here: the share may only be readable by the Run-As user.)
                return Fail($"Script not found: {path}");
            }

            var (exe, args) = BuildCommand(step.Type, path, step.Arguments);
            string workingDir = ChooseWorkingDirectory(step, path, tempFile is not null);
            onLine($"> {exe} {args}");
            onLine($"  (working folder {workingDir}, as {runAs})");

            var timeout = step.TimeoutMinutes > 0 ? TimeSpan.FromMinutes(step.TimeoutMinutes) : TimeSpan.Zero;
            var outcome = await ProcessLauncher.RunAsync(exe, args, workingDir, runAs, timeout, onLine, ct);

            bool ok = !outcome.TimedOut && outcome.ExitCode == 0;
            string message = outcome.TimedOut ? "timed out" : $"exit code {outcome.ExitCode}";
            return new StepResult("Script", ok, outcome.ExitCode, message, sw.Elapsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (tempFile is not null) try { File.Delete(tempFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        StepResult Fail(string message)
        {
            onLine("ERROR: " + message);
            return new StepResult("Script", false, null, message, sw.Elapsed);
        }
    }

    public static (string Exe, string Args) BuildCommand(ScriptType type, string scriptPath, string? arguments)
    {
        string extra = string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments.Trim();
        const string psSwitches = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass";
        return type switch
        {
            // /d skips AutoRun commands; the outer quotes are how cmd /c wants a quoted path with arguments.
            ScriptType.Batch => (Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c \"\"{scriptPath}\"{extra}\""),
            ScriptType.PowerShell => (Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                $"{psSwitches} -File \"{scriptPath}\"{extra}"),
            ScriptType.PowerShellCore => (FindPwsh(), $"{psSwitches} -File \"{scriptPath}\"{extra}"),
            _ => throw new InvalidOperationException("No script type is set."),
        };
    }

    private static string FindPwsh()
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string candidate = Path.Combine(pf, "PowerShell", "7", "pwsh.exe");
        return File.Exists(candidate) ? candidate : "pwsh.exe";
    }

    private static string ChooseWorkingDirectory(ScriptStep step, string path, bool inline)
    {
        if (!string.IsNullOrWhiteSpace(step.WorkingDirectory)) return step.WorkingDirectory.Trim();
        // cmd.exe cannot use a UNC path as its current folder.
        if (inline || path.StartsWith(@"\\", StringComparison.Ordinal)) return Environment.SystemDirectory;
        return Path.GetDirectoryName(path) ?? Environment.SystemDirectory;
    }

    /// <summary>Writes an inline script to a temporary file the Run-As user is allowed to read.</summary>
    private static string WriteInlineScript(ScriptStep step, RunAsAccount runAs, string workFolder)
    {
        Directory.CreateDirectory(workFolder);
        string ext = step.Type == ScriptType.Batch ? ".cmd" : ".ps1";
        string file = Path.Combine(workFolder, $"inline-{Guid.NewGuid():N}{ext}");
        // Batch files are read in the OEM code page; PowerShell 5.1 needs a BOM to read UTF-8 correctly.
        Encoding encoding = step.Type == ScriptType.Batch ? ProcessLauncher.ConsoleEncoding : new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(file, step.Inline.ReplaceLineEndings("\r\n"), encoding);

        if (runAs.IsSet)
        {
            var (domain, user) = runAs.Resolve();
            string account = domain switch
            {
                null => user,                                         // user@domain
                "." => $"{Environment.MachineName}\\{user}",          // local account
                _ => $"{domain}\\{user}",
            };
            var info = new FileInfo(file);
            FileSecurity security = info.GetAccessControl();   // extension method from System.IO.FileSystem.AccessControl
            security.AddAccessRule(new FileSystemAccessRule(new NTAccount(account), FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            info.SetAccessControl(security);
        }
        return file;
    }
}
