using System.Text.Json;
using System.Text.Json.Serialization;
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
    /// <summary>A new version that has not proven itself yet, else empty.</summary>
    public string Trying = "";
    /// <summary>How often it was started without getting that far.</summary>
    public int Starts;
    /// <summary>The version that lies beside the program, empty = none.</summary>
    public string Previous = "";
    /// <summary>Not offered again: it did not start here, or the driver went back from it.</summary>
    public string Unwanted = "";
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
    public bool FailsAgain(string running)
    {
        if (Trying.Length == 0) return false;
        // Another version runs than the one on trial: it has gone back, or somebody put another file here.
        if (Trying != running) (Trying, Starts) = ("", 0);
        else if (Starts >= FailuresAllowed) return true;
        else Starts++;
        Save();
        return false;
    }

    /// <summary>The running version has worked for a while, or ended as it should. The one that is just leaving cannot say this about its successor.</summary>
    public void Proven(string running)
    {
        if (Trying != running) return;
        (Trying, Starts) = ("", 0);
        Save();
    }

    /// <summary>To be saved before the files change places: if that is interrupted, <see cref="FailsAgain"/> notices.</summary>
    public void Goes(string from, string to)
    {
        (Trying, Starts, Previous, Unwanted, DidNotStart) = (to, 0, from, "", false);
        Save();
    }

    /// <param name="didNotStart">Then the file of that version is of no use and is not kept.</param>
    public void GoesBack(string from, bool didNotStart)
    {
        (Trying, Starts, Previous, Unwanted, DidNotStart) = ("", 0, didNotStart ? "" : from, from, didNotStart);
        Save();
    }

    [JsonIgnore]
    public Version? UnwantedVersion => Version.TryParse(Unwanted, out var version) ? version : null;
}
