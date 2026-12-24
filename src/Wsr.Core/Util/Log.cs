using System.Collections.Concurrent;

namespace Wsr.Core.Util;

/// <summary>
/// The app's diary: one line per event, newest file at most 1 MB, five files kept. Writing happens on a background thread
/// and can never fail loudly. Never write keys, names of people, ids, chat or anything typed by the user.
/// </summary>
public static class Log
{
    private const int MaxBytes = 1_000_000, Files = 5, RepeatSeconds = 60;
    private static readonly BlockingCollection<string> Queue = new(1000);
    private static readonly ConcurrentDictionary<string, long> LastTime = new();
    private static string? _folder;
    private static Thread? _writer;

    public static event Action<string>? Written;

    /// <summary>An error is about to be written down. On the thread that had it.</summary>
    public static event Action<Exception>? Failed;

    public static void Open(string folder)
    {
        if (_folder is not null) return;
        _folder = folder;
        _writer = new Thread(Write) { IsBackground = true, Name = "log" };
        // Only now: on a busy PC starting a thread of the lowest priority takes seconds.
        _writer.Start();
        _writer.Priority = ThreadPriority.Lowest;
    }

    public static void Info(string text) => Add("info ", text);

    public static void Warn(string text) => Add("warn ", text);

    /// <summary>An error with its place in the code. The same error is written at most once a minute.</summary>
    public static void Error(string where, Exception error)
    {
        var text = $"{where}: {error.GetType().Name}: {Clean(error.Message)}";
        var now = Environment.TickCount64;
        if (LastTime.TryGetValue(text, out var last) && now - last < RepeatSeconds * 1000) return;
        if (LastTime.Count > 500) LastTime.Clear();
        LastTime[text] = now;
        Failed?.Invoke(error);
        Add("error", $"{text}\n{error.StackTrace}");
    }

    /// <summary>Error messages of Windows and .NET like to contain folders with the user's name in them, or that of another user of this PC.</summary>
    public static string Clean(string text)
    {
        const string users = @"\Users\";
        for (var at = text.IndexOf(users, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(users, at + users.Length, StringComparison.OrdinalIgnoreCase))
        {
            // Without another folder behind it nobody knows where the name ends, so the rest of the line goes too.
            var name = at + users.Length;
            var end = text.AsSpan(name).IndexOfAny('\\', '\n');
            text = string.Concat(text.AsSpan(0, name), "~", end < 0 ? "" : text.AsSpan(name + end));
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 3 ? text.Replace(home, "~", StringComparison.OrdinalIgnoreCase) : text;
    }

    /// <summary>Waits until everything is in the file. For a crash and for the end of the app.</summary>
    public static void Flush(int milliseconds = 1000)
    {
        var until = Environment.TickCount64 + milliseconds;
        // Now somebody waits for it.
        if (_writer is { } writer) writer.Priority = ThreadPriority.Normal;
        while (_open > 0 && Environment.TickCount64 < until) Thread.Sleep(5);
    }

    private static int _open;

    private static void Add(string level, string text)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {text}";
        Written?.Invoke(line);
        if (Queue.TryAdd(line)) Interlocked.Increment(ref _open);
    }

    private static void Write()
    {
        foreach (var line in Queue.GetConsumingEnumerable())
        {
            try
            {
                Directory.CreateDirectory(_folder!);
                var path = Path.Combine(_folder!, "wesimracers.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) Roll(path);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(1000);
            }
            finally
            {
                Interlocked.Decrement(ref _open);
            }
        }
    }

    private static void Roll(string path)
    {
        for (var i = Files - 1; i > 0; i--)
        {
            var from = i == 1 ? path : $"{path}.{i - 1}";
            if (File.Exists(from)) File.Move(from, $"{path}.{i}", overwrite: true);
        }
    }
}
