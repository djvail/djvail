namespace VailITNetInfo;

/// <summary>
/// A one-line-per-run log, so a scheduled task that fails at 3 a.m. leaves a trace.
/// Default: C:\ProgramData\VailITNetInfo\VailITNetInfo.log (kept under 1 MB).
/// </summary>
public static class Log
{
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VailITNetInfo", "VailITNetInfo.log");

    /// <summary>The log file, or null for no log ("/log:none").</summary>
    public static string? FilePath { get; set; } = DefaultPath;

    private const long MaxSize = 1024 * 1024;

    public static void Write(string message)
    {
        if (string.IsNullOrEmpty(FilePath))
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            var file = new FileInfo(FilePath);
            if (file.Exists && file.Length > MaxSize)
                File.Move(FilePath, FilePath + ".old", overwrite: true);

            var lines = message.ReplaceLineEndings("\n").Split('\n')
                .Select((line, i) => i == 0
                    ? $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {Environment.UserName,-12}  {line}"
                    : $"                     {"",-12}  {line}");
            File.AppendAllLines(FilePath, lines);
        }
        catch (Exception)
        {
            // Logging must never be the reason a run fails.
        }
    }
}
