using System;
using System.IO;
using System.Linq;

namespace VailITNetInfo
{
    /// <summary>
    /// A one-line-per-run log, so a scheduled task that fails at 3 a.m. leaves a trace.
    /// Default: C:\ProgramData\VailITNetInfo\VailITNetInfo.log (kept under 1 MB).
    /// </summary>
    public static class Log
    {
        public static readonly string DefaultPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VailITNetInfo", "VailITNetInfo.log");

        private const long MaxSize = 1024 * 1024;

        static Log()
        {
            FilePath = DefaultPath;
        }

        /// <summary>The log file, or null for no log ("/log:none").</summary>
        public static string FilePath { get; set; }

        public static void Write(string message)
        {
            if (string.IsNullOrEmpty(FilePath))
                return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath)));
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxSize)
                {
                    var old = FilePath + ".old";
                    if (File.Exists(old))
                        File.Delete(old);
                    File.Move(FilePath, old);
                }

                var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Environment.UserName.PadRight(12) + "  ";
                var lines = message.Replace("\r\n", "\n").Split('\n')
                    .Select((line, i) => (i == 0 ? stamp : new string(' ', stamp.Length)) + line);
                File.AppendAllLines(FilePath, lines);
            }
            catch (Exception)
            {
                // Logging must never be the reason a run fails.
            }
        }
    }
}
