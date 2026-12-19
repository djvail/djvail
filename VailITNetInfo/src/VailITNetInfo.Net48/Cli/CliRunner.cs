using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using VailITNetInfo.Collection;
using VailITNetInfo.Reporting;
using VailITNetInfo.Scheduling;

namespace VailITNetInfo.Cli
{
    /// <summary>Runs one command-line request and returns the process exit code.</summary>
    public static class CliRunner
    {
        public const int Ok = 0, Failed = 1, BadArguments = 2, NeedsAdministrator = 5;

        public static int Run(Options o)
        {
            Log.FilePath = o.LogPath;

            if (o.Errors.Count > 0)
            {
                foreach (var error in o.Errors)
                    Console.Error.WriteLine(error);
                Console.Error.WriteLine("Use /? to list the options.");
                return BadArguments;
            }
            if (o.Help)
            {
                Console.WriteLine(HelpText.Text);
                return Ok;
            }
            if (o.Version)
            {
                Console.WriteLine("VailITNetInfo " + NetworkCollector.Version + " (" + NetworkCollector.Edition + " edition)");
                return Ok;
            }

            try
            {
                return o.Task == TaskAction.None ? SaveOrShow(o) : RunTask(o);
            }
            catch (Exception ex)
            {
                Log.Write("ERROR " + ex);
                Console.Error.WriteLine("Error: " + ex.Message);
                return ex is UnauthorizedAccessException ? NeedsAdministrator : Failed;
            }
        }

        private static int SaveOrShow(Options o)
        {
            var document = ReportDocument.Create(NetworkCollector.Collect());

            if (o.Save)
            {
                var result = ReportSaver.Save(document, o.SaveOptions, message =>
                {
                    Log.Write(message);
                    if (!o.Quiet)
                        Console.Error.WriteLine(message);
                });
                Log.Write(result.Summary());
                if (!o.Quiet)
                    Console.WriteLine(result.Summary());
            }

            if (o.Show)
                Console.Write(ReportWriters.Write(document, o.SaveOptions.Formats[0]));
            return Ok;
        }

        private static int RunTask(Options o)
        {
            var t = o.TaskOptions;
            CommandResult result;

            switch (o.Task)
            {
                case TaskAction.Create:
                case TaskAction.Xml:
                    var notes = new List<string>();
                    var exe = ScheduledTask.ExecutablePath;
                    var arguments = ScheduledTask.BuildRunArguments(o.SaveOptions, o.LogPath, notes);
                    var xml = ScheduledTask.BuildXml(t, exe, arguments);

                    if (o.Task == TaskAction.Xml)
                    {
                        if (string.IsNullOrWhiteSpace(t.XmlOutput))
                        {
                            Console.WriteLine(xml);
                        }
                        else
                        {
                            File.WriteAllText(t.XmlOutput, xml, Encoding.Unicode);
                            Console.WriteLine("Task definition written to " + Path.GetFullPath(t.XmlOutput));
                        }
                        return Ok;
                    }

                    if (t.NeedsAdministrator && !ScheduledTask.IsAdministrator())
                    {
                        Console.Error.WriteLine(
                            "Creating this task needs administrator rights. Open the command prompt with " +
                            "'Run as administrator', or use /runas:user without the startup schedule.");
                        return NeedsAdministrator;
                    }

                    var userFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!t.RunsAsCurrentUser && exe.StartsWith(userFolder, StringComparison.OrdinalIgnoreCase))
                        notes.Add("The task runs VailITNetInfo.exe from your user folder. Copy it to " +
                                  @"C:\Program Files\VailITNetInfo and create the task from there, so it keeps working.");
                    if (t.RunsAsSystem && o.SaveOptions.Path != null && o.SaveOptions.Path.StartsWith(@"\\"))
                        notes.Add(@"Running as SYSTEM, the task writes to the share as this computer's account (DOMAIN\" +
                                  Environment.MachineName + "$). Make sure that account may write there.");

                    result = ScheduledTask.Create(t, xml);
                    Console.WriteLine(result.Output);
                    if (result.ExitCode == 0)
                    {
                        Console.WriteLine();
                        Console.WriteLine("Task:     " + t.TaskName);
                        Console.WriteLine("Runs as:  " + (t.RunsAsCurrentUser ? "you, while signed in" : t.RunAs));
                        Console.WriteLine("When:     " + string.Join(", ", t.Triggers));
                        Console.WriteLine("Command:  \"" + exe + "\" " + arguments);
                    }
                    foreach (var note in notes)
                        Console.WriteLine("Note: " + note);
                    Log.Write("Task create '" + t.TaskName + "' -> exit " + result.ExitCode + ": \"" + exe + "\" " + arguments + "\n" + result.Output);
                    break;

                case TaskAction.Delete:
                    result = ScheduledTask.Delete(t.TaskName);
                    Console.WriteLine(result.Output);
                    Log.Write("Task delete '" + t.TaskName + "' -> exit " + result.ExitCode + "\n" + result.Output);
                    break;

                case TaskAction.Run:
                    result = ScheduledTask.Run(t.TaskName);
                    Console.WriteLine(result.Output);
                    break;

                default:
                    result = ScheduledTask.Query(t.TaskName);
                    Console.WriteLine(result.Output);
                    break;
            }

            // schtasks returns 1 for "access denied" as well; give it our own code for that.
            if (result.ExitCode != 0 && result.Output.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0)
                return NeedsAdministrator;
            return result.ExitCode == 0 ? Ok : Failed;
        }
    }
}
