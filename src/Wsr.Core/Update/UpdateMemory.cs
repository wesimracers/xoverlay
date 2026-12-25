using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Update;

/// <summary>
/// What this Windows user's app remembers about versions. The old and the new version both read this file, so a field may be
/// added but never get another meaning.
/// </summary>
public sealed class UpdateMemory
{
    private const int FailuresAllowed = 2;
    private string _path = "";

    /// <summary>When the last answer came.</summary>
    public DateTimeOffset Looked;
    /// <summary>Date of the newest genuine list. Whoever shows an older one hides something.</summary>
    public DateTimeOffset Newest;
    /// <summary>That list as it came, seal included: after the next start the app still knows what it has found. Empty when it does not count any more.</summary>
    public byte[] List = [];
    /// <summary>A new version that has not proven itself yet.</summary>
    public Version? Trying;
    /// <summary>How often it was started without getting that far.</summary>
    public int Starts;
    /// <summary>Not offered again: it did not start here, or the driver went back from it.</summary>
    public Version? Unwanted;
    /// <summary>The reason for <see cref="Unwanted"/> is that it did not start.</summary>
    public bool DidNotStart;

    public static UpdateMemory Load(string folder)
    {
        var path = Path.Combine(folder, "versions.json");
        var memory = SafeFile.Read(path, bytes => JsonSerializer.Deserialize(bytes, UpdateJson.Default.UpdateMemory)) ?? new UpdateMemory();
        memory._path = path;
        return memory;
    }

    public void Save() => SafeFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(this, UpdateJson.Default.UpdateMemory), keepOld: false);

    /// <summary>The very first thing at every start. True when the running version is new here and has already failed twice: the previous one must come back.</summary>
    public bool FailsAgain(Version running)
    {
        var tried = Trying == running;
        if (tried && Starts >= FailuresAllowed) return true;
        // It runs after all, or something newer does: whoever installed that wanted it.
        var wanted = Unwanted is { } old && old <= running;
        if (Trying is null && !wanted) return false;
        // When another version runs than the one on trial, it has gone back, or somebody put another file here.
        (Trying, Starts) = tried ? (running, Starts + 1) : (null, 0);
        if (wanted) (Unwanted, DidNotStart) = (null, false);
        Save();
        return false;
    }

    /// <summary>The running version has worked for a while, or ended as it should. The one that is just leaving cannot say this about its successor.</summary>
    public void Proven(Version running)
    {
        if (Trying != running) return;
        (Trying, Starts) = (null, 0);
        Save();
    }

    /// <summary>To be saved before the files change places: if that is interrupted, <see cref="FailsAgain"/> notices.</summary>
    public void Tries(Version next)
    {
        (Trying, Starts) = (next, 0);
        Save();
    }

    public void GoesBack(Version from, bool didNotStart)
    {
        (Trying, Starts, Unwanted, DidNotStart) = (null, 0, from, didNotStart);
        Save();
    }
}
