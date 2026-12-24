using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>What is known about one car on one track. Names of folders, "all-tracks" and "all-cars" where a topic is not about a single one.</summary>
public sealed record KnownPlace(string Track, string Car, int Files);

/// <summary>
/// The knowledge folder: game / track / car / topic.json, one line per fact. All files are read once on the worker at the
/// start and stay in memory; only what somebody asks for before that is read at once, and what another Windows user of the
/// same folder has written since. Saving happens on the worker. Any thread may call it.
/// A file that cannot be read or comes from a newer version stays exactly as it is, and nothing new is saved in its place.
/// </summary>
public sealed class KnowledgeStore : IKnowledge
{
    private const int LargestFile = 1 << 20;
    private const string AnyTrack = "all-tracks", AnyCar = "all-cars", Ending = ".json";
    private readonly string _folder;
    private readonly IWorker _worker;
    private readonly int _mostFiles;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private volatile bool _read, _learning = true;

    /// <param name="mostFiles">When there are more, those that have not been written for the longest time are deleted at the start.</param>
    public KnowledgeStore(string folder, IWorker worker, int mostFiles = 2000)
    {
        (_folder, _worker, _mostFiles) = (folder, worker, mostFiles);
        worker.Run(ReadAll);
    }

    private enum State : byte
    {
        Open,
        /// <summary>Erased. Saving waits until somebody has loaded the document again: what is in the race state now is older than the erasing.</summary>
        Closed,
        /// <summary>Damaged or from a newer version.</summary>
        LeftAlone,
    }

    /// <summary>One document: as text from the disk, or as an object that is on its way there. Never changed, only replaced.</summary>
    private sealed record Entry(byte[]? Json, KnowledgeDocument? Fresh, State State)
    {
        /// <summary>When the file was written that it knows.</summary>
        public DateTime Written { get; init; } = NoFile;

        public bool Exists => Json is not null || Fresh is not null || State == State.LeftAlone;
    }

    /// <summary>What Windows says about a file that does not exist.</summary>
    private static readonly DateTime NoFile = DateTime.FromFileTimeUtc(0);
    private static readonly Entry Nothing = new(null, null, State.Open);

    /// <summary>False: nothing new is kept. What was learned before stays and is used.</summary>
    public bool Learning
    {
        get => _learning;
        set => _learning = value;
    }

    /// <summary>Files that could not be read or come from a newer version. They can only be erased.</summary>
    public int LeftAlone => _entries.Count(entry => entry.Value.State == State.LeftAlone);

    public IReadOnlyList<KnownPlace> Places
    {
        get
        {
            var files = new Dictionary<(string Track, string Car), int>();
            foreach (var (path, entry) in _entries)
                if (entry.Exists && path.Split('/') is [_, var track, var car, _]) files[(track, car)] = files.GetValueOrDefault((track, car)) + 1;
            return [.. files.Select(place => new KnownPlace(place.Key.Track, place.Key.Car, place.Value))];
        }
    }

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        var path = PathOf(key);
        LookAgain(path);
        var entry = Find(path);
        if (entry.Fresh is not null) return entry.Fresh as T;
        if (entry.Json is null)
        {
            if (entry.State != State.LeftAlone) _entries[path] = entry with { State = State.Open };
            return null;
        }
        var document = Read(entry.Json, type);
        _entries[path] = entry with { State = document is null ? State.LeftAlone : State.Open };
        if (document is null) Log.Warn($"knowledge: {key.Topic} could not be read or is newer than this app, it is left alone");
        return document;
    }

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        if ((type.Options.NumberHandling & JsonNumberHandling.AllowNamedFloatingPointLiterals) == 0)
            throw new ArgumentException($"The JSON context of {typeof(T).Name} needs NumberHandling = AllowNamedFloatingPointLiterals: unknown numbers are NaN.", nameof(type));
        if (!_learning) return;
        var path = PathOf(key);
        // Saved without having been loaded: look at what is there first, it may be from a newer version.
        if (Find(path) is { Json: not null, State: State.Open }) Load(key, type);
        if (Find(path) is not { State: State.Open } before) return;
        var fresh = before with { Json = null, Fresh = document with { SavedAt = DateTimeOffset.Now, Format = document.Understands } };
        _entries[path] = fresh;
        _worker.Run(() => Write(path, fresh, type));
    }

    /// <summary>
    /// Forgets for good. Empty = any; the names are those of <see cref="Places"/>. A race state that still remembers cannot
    /// bring it back: what it wants to save is refused until it has loaded again, that is until the next session.
    /// </summary>
    public void Erase(string track = "", string car = "")
    {
        foreach (var (path, entry) in _entries)
            if (Fits(path)) _entries[path] = entry with { Json = null, Fresh = null, State = State.Closed };
        _worker.Run(() =>
        {
            // The files may have been read only after the lines above.
            foreach (var (path, entry) in _entries)
                if (entry.Json is not null && Fits(path)) _entries[path] = entry with { Json = null, State = State.Closed };
            if (!Directory.Exists(_folder)) return;
            foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).ToList())
                if (Fits(PathIn(file))) TryTo("erasing knowledge", () => File.Delete(file));
            foreach (var folder in Directory.EnumerateDirectories(_folder, "*", SearchOption.AllDirectories).OrderByDescending(folder => folder.Length).ToList())
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) TryTo("erasing knowledge", () => Directory.Delete(folder));
        });

        bool Fits(string path) => path.Split('/') is [_, var ofTrack, var ofCar, _] && (track.Length == 0 || track == ofTrack) && (car.Length == 0 || car == ofCar);
    }

    private static string PathOf(KnowledgeKey key) =>
        $"{key.Sim.ToString().ToLowerInvariant()}/{(key.Track.Length == 0 ? AnyTrack : FileName.Unique(key.Track))}/{(key.Car.Length == 0 ? AnyCar : FileName.Unique(key.Car))}/{FileName.From(key.Topic)}{Ending}";

    private Entry Find(string path) => _entries.TryGetValue(path, out var known) ? known : _read ? Nothing : _entries.GetOrAdd(path, FromDisk);

    /// <summary>Another Windows user of the folder may have driven here since, with his own copy of the app: what he has learned must not be overwritten with less.</summary>
    private void LookAgain(string path)
    {
        if (!_entries.TryGetValue(path, out var known))
        {
            if (_read) _entries.TryAdd(path, FromDisk(path));
        }
        // What is on its way to the disk, or was erased just now, is newer than anything there.
        else if (known is { Fresh: null, State: not State.Closed } && WrittenAt(path) is { } written && written != known.Written) _entries.TryUpdate(path, FromDisk(path), known);
    }

    /// <summary>Null when Windows does not tell: then nothing is known to be new.</summary>
    private DateTime? WrittenAt(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(Path.Combine(_folder, path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private Entry FromDisk(string path)
    {
        var (file, written) = (Path.Combine(_folder, path), WrittenAt(path));
        var json = SafeFile.Read(file, bytes => bytes.Length <= LargestFile && IsWhole(bytes) ? bytes : null);
        return json is null && !File.Exists(file) ? Nothing : new Entry(json, null, json is null ? State.LeftAlone : State.Open) { Written = written ?? NoFile };
    }

    private static T? Read<T>(byte[] json, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        try
        {
            return JsonSerializer.Deserialize(json, type) is { } document && document.Format <= document.Understands ? document : null;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or FormatException)
        {
            return null;
        }
    }

    private string PathIn(string file) => Path.GetRelativePath(_folder, file).Replace('\\', '/');

    // ---- worker ----

    private void Write<T>(string path, Entry fresh, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        // Erased or saved again in the meantime.
        if (!_entries.TryGetValue(path, out var now) || !ReferenceEquals(now, fresh)) return;
        var json = ReadableJson.From(JsonSerializer.SerializeToUtf8Bytes((T)fresh.Fresh!, type));
        TryTo("saving knowledge", () => SafeFile.Write(Path.Combine(_folder, path), json));
        // When the disk has refused, the file is as old as before, and what we know is newer.
        _entries.TryUpdate(path, new Entry(json, null, State.Open) { Written = WrittenAt(path) ?? NoFile }, fresh);
    }

    private static void TryTo(string what, Action step)
    {
        try
        {
            step();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error(what, error);
        }
    }

    private void ReadAll() => TryTo("reading knowledge", () =>
    {
        if (Directory.Exists(_folder))
        {
            var files = new DirectoryInfo(_folder).EnumerateFiles("*" + Ending, SearchOption.AllDirectories).Where(file => PathIn(file.FullName).Split('/').Length == 4).OrderByDescending(file => file.LastWriteTimeUtc).ToList();
            foreach (var file in files.Skip(_mostFiles))
            {
                File.Delete(file.FullName);
                File.Delete(file.FullName + ".bak");
            }
            foreach (var file in files.Take(_mostFiles)) Find(PathIn(file.FullName));
            if (LeftAlone > 0) Log.Warn($"knowledge: {LeftAlone} files could not be read, they are left alone");
        }
        // Not after an error: then every document is looked for on the disk when somebody asks for it, so that nothing is taken for missing and overwritten.
        _read = true;
    });

    /// <summary>One complete JSON object, whatever is in it.</summary>
    private static bool IsWhole(byte[] json)
    {
        var reader = new Utf8JsonReader(json);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            reader.Skip();
            return !reader.Read();
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
