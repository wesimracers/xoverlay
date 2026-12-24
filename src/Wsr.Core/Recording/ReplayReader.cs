using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Recording;

/// <summary>
/// Plays a recording as if a game were running: for tests, for the lab, for looking at a problem later, and to bring a race
/// state up to date after a restart. Frames come as fast as they are taken, or in real time.
/// </summary>
public sealed class ReplayReader : IGameReader
{
    /// <summary>In real time a pause (game closed, PC asleep) is shortened to this many seconds: long enough to look like silence.</summary>
    private const double LongestWait = 3;
    private readonly FileStream _file;
    private readonly List<PartPlace> _parts;
    private readonly NumberBuffer _numbers = new();
    private readonly FrameBlock _block = new();
    private readonly Queue<(long First, RaceInfo Info)> _infos = new();
    private readonly Queue<(long First, RaceInputs Inputs)> _inputs = new();
    private readonly RecordedKnowledge _knowledge = new();
    private readonly GameReport[] _reports = new GameReport[Frame.MaxReports];
    private RaceInputs? _given;
    private int _part;
    private long _number, _due;

    public ReplayReader(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            _parts = RecordingFile.Parts(_file);
            ReadAhead();
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public RecordingAbout About { get; private set; } = new("", default, 0, Sim.None);
    /// <summary>What the race state had learned before; for a replay in place of the knowledge store.</summary>
    public IKnowledge Knowledge => _knowledge;
    /// <summary>What the race state noticed when it was live, up to the block that is playing. To compare with a replay.</summary>
    public List<RaceEvent> Events { get; } = [];
    /// <summary>Pieces that could not be read.</summary>
    public int Damaged { get; private set; }
    /// <summary>Our clock when the recording was made, at its last frame.</summary>
    public double EndClock => _parts.FindLast(part => part.Kind == PartKind.Frames).Clock;
    /// <summary>Session time of the last frame, and of the one that is read next (NaN at the end).</summary>
    public double EndSessionTime => _parts.FindLast(part => part.Kind == PartKind.Frames).SessionTime;
    public double NextSessionTime => _block.NextSessionTime;

    /// <summary>Frames come when they came in the race, late ones at once.</summary>
    public bool RealTime { get; set; }
    /// <summary>Least seconds between two frames, 0 = every frame. What the game reported in the ones left out comes with the next one.</summary>
    public double Step { get; set; }

    public Sim Sim => About.Sim;
    public IReadOnlyList<string> ProcessNames => [];
    public nint NewsEvent => 0;
    public RaceInfo Info { get; private set; } = RaceInfo.Empty;
    public string? Problem => null;

    public ReadResult Read(Frame frame)
    {
        if (_block.IsRead) return ReadResult.NoGame;
        var now = Stopwatch.GetTimestamp();
        if (RealTime && now < _due) return ReadResult.Nothing;
        var earliest = _block.NextClock + Step;
        var (reports, marked) = (0, false);
        do
        {
            _block.Read(frame);
            _number++;
            for (var i = 0; i < frame.ReportCount && reports < _reports.Length; i++) _reports[reports++] = frame.Reports[i];
            marked |= frame.Player.DriverMark;
            if (_block.IsRead) ReadAhead();
        }
        while (_block.NextClock < earliest);
        (frame.ReportCount, frame.Player.DriverMark) = (reports, marked);
        _reports.AsSpan(0, reports).CopyTo(frame.Reports);
        while (_infos.TryPeek(out var info) && info.First < _number) Info = _infos.Dequeue().Info;
        // Late frames are handed over at once, but never more than a quarter of a second of them.
        _due = Math.Max(_due == 0 ? now : _due, now - (Stopwatch.Frequency / 4)) + (long)(Math.Clamp(_block.NextClock - frame.Clock, 0, LongestWait) * Stopwatch.Frequency);
        return ReadResult.Fresh;
    }

    /// <summary>
    /// Goes on with the first frame at or after this session time, also backwards. A race state that is fed from there knows
    /// nothing of what was before: give it a fresh one and start early enough.
    /// </summary>
    public void JumpTo(double sessionTime)
    {
        var target = _parts.FindIndex(part => part.Kind == PartKind.Frames && part.SessionTime >= sessionTime);
        if (target < 0) target = _parts.Count;
        _block.Clear();
        _infos.Clear();
        _inputs.Clear();
        Events.Clear();
        (Info, _given, _due) = (RaceInfo.Empty, null, 0);
        for (_part = 0; _part < target; _part++)
            if (_parts[_part].Kind != PartKind.Frames) Take(_parts[_part]);
        ReadAhead();
        var passed = new Frame();
        while (_block.NextSessionTime < sessionTime) Skip();

        void Skip()
        {
            _block.Read(passed);
            _number++;
            if (_block.IsRead) ReadAhead();
        }
    }

    /// <summary>
    /// Feeds a race state up to this session time, but not longer than <paramref name="atMost"/>: call it again until it says
    /// true. So a long race can be caught up in slices of a few milliseconds while windows and buttons stay alive.
    /// </summary>
    public bool Feed(RaceState race, Frame frame, double until = double.PositiveInfinity, TimeSpan? atMost = null, Action<RaceState>? each = null)
    {
        var started = Stopwatch.GetTimestamp();
        while (!_block.IsRead && !(_block.NextSessionTime > until))
        {
            GiveInputs(race);
            if (Read(frame) != ReadResult.Fresh) return false;
            race.Update(frame, Info);
            each?.Invoke(race);
            if (atMost is { } most && Stopwatch.GetElapsedTime(started) >= most) return false;
        }
        return true;
    }

    /// <summary>What the driver changed just before the next frame: settings, orders, a forecast he read aloud.</summary>
    private void GiveInputs(RaceState race)
    {
        while (_inputs.TryPeek(out var next) && next.First <= _number)
        {
            next.Inputs.GiveTo(race, _given);
            _given = _inputs.Dequeue().Inputs;
        }
    }

    private void ReadAhead()
    {
        while (_block.IsRead && _part < _parts.Count) Take(_parts[_part++]);
    }

    private void Take(PartPlace place)
    {
        try
        {
            var part = RecordingFile.Read(_file, place);
            switch (part.Kind)
            {
                case PartKind.About: About = Text(part, RecordingJson.Default.RecordingAbout); break;
                case PartKind.Info: _infos.Enqueue((part.First, Text(part, RecordingJson.Default.RaceInfo))); break;
                case PartKind.Inputs: _inputs.Enqueue((part.First, RaceInputs.FromText(RecordingFile.TextOf(part)))); break;
                case PartKind.Learned: _knowledge.Add(Text(part, RecordingJson.Default.LearnedText)); break;
                case PartKind.Events: Events.AddRange(EventText.To(RecordingFile.TextOf(part))); break;
                case PartKind.Frames:
                    _numbers.Unpack(new MemoryStream(part.Bytes.ToArray()));
                    _block.Take(_numbers);
                    _number = part.First;
                    break;
            }
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or FormatException or IndexOutOfRangeException or ArgumentException or EndOfStreamException)
        {
            Damaged++;
            _block.Clear();
        }
    }

    private static T Text<T>(Part part, JsonTypeInfo<T> type) => JsonSerializer.Deserialize(RecordingFile.TextOf(part), type) ?? throw new InvalidDataException("An empty text.");

    public void Close()
    {
    }

    public void Dispose() => _file.Dispose();

    private sealed class RecordedKnowledge : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, JsonElement> _documents = [];

        public void Add(LearnedText learned) => _documents[new KnowledgeKey(learned.Topic, learned.Sim, learned.Track, learned.Car)] = learned.Document;

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.TryGetValue(key, out var document) ? document.Deserialize(type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
        }
    }
}
