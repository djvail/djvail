using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution
{
    /// <summary>Runs the batch or PowerShell part of a job.</summary>
    public static class ScriptRunner
    {
        public static async Task<StepResult> RunAsync(ScriptStep step, RunAsAccount runAs, string workFolder,
            Action<string> onLine, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            string tempFile = null;
            try
            {
                string path = (step.Path ?? "").Trim().Trim('"');
                if (path.Length == 0)
                {
                    tempFile = WriteInlineScript(step, runAs, workFolder);
                    path = tempFile;
                }
                else if (!path.StartsWith(@"\\", StringComparison.Ordinal) && !File.Exists(path))
                {
                    return Fail("Script not found: " + path, onLine, sw);
                }

                string exe, args;
                BuildCommand(step.Type, path, step.Arguments, out exe, out args);
                string workingDir = ChooseWorkingDirectory(step, path, tempFile != null);
                onLine("> " + exe + " " + args);
                onLine("  (working folder " + workingDir + ", as " + runAs + ")");

                var timeout = step.TimeoutMinutes > 0 ? TimeSpan.FromMinutes(step.TimeoutMinutes) : TimeSpan.Zero;
                var outcome = await ProcessLauncher.RunAsync(exe, args, workingDir, runAs, timeout, onLine, ct).ConfigureAwait(false);

                bool ok = !outcome.TimedOut && outcome.ExitCode == 0;
                string message = outcome.TimedOut ? "timed out" : "exit code " + outcome.ExitCode;
                return new StepResult("Script", ok, outcome.ExitCode, message, sw.Elapsed);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                return Fail(ex.GetType().Name + ": " + ex.Message, onLine, sw);
            }
            finally
            {
                if (tempFile != null)
                {
                    try { File.Delete(tempFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static StepResult Fail(string message, Action<string> onLine, Stopwatch sw)
        {
            onLine("ERROR: " + message);
            return new StepResult("Script", false, null, message, sw.Elapsed);
        }

        public static void BuildCommand(ScriptType type, string scriptPath, string arguments, out string exe, out string args)
        {
            string extra = string.IsNullOrWhiteSpace(arguments) ? "" : " " + arguments.Trim();
            const string psSwitches = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass";
            switch (type)
            {
                case ScriptType.Batch:
                    exe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                    args = "/d /c \"\"" + scriptPath + "\"" + extra + "\"";
                    break;
                case ScriptType.PowerShell:
                    exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
                    args = psSwitches + " -File \"" + scriptPath + "\"" + extra;
                    break;
                case ScriptType.PowerShellCore:
                    exe = FindPwsh();
                    args = psSwitches + " -File \"" + scriptPath + "\"" + extra;
                    break;
                default:
                    throw new InvalidOperationException("No script type is set.");
            }
        }

        private static string FindPwsh()
        {
            string candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
            return File.Exists(candidate) ? candidate : "pwsh.exe";
        }

        private static string ChooseWorkingDirectory(ScriptStep step, string path, bool inline)
        {
            if (!string.IsNullOrWhiteSpace(step.WorkingDirectory)) return step.WorkingDirectory.Trim();
            if (inline || path.StartsWith(@"\\", StringComparison.Ordinal)) return Environment.SystemDirectory;
            return Path.GetDirectoryName(path) ?? Environment.SystemDirectory;
        }

        /// <summary>Writes an inline script to a temporary file the Run-As user is allowed to read.</summary>
        private static string WriteInlineScript(ScriptStep step, RunAsAccount runAs, string workFolder)
        {
            Directory.CreateDirectory(workFolder);
            string ext = step.Type == ScriptType.Batch ? ".cmd" : ".ps1";
            string file = Path.Combine(workFolder, "inline-" + Guid.NewGuid().ToString("N") + ext);
            Encoding encoding = step.Type == ScriptType.Batch ? ProcessLauncher.ConsoleEncoding : new UTF8Encoding(true);
            // No string.ReplaceLineEndings in .NET Framework.
            string text = (step.Inline ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
            File.WriteAllText(file, text, encoding);

            if (runAs.IsSet)
            {
                string domain, user;
                runAs.Resolve(out domain, out user);
                string account = domain == null ? user : domain == "." ? Environment.MachineName + "\\" + user : domain + "\\" + user;
                FileSecurity security = File.GetAccessControl(file);   // .NET Framework: static File methods
                security.AddAccessRule(new FileSystemAccessRule(new NTAccount(account), FileSystemRights.ReadAndExecute, AccessControlType.Allow));
                File.SetAccessControl(file, security);
            }
            return file;
        }
    }
}
