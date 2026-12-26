using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// Reads iRacing while it runs: with every call the newest row of numbers, and the text about session, drivers and results
/// whenever it has changed. The two arrive at different moments. So after everything that can mean another session nothing is
/// handed out until a text has been read that belongs to the numbers; normally that takes two or three rows.
/// </summary>
public sealed class IRacingReader : IGameReader
{
    public const string MemoryName = @"Local\IRSDKMemMapFileName", EventName = @"Local\IRSDKDataValidEvent";

    private const int NotSeen = -1;
    // In rows, 60 per second. A text that nobody has renewed for so long belongs to the new numbers too.
    private const int CalmText = 120;
    /// <summary>After so many rows the numbers are handed out with the text there is.</summary>
    private const int LongestDoubt = 600;
    /// <summary>A clock that went back by more than five seconds and stays back for so long has started again.</summary>
    private const int RealRestart = 30;
    private const double RestartSeconds = 5;
    private readonly IGameMemory _memory;
    private readonly IWorker _worker;
    private readonly SessionText _parser;
    private readonly RowReader _rows = new();
    private readonly Action _readText, _readSettings;
    private readonly string _settingsFile;

    private byte[] _list = [], _row = [], _text = [];
    private VarTable _vars = new([], 0);
    private int _tick = NotSeen, _givenTick, _searches, _unreadable;
    private long _readings;
    private volatile string? _switchedOff;
    private volatile DriveState? _drive;

    // The text: copied here when it changes, looked at once more with the next row, then read on the worker.
    private (int Length, int Number, int Session, int Visit) _textIs;
    private int _copied = NotSeen, _read = NotSeen, _visit;
    private bool _reading;
    private volatile Answer? _answer;

    // Which session this is.
    private SessionFacts? _facts, _factsBefore;
    private int _factsNumber = NotSeen, _numberBefore = NotSeen, _doubtRows, _backRows, _restarts;
    private bool _sure;
    private (int Session, int Counter, int Car) _mark;
    private (int Event, string Track, int Session, int Player, string Car) _key;
    private double _time = double.NaN;
    private long _id;
    private RaceInfo _told = RaceInfo.Empty;
    private (int Event, int Session) _shown;
    private string _shownKey = "";
    /// <summary>What the text says about a replay from a file, without its results: those are of the end of the race, whatever the picture shows.</summary>
    private SessionFacts? _pictured;

    /// <param name="settingsFile">iRacing's app.ini. Only read, and only to explain why there is no data.</param>
    public IRacingReader(IGameMemory memory, ICarLibrary cars, IWorker worker, string settingsFile = "")
    {
        (_memory, _worker, _settingsFile, Blocks) = (memory, worker, settingsFile, [(MemoryName, memory)]);
        _parser = new SessionText(cars);
        (_readText, _readSettings) = (ReadText, () => _switchedOff = AppIni.WhyNoData(_settingsFile));
    }

    private sealed record Answer(SessionFacts? Facts, int Number, int Visit);

    public Sim Sim => Sim.IRacing;
    public IReadOnlyList<string> ProcessNames { get; } = ["iRacingSim64DX11"];
    public nint NewsEvent => _memory.NewsEvent;
    public IReadOnlyList<(string Name, IGameMemory Memory)> Blocks { get; }
    public RaceInfo Info { get; private set; } = RaceInfo.Empty;
    public ReplayMoment Replay { get; private set; } = ReplayMoment.None;
    public ReplayPicture? Picture { get; private set; }

    /// <summary>For the switch of iRacing's telemetry file. Null when no session is running. Any thread may ask.</summary>
    public DriveState? Drive => _drive;

    public string? Problem => !_memory.IsOpen ? _switchedOff
        : _unreadable > LongestDoubt ? "This version of iRacing hands out its data in a new way. Please look for an update of wesimracers."
        : _facts is null && _doubtRows > LongestDoubt ? "iRacing has not told yet which session this is." : null;

    public ReadResult Read(Frame frame)
    {
        if (!_memory.TryOpen())
        {
            if (_searches++ % 30 == 0) _worker.Run(_readSettings);
            return ReadResult.NoGame;
        }
        var memory = _memory.Bytes;
        if (!Follow(memory) || !TakeRow(memory)) return ReadResult.Nothing;
        var row = new Row(_vars, _row);
        if (_facts is { IsReplay: false } && IsPast(row)) return ReadResult.Nothing;
        Notice(row);
        FollowText(memory, _mark.Session);
        if (!_sure) _doubtRows++;
        if (_facts is not { } facts) return ReadResult.Nothing;
        if (facts.IsReplay)
        {
            // During a jump everything is empty for up to a second, and the game says that no replay runs. The picture before stays.
            if (row.Whole("ReplaySessionNum") < 0 && Picture is not null) return ReadResult.Nothing;
            _drive = null;
            _rows.FillReplay(frame, row);
            FillPicture(row, facts);
        }
        else
        {
            (Picture, _pictured) = (null, null);
            if (!(_sure ? _backRows == 0 : Settle(facts))) return ReadResult.Nothing;
            _rows.Fill(frame, row, Info, facts);
            _time = frame.SessionTime;
        }
        Replay = MomentIn(frame, facts.Event);
        _readings += _tick > _givenTick ? _tick - _givenTick : 2;
        _givenTick = _tick;
        frame.Tick = _readings;
        if (facts.IsReplay) return ReadResult.Fresh;
        var kind = Info.Session(frame.SessionIndex)?.Kind ?? SessionKind.Unknown;
        var file = row.Yes("IsDiskLoggingActive") ? TelemetryFile.Writing : row.Yes("IsDiskLoggingEnabled") ? TelemetryFile.Armed : TelemetryFile.Off;
        if (_drive is not { } known || known.Kind != kind || known.Driving != frame.Player.Driving || known.File != file) _drive = new DriveState(kind, frame.Player.Driving, file);
        return ReadResult.Fresh;
    }

    private void FillPicture(in Row row, SessionFacts facts)
    {
        if (!ReferenceEquals(_pictured?.Info, facts.Info))
        {
            _pictured = facts with { Results = new ResultLine[facts.Results.Length], Incidents = [] };
            var id = StableHash.Of(facts.Event, facts.Info.Track.Key, InFile);
            if (Picture?.Info.SessionId != id) _rows.ForgetPictures();
            Picture = new ReplayPicture(Picture?.Frame ?? new Frame(), facts.Info with { SessionId = id, Version = (Picture?.Info.Version ?? 0) + 1, Drivers = WithLaps(facts) });
        }
        var picture = Picture!;
        _rows.FillPicture(picture.Frame, row, picture.Info, _pictured!);
        picture.Frame.Tick = _tick;
    }

    /// <summary>In a file the usual lap of a class is missing. The best one that somebody of it drove in the end says as well which class is the quicker one.</summary>
    private static DriverEntry?[] WithLaps(SessionFacts facts)
    {
        var drivers = facts.Info.Drivers.ToArray();
        foreach (var one in drivers.OfType<DriverEntry>().GroupBy(driver => driver.ClassId))
        {
            var best = one.Select(driver => facts.Results.ElementAtOrDefault(driver.CarIndex).BestLap).Where(static lap => lap > 0).DefaultIfEmpty(float.NaN).Min();
            foreach (var driver in one)
                if (float.IsNaN(driver.ReferenceLap)) drivers[driver.CarIndex] = driver with { ReferenceLap = best };
        }
        return drivers;
    }

    private ReplayMoment MomentIn(Frame frame, int race)
    {
        if (!frame.Player.InReplay || race <= 0 || frame.ReplaySession < 0 || double.IsNaN(frame.ReplayTime)) return ReplayMoment.None;
        if (_shown != (race, frame.ReplaySession)) (_shown, _shownKey) = ((race, frame.ReplaySession), KeyFor(race, frame.ReplaySession));
        return new ReplayMoment(_shownKey, frame.ReplayTime, frame.WatchedCar);
    }

    /// <summary>In place of the number of a session: a replay goes through several of them.</summary>
    private const int InFile = -2;

    private static string KeyFor(int race, int session) => race > 0 ? $"iracing-{race}-{session}" : "";

    /// <summary>The game is there, and its list of variables is the one we know. It changes when the driver takes another car.</summary>
    private bool Follow(ReadOnlySpan<byte> memory)
    {
        if (memory.Length < Header.Size || (Header.Int(memory, Header.Status) & 1) == 0)
        {
            Lose();
            return false;
        }
        var (count, start, length) = (Header.Int(memory, Header.VarCount), Header.Int(memory, Header.VarStart), Header.Int(memory, Header.RowLength));
        if (count <= 0 || length <= 0 || start < Header.Size || length > memory.Length || start + ((long)count * VarTable.EntrySize) > memory.Length)
        {
            _unreadable++;
            return false;
        }
        _unreadable = 0;
        var list = memory.Slice(start, count * VarTable.EntrySize);
        if (_row.Length == length && list.SequenceEqual(_list)) return true;
        _list = list.ToArray();
        _vars = new VarTable(_list, length);
        _row = new byte[length];
        Doubt();
        return true;
    }

    /// <summary>Copies the newest row, unless we have it already or the game writes into it at this moment.</summary>
    private bool TakeRow(ReadOnlySpan<byte> memory)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var (entry, tick) = Newest(memory);
            var start = Header.Int(memory, entry + Header.RowStart);
            if (tick < 0 || tick == _tick || start < Header.Size || (long)start + _row.Length > memory.Length) return false;
            Thread.MemoryBarrier();
            memory.Slice(start, _row.Length).CopyTo(_row);
            Thread.MemoryBarrier();
            // The game writes the tick into "begun" before the row and into the entry itself after it. Older versions leave "begun" empty: there a row is safe until it is its turn again.
            var begun = Header.Int(memory, entry + Header.RowBegun);
            if (begun != tick && (begun != 0 || Newest(memory).Tick >= tick + Header.Int(memory, Header.RowCount) - 1)) continue;
            var before = _tick;
            _tick = tick;
            if (tick < before) Doubt();
            // What lies there when we arrive can be left over from a game that has ended. It counts from the first change on.
            return before != NotSeen;
        }
        return false;
    }

    /// <summary>Where the newest row stands in the list of rows, and its number.</summary>
    internal static (int Entry, int Tick) Newest(ReadOnlySpan<byte> memory)
    {
        var newest = (Entry: Header.Rows, Tick: int.MinValue);
        for (var i = 0; i < Math.Clamp(Header.Int(memory, Header.RowCount), 1, Header.MostRows); i++)
        {
            var entry = Header.Rows + (i * Header.RowEntry);
            var tick = Header.Int(memory, entry);
            if (tick > newest.Tick) newest = (entry, tick);
        }
        return newest;
    }

    /// <summary>
    /// Out of the car the driver can wind back the replay. In our recordings the clock and the cars stay live meanwhile, but nobody
    /// promises it. A clock that goes back no further than the picture on the screen is old shows the past: that is no other session.
    /// </summary>
    private bool IsPast(in Row row)
    {
        var back = _time - row.Double("SessionTime");
        return back > 1 && row.Yes("IsReplayPlaying") && back < 1 + (row.Whole("ReplayFrameNumEnd", 0) / 60.0) && row.Whole("SessionNum") <= _key.Session;
    }

    /// <summary>Everything in the numbers that can mean another session. Whether it is one is decided in <see cref="Settle"/>.</summary>
    private void Notice(in Row row)
    {
        var mark = (row.Whole("SessionNum"), row.Whole("SessionUniqueID"), row.Whole("PlayerCarIdx"));
        // A clock that is back for a few rows only was a hiccup.
        _backRows = row.Double("SessionTime") < _time - RestartSeconds ? _backRows + 1 : 0;
        if (mark != _mark || (_sure && _backRows == RealRestart)) Doubt();
        _mark = mark;
    }

    /// <summary>From here on only a text counts that is copied and read after this moment.</summary>
    private void Doubt()
    {
        (_sure, _doubtRows, _copied, _read) = (false, 0, NotSeen, NotSeen);
        (_factsBefore, _numberBefore) = (_facts, Header.Int(_memory.Bytes, Header.TextNumber));
        _visit++;
    }

    private void Lose()
    {
        if (_tick == NotSeen) return;
        (_tick, _copied, _read, _facts, _doubtRows) = (NotSeen, NotSeen, NotSeen, null, 0);
        (_sure, _list, _row, _drive, Replay, Picture, _pictured) = (false, [], [], null, ReplayMoment.None, null, null);
        _visit++;
    }

    /// <summary>
    /// The game writes the text first and raises its number afterwards. A copy that was made while it was writing is noticed with
    /// the next row: the number has changed by then.
    /// </summary>
    private void FollowText(ReadOnlySpan<byte> memory, int session)
    {
        if (!_reading)
        {
            var number = Header.Int(memory, Header.TextNumber);
            if (number != _copied) _copied = CopyText(memory) ? number : NotSeen;
            else if (number != _read)
            {
                (_read, _reading, _textIs) = (number, true, _textIs with { Number = number, Session = session, Visit = _visit });
                _worker.Run(_readText);
            }
        }
        if (_answer is not { } answer) return;
        (_answer, _reading) = (null, false);
        if (answer.Visit != _visit || answer.Facts is not { } facts) return;
        if (_sure && KeyOf(facts) != _key) Doubt();
        (_facts, _factsNumber) = (facts, answer.Number);
        if (_sure) Tell(facts);
    }

    private bool CopyText(ReadOnlySpan<byte> memory)
    {
        var (start, room) = (Header.Int(memory, Header.TextStart), Header.Int(memory, Header.TextLength));
        if (start < Header.Size || start >= memory.Length || room <= 0) return false;
        var text = memory.Slice(start, Math.Min(room, memory.Length - start));
        if (_text.Length < text.Length) _text = new byte[text.Length];
        var end = text.IndexOf((byte)0);
        _textIs.Length = end < 0 ? text.Length : end;
        text[.._textIs.Length].CopyTo(_text);
        return _textIs.Length > 0;
    }

    /// <summary>On the worker. Until the answer is taken nobody else touches the text.</summary>
    private void ReadText()
    {
        var (length, number, session, visit) = _textIs;
        try
        {
            _answer = new Answer(_parser.Read(_text.AsSpan(0, length), session), number, visit);
        }
        catch (Exception error)
        {
            Log.Error("session text", error);
            _answer = new Answer(null, number, visit);
        }
    }

    private (int Event, string Track, int Session, int Player, string Car) KeyOf(SessionFacts facts) => (facts.Event, facts.Info.Track.Key, _mark.Session, facts.Player, facts.Info.PlayerCar.Path);

    /// <summary>Decides which session this is once the text fits the numbers. The same event, session and car is the same session, whatever happened to the game in between.</summary>
    private bool Settle(SessionFacts facts)
    {
        var key = KeyOf(facts);
        if (_doubtRows < LongestDoubt)
        {
            if ((facts.Session >= 0 && facts.Session != key.Session) || facts.Player != _mark.Car || key.Car.Length == 0) return false;
            // The text of the session before can still stand there and even look right.
            var isNew = _factsBefore is not { } before || _factsNumber != _numberBefore || facts.Session != before.Session || KeyOf(before) != key;
            if (!isNew && _doubtRows < CalmText) return false;
        }
        if (key == _key && _backRows is > 0 and < RealRestart) return false;
        if (key != _key || _backRows > 0)
        {
            _restarts = key == _key ? _restarts + 1 : 0;
            _key = key;
            _id = StableHash.Of(key.Event, key.Track + key.Car, key.Session, key.Player, _restarts);
            _rows.Forget();
        }
        _sure = true;
        Tell(facts);
        return true;
    }

    private void Tell(SessionFacts facts)
    {
        if (ReferenceEquals(facts.Info, _told) && Info.SessionId == _id) return;
        _told = facts.Info;
        Info = facts.Info with { SessionId = _id, Version = Info.Version + 1, EventKey = KeyFor(facts.Event, _key.Session) };
    }

    public void Close()
    {
        _memory.Close();
        Lose();
    }

    public void Dispose() => _memory.Dispose();
}
