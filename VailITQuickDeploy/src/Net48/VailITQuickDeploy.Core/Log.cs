using System;
using System.IO;

namespace VailITQuickDeploy.Core
{
    /// <summary>
    /// A tiny thread-safe file logger: one file per day in the logs folder, kept for 30 days.
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new object();   // .NET Framework: lock on any private object
        private static string _folder;

        /// <summary>Also echo log lines to the console (used by the command line).</summary>
        public static bool EchoToConsole { get; set; }

        public static void Initialize(string folder)
        {
            _folder = folder;
            Directory.CreateDirectory(folder);
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.log"))
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-30)) File.Delete(file);
                var runs = Path.Combine(folder, "runs");
                if (Directory.Exists(runs))
                    foreach (var file in Directory.EnumerateFiles(runs, "*.log"))
                        if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-30)) File.Delete(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void Info(string message) { Write("INFO ", message); }
        public static void Warn(string message) { Write("WARN ", message); }

        public static void Error(string message, Exception ex = null)
        {
            Write("ERROR", ex == null ? message : message + ": " + ex.GetType().Name + ": " + ex.Message);
        }

        private static void Write(string level, string message)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + level + " " + message;
            lock (Gate)
            {
                if (EchoToConsole) Console.WriteLine(line);
                if (_folder == null) return;
                try { File.AppendAllText(Path.Combine(_folder, DateTime.Now.ToString("yyyy-MM-dd") + ".log"), line + Environment.NewLine); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
