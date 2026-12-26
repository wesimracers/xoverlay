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

    /// <summary>His settings, and how they were before the version on trial has seen them. Who shares them with others has them elsewhere, and they stay as they are.</summary>
    private string Settings => Path.Combine(Path.GetDirectoryName(_path)!, "settings.json");
    private string SettingsBefore => Settings + ".before";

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
        File.Delete(SettingsBefore);
    }

    /// <summary>It has fallen over or hangs, and needs no second try: the next question to <see cref="FailsAgain"/> is answered with yes.</summary>
    /// <returns>False when it is not on trial, and when it has given up before: then there is none to go back to.</returns>
    public bool GivesUp(Version running)
    {
        if (Trying != running || Starts >= FailuresAllowed) return false;
        Starts = FailuresAllowed;
        Save();
        return true;
    }

    /// <summary>To be saved before the files change places: if that is interrupted, <see cref="FailsAgain"/> notices.</summary>
    public void Tries(Version next)
    {
        if (File.Exists(Settings)) File.Copy(Settings, SettingsBefore, overwrite: true);
        else File.Delete(SettingsBefore);
        (Trying, Starts) = (next, 0);
        Save();
    }

    /// <param name="didNotStart">Then nobody has changed a setting with it, and whatever it has done to them is undone.</param>
    public void GoesBack(Version from, bool didNotStart)
    {
        try
        {
            if (didNotStart && File.Exists(SettingsBefore)) File.Move(SettingsBefore, Settings, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The program before comes back all the same.
            Log.Error("bringing back the settings", error);
        }
        (Trying, Starts, Unwanted, DidNotStart) = (null, 0, from, didNotStart);
        Save();
    }
}
