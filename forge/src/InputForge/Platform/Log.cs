using System.Globalization;

namespace InputForge.Platform;

/// <summary>
/// Small bounded log file (inputforge.log, rotated to .old at 1 MB). Never throws.
/// Never logs keystrokes or typed text: only lifecycle, device and error events.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static string? _path;

    public static string? FilePath => _path;

    public static void Init(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _path = Path.Combine(directory, "inputforge.log");
        }
        catch
        {
            _path = null;
        }
    }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex is null ? msg : $"{msg}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string msg)
    {
        var path = _path;
        if (path is null) return;
        try
        {
            var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level}] {msg}{Environment.NewLine}";
            lock (Gate)
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    var old = path + ".old";
                    File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // Logging must never affect the app.
        }
    }
}
