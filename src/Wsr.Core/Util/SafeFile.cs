namespace Wsr.Core.Util;

/// <summary>Files that survive a crash or power cut: written beside the old one and swapped in, the last good version kept as ".bak".</summary>
public static class SafeFile
{
    /// <summary>Milliseconds.</summary>
    private const int Patience = 2000, SecondChance = 50, Remembers = 3000;
    /// <summary>
    /// When this thread has last waited in vain for a file to read. A folder that refuses one file mostly refuses all of them, and a start that
    /// waited so long for each would take a minute.
    /// </summary>
    [ThreadStatic] private static long _refused;

    /// <param name="keepOld">False when an old version does harm: a login that was already renewed, or a text the user has deleted.</param>
    public static void Write(string path, ReadOnlySpan<byte> content, bool keepOld = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fresh = path + ".new";
        using (var file = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }
        Patiently(() =>
        {
            if (keepOld && File.Exists(path)) File.Replace(fresh, path, path + ".bak", ignoreMetadataErrors: true);
            else File.Move(fresh, path, overwrite: true);
        });
    }

    /// <summary>Reads the file, or its last good version when <paramref name="read"/> cannot make sense of it. Null when neither works.</summary>
    public static T? Read<T>(string path, Func<byte[], T?> read) where T : class
    {
        foreach (var candidate in (ReadOnlySpan<string>)[path, path + ".bak"])
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                byte[] content = [];
                Patiently(() => content = File.ReadAllBytes(candidate), Environment.TickCount64 - _refused < Remembers ? SecondChance : Patience);
                _refused = 0;
                // Some editors put a mark in front of the text. It belongs to nobody.
                if (content is [0xEF, 0xBB, 0xBF, ..]) content = content[3..];
                if (read(content) is { } value) return value;
            }
            catch (Exception error)
            {
                if (error is IOException or UnauthorizedAccessException) _refused = Environment.TickCount64;
                Log.Error($"reading {Path.GetFileName(candidate)}", error);
            }
        }
        return null;
    }

    /// <summary>When the file was written, <see cref="NoFile"/> when there is none. Null when Windows refuses to tell.</summary>
    public static DateTime? WrittenAt(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static readonly DateTime NoFile = DateTime.FromFileTimeUtc(0);

    /// <summary>Bytes that are free for this folder, which need not be there yet.</summary>
    public static long FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return long.MaxValue;       // a network folder has no drive to ask
        }
    }

    /// <summary>There was no room on the drive.</summary>
    public static bool IsFull(Exception error) => (error.HResult & 0xFFFF) is 0x70 or 0x27 or 28;

    /// <summary>Tries again for two seconds. A virus scanner, a backup or the app of another Windows user may have the file open just now.</summary>
    public static void Patiently(Action work, int milliseconds = Patience)
    {
        for (var started = Environment.TickCount64; ;)
        {
            try
            {
                work();
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && Environment.TickCount64 - started < milliseconds)
            {
                Thread.Sleep(50);
            }
        }
    }
}
