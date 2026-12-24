using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>What is known about one car on one track. Names of folders, "all-tracks" and "all-cars" where a topic is not about a single one.</summary>
public sealed record KnownPlace(string Game, string Track, string Car, int Files);

/// <summary>
/// The knowledge folder: game / track / car / topic.json, one line per fact. All files are read once at the start and stay
/// in memory, so loading never touches the disk; saving happens on the worker. Any thread may call it.
/// A file that cannot be read or comes from a newer version stays exactly as it is, and nothing new is saved in its place.
/// </summary>
public sealed class KnowledgeStore : IKnowledge
{
    private const int MostFiles = 2000, LargestFile = 1 << 20;
    private const string AnyTrack = "all-tracks", AnyCar = "all-cars", Ending = ".json";
    private readonly string _folder;
    private readonly IWorker _worker;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private volatile bool _read;

    public KnowledgeStore(string folder, IWorker worker)
    {
        (_folder, _worker) = (folder, worker);
        worker.Run(ReadAll);
    }

    private enum State : byte
    {
        Open,
        /// <summary>Saving waits until somebody has loaded the document again: what is in the race state now is older than the erasing, or was learned without what lies on the disk.</summary>
        Closed,
        /// <summary>Damaged or from a newer version.</summary>
        LeftAlone,
    }

    /// <summary>One document: as text from the disk, or as an object that is on its way there. Never changed, only replaced.</summary>
    private sealed record Entry(byte[]? Json, KnowledgeDocument? Fresh, State State)
    {
        public bool Exists => Json is not null || Fresh is not null || State == State.LeftAlone;
    }

    private static readonly Entry Nothing = new(null, null, State.Open);

    /// <summary>Files that could not be read or come from a newer version. They can only be erased.</summary>
    public int LeftAlone => _entries.Count(entry => entry.Value.State == State.LeftAlone);

    public IReadOnlyList<KnownPlace> Places =>
    [
        .. _entries.Where(entry => entry.Value.Exists).Select(entry => entry.Key.Split('/')).Where(parts => parts.Length == 4)
            .GroupBy(parts => (parts[0], parts[1], parts[2])).Select(place => new KnownPlace(place.Key.Item1, place.Key.Item2, place.Key.Item3, place.Count())),
    ];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        var path = PathOf(key);
        var entry = _entries.GetValueOrDefault(path, Nothing);
        if (entry.Fresh is not null) return entry.Fresh as T;
        if (entry.Json is null)
        {
            // Too early: the files are still being read. What this session learns must not replace what lies there.
            if (entry.State != State.LeftAlone) _entries[path] = _read ? Nothing : Nothing with { State = State.Closed };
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
        var path = PathOf(key);
        // Saved without having been loaded: look at what is there first, it may be from a newer version.
        if (_entries.TryGetValue(path, out var known) && known is { Json: not null, State: State.Open }) Load(key, type);
        if (_entries.GetValueOrDefault(path, Nothing).State != State.Open) return;
        var fresh = new Entry(null, document with { SavedAt = DateTimeOffset.Now, Format = document.Understands }, State.Open);
        _entries[path] = fresh;
        _worker.Run(() => Write(path, fresh, type));
    }

    /// <summary>
    /// Forgets for good. Empty = any; the names are those of <see cref="Places"/>. A race state that still remembers cannot
    /// bring it back: what it wants to save is refused until it has loaded again, that is until the next session.
    /// </summary>
    public void Erase(string game = "", string track = "", string car = "")
    {
        foreach (var path in _entries.Keys)
            if (Fits(path)) _entries[path] = Nothing with { State = State.Closed };
        _worker.Run(() =>
        {
            // The files may have been read only after the lines above.
            foreach (var (path, entry) in _entries)
                if (entry.Json is not null && Fits(path)) _entries[path] = Nothing with { State = State.Closed };
            if (!Directory.Exists(_folder)) return;
            foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).ToList())
                if (Fits(PathIn(file))) TryTo("erasing knowledge", () => File.Delete(file));
            foreach (var folder in Directory.EnumerateDirectories(_folder, "*", SearchOption.AllDirectories).OrderByDescending(folder => folder.Length).ToList())
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) TryTo("erasing knowledge", () => Directory.Delete(folder));
        });

        bool Fits(string path) => path.Split('/') is [var ofGame, var ofTrack, var ofCar, _] && (game.Length == 0 || game == ofGame) && (track.Length == 0 || track == ofTrack) && (car.Length == 0 || car == ofCar);
    }

    /// <summary>The folder of a game. Those of tracks and cars are made with <see cref="FileName.Unique"/>.</summary>
    public static string FolderOf(Sim game) => game.ToString().ToLowerInvariant();

    private static string PathOf(KnowledgeKey key) =>
        $"{FolderOf(key.Sim)}/{(key.Track.Length == 0 ? AnyTrack : FileName.Unique(key.Track))}/{(key.Car.Length == 0 ? AnyCar : FileName.Unique(key.Car))}/{FileName.From(key.Topic)}{Ending}";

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
        var json = Readable(JsonSerializer.SerializeToUtf8Bytes((T)fresh.Fresh!, type));
        TryTo("saving knowledge", () => SafeFile.Write(Path.Combine(_folder, path), json));
        _entries.TryUpdate(path, new Entry(json, null, State.Open), fresh);
    }

    /// <summary>One line per fact, and one per entry of a list.</summary>
    private static byte[] Readable(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        var text = new StringBuilder("{");
        foreach (var fact in document.RootElement.EnumerateObject())
        {
            text.Append(text.Length > 1 ? ",\n  \"" : "\n  \"").Append(JsonEncodedText.Encode(fact.Name)).Append("\": ");
            if (fact.Value.ValueKind == JsonValueKind.Array && fact.Value.GetArrayLength() > 0 && fact.Value[0].ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                text.Append("[\n    ").AppendJoin(",\n    ", fact.Value.EnumerateArray().Select(entry => entry.GetRawText())).Append("\n  ]");
            else text.Append(fact.Value.GetRawText());
        }
        return Encoding.UTF8.GetBytes(text.Append("\n}\n").ToString());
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

    private void ReadAll()
    {
        TryTo("reading knowledge", () =>
        {
            if (!Directory.Exists(_folder)) return;
            var files = new DirectoryInfo(_folder).EnumerateFiles("*" + Ending, SearchOption.AllDirectories).OrderByDescending(file => file.LastWriteTimeUtc).ToList();
            foreach (var file in files.Skip(MostFiles))
            {
                File.Delete(file.FullName);
                File.Delete(file.FullName + ".bak");
            }
            foreach (var file in files.Take(MostFiles))
            {
                var json = file.Length > LargestFile ? null : SafeFile.Read(file.FullName, bytes => IsWhole(bytes) ? bytes : null);
                // Somebody may have asked for it already and got nothing.
                _entries.AddOrUpdate(PathIn(file.FullName), _ => new Entry(json, null, json is null ? State.LeftAlone : State.Open),
                    (_, asked) => asked.State == State.Closed ? new Entry(json, null, json is null ? State.LeftAlone : State.Closed) : asked);
            }
            if (LeftAlone > 0) Log.Warn($"knowledge: {LeftAlone} files could not be read, they are left alone");
        });
        _read = true;
    }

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
