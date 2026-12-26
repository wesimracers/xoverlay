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
    private bool _isRenamed;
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

    public RecordingAbout About { get; private set; } = new("", default, 0, Sim.None, 0);
    /// <summary>The number that all its frames and facts get: its own, or that of the running session when this is an earlier part of it.</summary>
    public long SessionId
    {
        get => _block.SessionId;
        set => (_block.SessionId, _isRenamed) = (value, true);
    }
    /// <summary>What the race state had learned before; for a replay in place of the knowledge store.</summary>
    public IKnowledge Knowledge => _knowledge;
    /// <summary>What the race state noticed when it was live, up to the block that is playing. To compare with a replay.</summary>
    public List<RaceEvent> Events { get; } = [];
    /// <summary>Pieces that could not be read.</summary>
    public int Damaged { get; private set; }
    /// <summary>Our clock when the recording was made, and the time of day, at its last frame.</summary>
    public double EndClock => _parts.FindLast(part => part.Kind == PartKind.Frames).Clock;
    public DateTimeOffset EndedAt => About.At.AddSeconds(EndClock - About.Clock);
    /// <summary>Session time of the last frame, and of the one that is read next (NaN at the end).</summary>
    public double EndSessionTime => _parts.FindLast(part => part.Kind == PartKind.Frames).SessionTime;
    public double NextSessionTime => _block.NextSessionTime;
    /// <summary>Number of the frame that is read next. Those that were left out count too.</summary>
    public long NextNumber => _number;
    /// <summary>So many bytes of the file are good. What follows was cut off.</summary>
    public long GoodBytes => _parts.Count == 0 ? 0 : _parts[^1].End;

    /// <summary>Frames come when they came in the race, late ones at once.</summary>
    public bool RealTime { get; set; }
    /// <summary>The race state gets the driver's settings of that time. False = those it has stay.</summary>
    public bool WithSettings { get; set; } = true;
    /// <summary>The past stops while the race state works something out in the background: the answer belongs to this moment, not to one an hour later.</summary>
    public bool WaitsForAnswers { get; set; }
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
            _block.Read(frame, whole: !(_block.LaterClock < earliest));
            _number++;
            for (var i = 0; i < frame.ReportCount && reports < _reports.Length; i++) _reports[reports++] = frame.Reports[i];
            marked |= frame.Player.DriverMark;
            if (_block.IsRead) ReadAhead();
        }
        while (_block.NextClock < earliest);
        (frame.ReportCount, frame.Player.DriverMark) = (reports, marked);
        _reports.AsSpan(0, reports).CopyTo(frame.Reports);
        while (_infos.TryPeek(out var info) && info.First < _number) Info = _infos.Dequeue().Info with { SessionId = SessionId };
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
        GoTo(target < 0 ? _parts.Count : target);
        var passed = new Frame();
        while (_block.NextSessionTime < sessionTime)
        {
            _block.Read(passed, whole: false);
            _number++;
            if (_block.IsRead) ReadAhead();
        }
    }

    public void Rewind() => GoTo(0);

    /// <summary>Goes on with this piece. Texts from before it still count.</summary>
    private void GoTo(int target)
    {
        _block.Clear();
        _infos.Clear();
        _inputs.Clear();
        _knowledge.Clear();
        Events.Clear();
        (Info, _given, _due, _number, Damaged) = (RaceInfo.Empty, null, 0, 0, 0);
        for (_part = 0; _part < target; _part++)
            if (_parts[_part].Kind != PartKind.Frames) Take(_parts[_part]);
        ReadAhead();
    }

    /// <summary>
    /// Fills the frame with the last one and gives the facts of that moment, then goes back to the first one. Null when there is
    /// none. Pieces behind it, and those at the end that cannot be read because the PC went off while they were written, are left
    /// out from now on.
    /// </summary>
    public RaceInfo? ReadEnd(Frame frame)
    {
        RaceInfo? facts = null;
        while (facts is null && _parts.FindLastIndex(part => part.Kind == PartKind.Frames) is >= 0 and var last)
        {
            // Texts are written before the frames they belong to: behind the last ones there is nothing whole.
            _parts.RemoveRange(last + 1, _parts.Count - last - 1);
            GoTo(last);
            if (_block.IsRead) _parts.RemoveAt(last);
            while (Read(frame) == ReadResult.Fresh) facts = Info;
        }
        Rewind();
        return facts;
    }

    /// <summary>Takes in what was written since the file was opened. False when there is nothing new.</summary>
    public bool LookForMore()
    {
        var more = RecordingFile.Parts(_file, GoodBytes);
        _parts.AddRange(more);
        ReadAhead();
        return more.Count > 0;
    }

    /// <summary>For a race state that is fed while windows and buttons stay alive.</summary>
    internal static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(5);

    /// <summary>Seconds from one frame to the next that are enough when so many seconds go in quickly. LMU itself measures its cars five times a second.</summary>
    internal static double StepThrough(double seconds) => seconds > 3 * 3600 ? 0.2 : 0.1;

    /// <summary>
    /// Feeds a race state up to this session time, but not longer than <paramref name="atMost"/>: call it again until it says
    /// true. So a long race can be caught up in slices of a few milliseconds while windows and buttons stay alive.
    /// </summary>
    public bool Feed(RaceState race, Frame frame, double until = double.PositiveInfinity, TimeSpan? atMost = null, Action<RaceState>? each = null)
    {
        var started = Stopwatch.GetTimestamp();
        while (!_block.IsRead && !(_block.NextSessionTime > until))
        {
            // With its first frame the race state forgets everything: what counted already when the recording began comes after it.
            var begins = race.Frame.SessionId != SessionId;
            if (!begins) GiveInputs(race);
            if (Read(frame) != ReadResult.Fresh) return false;
            race.Update(frame, Info);
            if (begins) GiveInputs(race);
            each?.Invoke(race);
            if ((atMost is { } most && Stopwatch.GetElapsedTime(started) >= most) || (WaitsForAnswers && race.IsThinking)) return false;
        }
        return true;
    }

    /// <summary>What the driver changed just before the next frame: settings, orders, a forecast he read aloud.</summary>
    private void GiveInputs(RaceState race)
    {
        while (_inputs.TryPeek(out var next) && next.First <= _number)
        {
            next.Inputs.GiveTo(race, _given, WithSettings);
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
                case PartKind.About:
                    About = RecordingFile.ValueOf(part, RecordingJson.Default.RecordingAbout);
                    if (!_isRenamed) _block.SessionId = About.SessionId;
                    break;
                case PartKind.Info: _infos.Enqueue((part.First, RecordingFile.ValueOf(part, RecordingJson.Default.RaceInfo))); break;
                case PartKind.Inputs: _inputs.Enqueue((part.First, RaceInputs.FromText(RecordingFile.TextOf(part)))); break;
                case PartKind.Learned: _knowledge.Add(RecordingFile.ValueOf(part, RecordingJson.Default.LearnedText)); break;
                case PartKind.Events: Events.AddRange(EventText.To(RecordingFile.TextOf(part))); break;
                case PartKind.Frames:
                    _numbers.Unpack(new MemoryStream(part.Bytes.ToArray()));
                    _block.Take(_numbers);
                    _number = part.First;
                    break;
            }
        }
        catch (Exception error) when (RecordingFile.IsDamage(error))
        {
            Damaged++;
            _block.Clear();
        }
    }

    public void Close()
    {
    }

    public void Dispose() => _file.Dispose();

    private sealed class RecordedKnowledge : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, JsonElement> _documents = [];

        public void Clear() => _documents.Clear();

        public void Add(LearnedText learned) => _documents[new KnowledgeKey(learned.Topic, learned.Sim, learned.Track, learned.Car)] = learned.Document;

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.TryGetValue(key, out var document) ? document.Deserialize(type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
        {
        }
    }
}
