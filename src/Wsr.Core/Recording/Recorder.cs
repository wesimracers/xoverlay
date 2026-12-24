using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <param name="File">Name of the file that is being written, empty when none is.</param>
/// <param name="Problem">Why nothing is written although it should be, in plain words. Empty = all is well.</param>
public sealed record RecorderStatus(string File, long Bytes, string Problem)
{
    public static readonly RecorderStatus Idle = new("", 0, "");
}

/// <summary>
/// Keeps what the game said. The last two minutes are always in memory, for reports and marks; with recording on, everything
/// also goes into one file per session.
/// The race thread only copies numbers into a block (<see cref="Before"/>, <see cref="After"/>). Every five seconds the block
/// goes to the worker, which packs and writes it. What the worker owns is touched by its jobs only, so nothing is locked.
/// </summary>
public sealed class Recorder(string folder, IWorker worker) : IDisposable
{
    private const double BlackBoxSeconds = 120;
    /// <summary>When the worker is busy that long (half a minute), new frames are left out.</summary>
    private const int MostPieces = 6;
    private const long LeastFree = 1L << 30;

    // ---- race thread ----
    private readonly ConcurrentQueue<Piece> _free = new();
    private Piece? _piece;
    private int _pieces;
    private long _number, _seenEvent, _running;
    private RaceInfo _info = RaceInfo.Empty;
    private RaceInputs? _inputs;
    /// <summary>What the driver's button said for the running session, null = as in the settings.</summary>
    private bool? _byHand;
    private volatile bool _on;

    // ---- worker ----
    private readonly NumberBuffer _numbers = new();
    private readonly List<string> _files = [];
    private List<Part> _parts = [];
    /// <summary>So many of them are in the file already.</summary>
    private int _written;
    private long _session;
    private DateTimeOffset _startedAt;
    private string _name = "";
    private int _blocks;
    private bool _marked, _failed;
    private FileStream? _file;
    private long _mostBytes = long.MaxValue;
    private volatile RecorderStatus _status = RecorderStatus.Idle;

    public string Folder => folder;
    public RecorderStatus Status => _status;
    /// <summary>Names of the recordings of this session, none when it is not the newest one: more than one when the driver stopped and started it. Only for jobs on the worker.</summary>
    internal IReadOnlyList<string> FilesOf(long session) => session == _session ? _files : [];

    /// <summary>The driver's settings. Any thread. A recording that has stopped for want of room gets another try.</summary>
    public void Set(bool on, long mostBytes)
    {
        _on = on;
        worker.Run(() => (_mostBytes, _failed) = (mostBytes, false));
    }

    // ---- race thread ----

    /// <summary>
    /// Takes a frame in, just before the race state gets it, and rounds its numbers to what is stored: then a replay gives
    /// the race state exactly the same numbers. No allocation, a few microseconds.
    /// </summary>
    public void Before(RaceState race, Frame frame, RaceInfo info)
    {
        if (frame.SessionId != _running)
        {
            End();
            // Every recording stands alone, so what counts already is written down once more.
            (_running, _byHand, _inputs, _info) = (frame.SessionId, null, null, RaceInfo.Empty);
        }
        else if (_piece is { } full && full.Block.IsFullFor(frame)) HandOver();
        if ((_piece ??= NextPiece()) is not { } piece) return;
        if (piece.Block.Frames == 0) (piece.First, piece.At, piece.Sim) = (_number, DateTimeOffset.Now, frame.Sim);
        if (info.SessionId == frame.SessionId)
        {
            (piece.Info, piece.Kind) = (info, info.Session(frame.SessionIndex)?.Kind ?? SessionKind.Unknown);
            if (!ReferenceEquals(info, _info)) Note(piece, _info = info);
        }
        if (_inputs?.Are(race) != true) Note(piece, _inputs = RaceInputs.Of(race));
        piece.Block.Write(frame);
        _number++;
    }

    private void Note(Piece piece, RaceInfo info) => piece.Texts.Add((PartKind.Info, _number, () => JsonSerializer.SerializeToUtf8Bytes(info, RecordingJson.Default.RaceInfo)));

    private void Note(Piece piece, RaceInputs inputs) => piece.Texts.Add((PartKind.Inputs, _number, inputs.ToText));

    /// <summary>Takes in what the race state made of the frame.</summary>
    public void After(RaceState race)
    {
        if (_piece is not { } piece) return;
        while (race.Events.TryNext(ref _seenEvent, out var happened)) piece.Events.Add(happened);
    }

    /// <summary>Starts or stops for the running session only, whatever the settings say.</summary>
    public void SetByHand(bool on)
    {
        _byHand = on;
        worker.Run(() => _failed = false);
    }

    /// <summary>Deletes everything of this session. If it goes on after all, it is recorded like a new one. Any thread.</summary>
    public void Drop(long session)
    {
        Interlocked.CompareExchange(ref _running, 0, session);
        worker.Run(() =>
        {
            if (session != _session) return;
            Finish();
            foreach (var file in _files) RecordingFolder.TryDelete(Path.Combine(folder, file));
            _files.Clear();
            (_session, _parts, _written) = (0, [], 0);
        });
    }

    /// <summary>The same knowledge, but what the race state loads from it goes into the recording too: without it a replay would come to other results.</summary>
    public IKnowledge Listen(IKnowledge knowledge) => new Listener(this, knowledge);

    /// <summary>Everything up to now goes to the worker, so that the next job there finds it. Also when the game closes: nobody knows whether it comes back.</summary>
    public void HandOver()
    {
        if (_piece is not { Block.Frames: > 0 } piece) return;
        _piece = null;
        piece.Wanted = _byHand ?? _on;
        worker.Run(piece.Store);
    }

    /// <summary>The session is over: closes its file. A frame of another session does it too, before anybody else knows that this one has ended.</summary>
    public void End()
    {
        HandOver();
        worker.Run(Finish);
    }

    /// <summary>Writes the last seconds into a file of their own.</summary>
    /// <param name="nameless">For others: nothing in it tells who drove, see <see cref="Nameless"/>. Otherwise it is a moment the driver marked, and the recording of the whole session is kept longer than others too.</param>
    public void Save(string path, double seconds, bool nameless)
    {
        HandOver();
        var session = _running;
        worker.Run(() =>
        {
            if (session != _session) return;        // the worker was busy for so long that nothing of it is here
            if (!nameless) Mark();
            WriteLast(path, seconds, nameless);
        });
    }

    private Piece? NextPiece()
    {
        if (_free.TryDequeue(out var piece)) return piece;
        if (_pieces == MostPieces) return null;
        _pieces++;
        return new Piece(Store);
    }

    private sealed class Piece
    {
        public readonly FrameBlock Block = new();
        public readonly List<RaceEvent> Events = new(256);
        /// <summary>Texts that count from a frame on. The worker turns them into JSON.</summary>
        public readonly List<(PartKind Kind, long First, Func<byte[]> Json)> Texts = [];
        public readonly Action Store;
        public long First;
        public DateTimeOffset At;
        public RaceInfo? Info;
        public SessionKind Kind;
        public Sim Sim;
        public bool Wanted;

        public Piece(Action<Piece> store) => Store = () => store(this);

        public void Clear()
        {
            Block.Clear();
            Events.Clear();
            Texts.Clear();
            Info = null;
        }
    }

    private sealed class Listener(Recorder recorder, IKnowledge knowledge) : IKnowledge
    {
        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
            if (knowledge.Load(key, type) is not { } document) return null;
            var text = new LearnedText(key.Topic, key.Sim, key.Track, key.Car, JsonSerializer.SerializeToElement(document, type));
            recorder._piece?.Texts.Add((PartKind.Learned, recorder._number, () => JsonSerializer.SerializeToUtf8Bytes(text, RecordingJson.Default.LearnedText)));
            return document;
        }

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => knowledge.Save(key, document, type);
    }

    // ---- worker ----

    private void Store(Piece piece)
    {
        try
        {
            var block = piece.Block;
            if (block.SessionId != _session) BeginSession(piece);
            if (piece.Info is { } info) _name = RecordingFolder.NameFor(_startedAt, info, piece.Kind);
            foreach (var (kind, first, json) in piece.Texts) _parts.Add(RecordingFile.Text(kind, first, json()));
            if (piece.Events.Count > 0) _parts.Add(RecordingFile.Text(PartKind.Events, piece.First, EventText.From(piece.Events)));
            _numbers.Clear();
            block.Put(_numbers);
            _parts.Add(new Part(PartKind.Frames, piece.First, block.EndedAt, block.SessionTime, _numbers.Pack()));
            WriteNew(piece.Wanted);
            _parts = Since(block.EndedAt - BlackBoxSeconds);
            _written = _parts.Count;
        }
        finally
        {
            piece.Clear();
            _free.Enqueue(piece);
        }
    }

    private void BeginSession(Piece piece)
    {
        Finish();
        (_session, _startedAt, _name) = (piece.Block.SessionId, piece.At, "");
        _marked = _failed = false;
        _files.Clear();
        _status = RecorderStatus.Idle;
        var about = new RecordingAbout($"{typeof(Recorder).Assembly.GetName().Version?.ToString(3)}", piece.At, piece.Block.StartedAt, piece.Sim, piece.Block.SessionId);
        _parts = [RecordingFile.Text(PartKind.About, piece.First, about, RecordingJson.Default.RecordingAbout)];
    }

    /// <summary>What a replay needs that begins at this moment: the frames from there on, and the texts that count at that time.</summary>
    private List<Part> Since(double clock)
    {
        var start = _parts.Find(part => part.Kind == PartKind.Frames && part.Clock > clock)?.First ?? 0;
        return _parts.FindAll(part => part.Kind switch
        {
            PartKind.Frames or PartKind.Events => part.First >= start,
            PartKind.Info or PartKind.Inputs => !_parts.Exists(later => later.Kind == part.Kind && later.First > part.First && later.First <= start),
            _ => true,
        });
    }

    private void WriteNew(bool wanted)
    {
        if (!wanted || _failed)
        {
            Finish();
            if (!wanted) _status = RecorderStatus.Idle;
            return;
        }
        try
        {
            if (_file is null && !Open()) return;
            foreach (var part in _parts[_written..]) RecordingFile.Write(_file!, part);
            _file!.Flush();
            const int aboutAMinute = 12;
            if (++_blocks % aboutAMinute == 0) CheckRoom(_file.Length, _files[^1]);
            if (_file is not null) _status = new RecorderStatus(_files[^1], _file.Length, "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("recording", error);
            Stop("The race is not being recorded: the file could not be written. Is the disk full?");
        }
    }

    /// <summary>With the first file of a session the last two minutes come along. False while the texts of the game are missing: without them there is no name.</summary>
    private bool Open()
    {
        if (_name.Length == 0) return false;
        Directory.CreateDirectory(folder);
        CheckRoom(0, "");
        if (_failed) return false;
        var name = _name + RecordingFile.Ending;
        for (var n = 2; File.Exists(Path.Combine(folder, name)) || File.Exists(Path.Combine(folder, RecordingFolder.AsMarked(name))); n++) name = $"{_name}-{n}{RecordingFile.Ending}";
        _file = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write, FileShare.Read | FileShare.Delete);
        _files.Add(name);
        if (_marked) Mark();
        RecordingFile.Begin(_file);
        _written = 0;
        return true;
    }

    /// <summary>The open file gets the name that keeps it longest: now and not when it is closed, because Windows may end the app before.</summary>
    private void Mark()
    {
        _marked = true;
        if (_file is null || RecordingFolder.IsMarked(_files[^1])) return;
        var name = RecordingFolder.AsMarked(_files[^1]);
        try
        {
            File.Move(Path.Combine(folder, _files[^1]), Path.Combine(folder, name));
            _files[^1] = name;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("marking a recording", error);
        }
    }

    /// <summary>Older recordings make room for the one that is being written.</summary>
    private void CheckRoom(long bytes, string inUse)
    {
        if (bytes < _mostBytes) RecordingFolder.MakeRoom(folder, _mostBytes - bytes, inUse);
        else Stop($"The recording has reached the limit of {_mostBytes >> 20} MB. You can raise it in the settings.");
        if (!_failed && FreeSpace() < LeastFree) Stop("The race is not being recorded: less than 1 GB is free on this drive.");
    }

    private long FreeSpace()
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

    /// <summary>No more recording in this session. The black box goes on.</summary>
    private void Stop(string problem)
    {
        _failed = true;
        Finish();
        _status = RecorderStatus.Idle with { Problem = problem };
    }

    private void Finish()
    {
        if (_file is not { } file) return;
        _file = null;
        _status = RecorderStatus.Idle;
        try
        {
            file.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("closing a recording", error);
        }
    }

    private void WriteLast(string path, double seconds, bool nameless)
    {
        if (_parts.FindLast(part => part.Kind == PartKind.Frames) is not { } last) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        RecordingFile.Begin(file);
        var parts = Since(last.Clock - seconds);
        foreach (var part in nameless ? Nameless.From(parts) : parts) RecordingFile.Write(file, part);
    }

    /// <summary>Lets go of the file as it is. Normally <see cref="End"/> has closed it before.</summary>
    public void Dispose() => _file?.Dispose();
}
