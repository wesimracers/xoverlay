using System.Text.Json;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>
/// The past sessions, one file each. They are read only when somebody wants to see them, newest first and in portions; who
/// was there and what became of the race is read when a session is opened, because it is most of the file. Lists are replaced as a whole.
/// </summary>
public sealed class HistoryStore(string folder, IWorker worker)
{
    private const int MostFiles = 2000, AtOnce = 50;
    private volatile SessionRecord[] _all = [];
    private volatile SessionRecord? _opened;
    private string _opening = "";
    /// <summary>What an earlier run of the app had noted of the session with this name. Only for jobs on the worker.</summary>
    private (string Id, SessionRecord? Earlier) _before = ("", null);
    private volatile bool _asked, _complete;
    private volatile int _version;

    /// <summary>Goes up whenever an entry is written.</summary>
    internal int Version => _version;

    /// <summary>False while more are being read.</summary>
    public bool IsComplete => _complete;

    /// <summary>Newest first, as <see cref="SessionRecord.Short"/>. The first call starts the reading.</summary>
    public IReadOnlyList<SessionRecord> All
    {
        get
        {
            if (!_asked)
            {
                _asked = true;
                worker.Run(() => ReadFrom(null));
            }
            return _all;
        }
    }

    /// <summary>The whole record. Null until it has been read: ask again a moment later.</summary>
    public SessionRecord? Open(string id)
    {
        if (_opened is { } opened && opened.Id == id) return opened;
        if (_opening != id)
        {
            _opening = id;
            worker.Run(() => _opened = Read(PathOf(id)) ?? new SessionRecord { Id = id });
        }
        return null;
    }

    /// <summary>The newest ones with everything in them, the newest first. Reads the files: only on the worker.</summary>
    internal IReadOnlyList<SessionRecord> NewestWhole(int count) => [.. Newest(count)];

    /// <summary>Keeps a session. When it is the same one as an earlier entry (the app was restarted), both become one.</summary>
    /// <param name="complete">Runs on the worker just before the file is written, for what is known only there.</param>
    public void Add(SessionRecord record, Func<SessionRecord, SessionRecord>? complete = null) => worker.Run(() =>
    {
        if (complete is not null) record = complete(record);
        // The first time it is stored in this run of the app: whatever is there was noted by an earlier one.
        if (_before.Id != record.Id) _before = (record.Id, Read(PathOf(record.Id)) ?? Newest(5).FirstOrDefault(known => known.IsAbout(record.Id, record.EventKey, record.SessionIndex) || known.Recordings.Intersect(record.Recordings).Any()));
        if (_before.Earlier is { } earlier) record = record.After(earlier);
        try
        {
            SafeFile.Write(PathOf(record.Id), ReadableJson.From(JsonSerializer.SerializeToUtf8Bytes(record, HistoryJson.Default.SessionRecord)), keepOld: false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("saving a session", error);
        }
        if (_opened?.Id == record.Id) _opened = record;
        _version++;
        _all = [.. _all.Where(known => known.Id != record.Id).Append(record.Short()).OrderByDescending(known => known.Id, StringComparer.Ordinal)];
    });

    public void Erase(string id) => worker.Run(() =>
    {
        _all = [.. _all.Where(known => known.Id != id)];
        if (_opened?.Id == id) _opened = null;
        if (_before.Earlier?.Id == id) _before.Earlier = null;
        RecordingFolder.TryDelete(PathOf(id));
    });

    public void EraseAll() => worker.Run(() =>
    {
        _all = [];
        _opened = null;
        _before.Earlier = null;
        foreach (var file in Files()) RecordingFolder.TryDelete(file);
    });

    // ---- worker ----

    private string PathOf(string id) => Path.Combine(folder, FileName.From(id) + ".json");

    /// <summary>Names begin with the date, so they are in order.</summary>
    private List<string> Files() => Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.json").OrderDescending(StringComparer.Ordinal)] : [];

    private IEnumerable<SessionRecord> Newest(int count) => Files().Take(count).Select(Read).OfType<SessionRecord>();

    /// <summary>Other work comes in between the portions.</summary>
    private void ReadFrom(string? last)
    {
        var files = Files();
        foreach (var old in files.Skip(MostFiles)) RecordingFolder.TryDelete(old);
        var next = files.Take(MostFiles).Where(file => last is null || string.CompareOrdinal(file, last) < 0).Take(AtOnce).ToList();
        var known = _all.Select(record => record.Id).ToHashSet();
        _all = [.. _all, .. next.Select(Read).OfType<SessionRecord>().Where(record => !known.Contains(record.Id)).Select(record => record.Short())];
        if (next.Count < AtOnce) _complete = true;
        else worker.Run(() => ReadFrom(next[^1]));
    }

    private static SessionRecord? Read(string path) => SafeFile.Read(path, bytes => JsonSerializer.Deserialize(bytes, HistoryJson.Default.SessionRecord));
}
