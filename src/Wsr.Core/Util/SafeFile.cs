namespace Wsr.Core.Util;

/// <summary>Files that survive a crash or power cut: written beside the old one and swapped in, the last good version kept as ".bak".</summary>
public static class SafeFile
{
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
                Patiently(() => content = File.ReadAllBytes(candidate));
                if (read(content) is { } value) return value;
            }
            catch (Exception error)
            {
                Log.Error($"reading {Path.GetFileName(candidate)}", error);
            }
        }
        return null;
    }

    /// <summary>Tries again for half a second. A virus scanner, a backup or the app of another Windows user may have the file open for a moment.</summary>
    public static void Patiently(Action work)
    {
        for (var tries = 10; ; tries--)
        {
            try
            {
                work();
                return;
            }
            catch (Exception error) when (tries > 1 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
