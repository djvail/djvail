namespace VailITTopUsage;

/// <summary>
/// A tiny text-file log: &lt;DataFolder&gt;\Logs\VailITTopUsage.log. When it reaches 1 MB it is renamed
/// to .old.log and a new one is started, so it can never grow beyond 2 MB.
/// Deliberately not a logging framework: this keeps the app small and quick to start.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly Lock Gate = new();
    private static string? _file;

    public static void Initialize(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _file = Path.Combine(folder, "VailITTopUsage.log");
        }
        catch { _file = null; }
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        string? file = _file;
        if (file is null) return;
        lock (Gate)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(file, Path.ChangeExtension(file, ".old.log"), overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
            catch
            {
                // Logging must never stop the app.
            }
        }
    }
}
