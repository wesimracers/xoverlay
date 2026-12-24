using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// Reads the tables of rFactor 2's engine, on which Le Mans Ultimate is built: a timing table with a row for every car, five
/// times a second, and a table with the instruments of every car, 50 or 100 times. Where the tables lie, how a whole copy of
/// them is taken while the game keeps writing, and what is special is up to the reader of each game.
/// </summary>
public abstract partial class EngineReader : IGameReader
{
    /// <summary>The green flag; higher numbers are later parts of the session.</summary>
    private const int Green = 5, FullCourseYellow = 6, Stopped = 7, Over = 8;
    private const int FirstRace = 10, StrangeReadings = 10;
    /// <summary>Limits that are none: the engine writes a huge number.</summary>
    private const double NoLimit = 1e6;
    private readonly byte[] _session = new byte[SessionAt.Bytes], _rows = new byte[Frame.MaxCars * RowAt.Bytes], _mine = new byte[CarAt.Bytes], _other = new byte[CarAt.Bytes];
    private readonly CarSample[] _cars = new CarSample[Frame.MaxCars];
    private readonly GameReport[] _reports = new GameReport[Frame.MaxReports];
    private readonly Grid _grid = new();
    private readonly Grid.Label _track = new(64), _server = new(32), _carName = new(64);
    private readonly OwnCar _own = new();
    private readonly Neighbours _neighbours = new();
    private long _tick, _sessions, _sessionId;
    private int _sessionNumber = -1, _serverAddress, _me = -1, _reportCount, _strange;
    /// <summary>Session time of the newest timing table and of the newest instruments of the player's car.</summary>
    private double _clock = double.NaN, _carClock = double.NaN;
    /// <summary>Session time of the last reading we handed out, and the last one before the memory was closed.</summary>
    private double _filledAt = double.NaN, _lastClock;
    private bool _hasMine;

    // What the session table said.
    private int _phase, _lapLimit;
    private double _end, _length, _timeOfDay;
    private bool _race, _driving;
    private WeatherSample _weather;

    // Where the player's car is, moved on between two timing tables.
    private double _place = double.NaN, _placeAt;

    private protected EngineReader()
    {
    }

    public abstract Sim Sim { get; }

    public abstract IReadOnlyList<string> ProcessNames { get; }

    public virtual nint NewsEvent => 0;

    public RaceInfo Info { get; private set; } = RaceInfo.Empty;

    public string? Problem { get; private protected set; }

    private protected const string UnknownForm = "This version of the game sends its data in a form we do not know yet. Please look for an update of wesimracers.";

    private protected Grid Grid => _grid;

    /// <summary>The driver sits in the car, not in front of the garage screens.</summary>
    private protected bool Driving => _driving;

    /// <summary>0 test day, 1 to 4 practice, 5 to 8 qualifying, 9 warm-up, 10 and more race.</summary>
    private protected int SessionNumber => _sessionNumber;

    /// <summary>The session table of the newest timing table.</summary>
    private protected ReadOnlySpan<byte> SessionCopy => _session;

    /// <summary>Session time of the green flag in a race, 0 in all other sessions.</summary>
    private protected double Began => _race ? _greenAt : 0;

    /// <summary>Seconds from there to the end. NaN while unknown: before the green flag the game says no end.</summary>
    private protected double Lasts => _sessionLength;

    /// <summary>The car that touches the player's, -1 when none is that close.</summary>
    private protected int Touching => _neighbours.Touching is { } car ? _grid.InSlot(car.Slot) : -1;

    private protected abstract KnownFacts Known { get; }

    /// <summary>Makes sure the game's memory can be read. False = nothing there yet; it says so in <see cref="Problem"/> when that lasts.</summary>
    private protected abstract bool TryOpen();

    /// <summary>The tables as they are right now, while the game keeps writing.</summary>
    private protected abstract ReadOnlySpan<byte> SessionTable { get; }

    private protected abstract ReadOnlySpan<byte> TimingTable { get; }

    private protected abstract ReadOnlySpan<byte> InstrumentTable { get; }

    private protected abstract int InstrumentRows { get; }

    /// <summary>Copies a piece of a table so that all of it is from one update. False when the game was writing just now: try again at the next look.</summary>
    private protected abstract bool TryCopy(ReadOnlySpan<byte> from, Span<byte> to);

    /// <summary>What tells one car of the player from another, empty when unknown.</summary>
    private protected abstract ReadOnlySpan<byte> CarOf(ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments);

    /// <summary>A new timing table has been taken in: what else does this game say?</summary>
    /// <param name="standing">The player has a car and it stands still.</param>
    private protected abstract void TakeMore(bool standing);

    /// <param name="sameEvent">The next session of the same race weekend, not another track or server.</param>
    private protected abstract void SessionChanged(bool sameEvent, bool sameCar);

    public ReadResult Read(Frame frame)
    {
        if (!TryOpen()) return ReadResult.Nothing;
        if (!Raw.Double(SessionTable, SessionAt.Clock).Equals(_clock))
        {
            if (!TryCopy(SessionTable, _session)) return ReadResult.Nothing;
            if (Raw.Int(_session, SessionAt.Cars) == 0 || Raw.Text(_session, SessionAt.TrackName, 64).IsEmpty)
            {
                // In the menus the tables are empty. The memory is let go: the game could end there without anybody noticing.
                Close();
                return ReadResult.NoGame;
            }
            if (!TakeTiming()) return ReadResult.Nothing;
        }
        else if (!TakeMine())
        {
            return ReadResult.Nothing;
        }
        Fill(frame);
        return ReadResult.Fresh;
    }

    public virtual void Close()
    {
        // The session may go on when the game comes back, so everything about it stays.
        (_clock, _carClock, _hasMine) = (double.NaN, double.NaN, false);
        Problem = null;
    }

    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    /// <summary>The instruments of the player's car, when they are newer than the last ones.</summary>
    private bool TakeMine()
    {
        if (_me < 0 || _grid[_me].CarRow is not (>= 0 and var row)) return false;
        var table = Instruments(row);
        if (Raw.Int(table, CarAt.Slot) != _grid[_me].Slot || Raw.Double(table, CarAt.Clock).Equals(_carClock) || !TryCopy(table, _mine)) return false;
        return UseMine();
    }

    /// <summary>Instruments of another session, or of a car that nobody simulates any more, keep standing in the memory.</summary>
    private bool UseMine()
    {
        _carClock = Raw.Double(_mine, CarAt.Clock);
        _hasMine = Math.Abs(_carClock - _clock) < 1;
        return _hasMine;
    }

    private ReadOnlySpan<byte> Instruments(int row) => InstrumentTable.Slice(row * CarAt.Bytes, CarAt.Bytes);

    private bool TakeTiming()
    {
        var (count, clock, length) = (Raw.Int(_session, SessionAt.Cars), Raw.Double(_session, SessionAt.Clock), Raw.Double(_session, SessionAt.TrackLength));
        if (count < 0 || count * RowAt.Bytes > TimingTable.Length || !(length is > 100 and < 100_000) || !double.IsFinite(clock) || _session[SessionAt.Phase] > 9)
        {
            if (++_strange == StrangeReadings) Problem = UnknownForm;
            return false;
        }
        var rows = _rows.AsSpan(0, count * RowAt.Bytes);
        if (!TryCopy(TimingTable[..rows.Length], rows) || !Raw.Double(SessionTable, SessionAt.Clock).Equals(clock)) return false;
        (_strange, Problem, _length) = (0, null, length);
        if (!TakePlayer(rows, clock)) return false;
        TakeSession(clock);
        TakeCars(rows);
        TakeMore(_me >= 0 && _cars[_me].Speed < 1);
        CheckFacts();
        if (_factsOld) WriteFacts();
        return true;
    }

    /// <summary>Finds the player in both tables. The rows of the two are in a different order: only the slot joins them.</summary>
    private bool TakePlayer(ReadOnlySpan<byte> rows, double clock)
    {
        ReadOnlySpan<byte> mine = default;
        for (var at = 0; at < rows.Length && mine.IsEmpty; at += RowAt.Bytes)
            if (Raw.Flag(rows, at + RowAt.IsPlayer)) mine = rows.Slice(at, RowAt.Bytes);
        var row = mine.IsEmpty ? -1 : RowOf(Raw.Int(mine, RowAt.Slot));
        if (row >= 0 && !TryCopy(Instruments(row), _mine)) return false;
        NoticeSession(clock, mine.IsEmpty ? default : CarOf(mine, row < 0 ? default : _mine));
        _clock = clock;
        if (row >= 0) UseMine();
        else (_hasMine, _carClock) = (false, double.NaN);
        return true;
    }

    private int RowOf(int slot)
    {
        var table = InstrumentTable;
        var count = InstrumentRows;
        for (var row = 0; row < count; row++)
            if (Raw.Int(table, (row * CarAt.Bytes) + CarAt.Slot) == slot && Raw.Double(table, (row * CarAt.Bytes) + CarAt.Clock) > 0) return row;
        return -1;
    }

    /// <summary>
    /// A new session is another track, server, part of the weekend or car of the player, or a clock that went back. While the
    /// player's car is not known (just reconnected, spectating) nothing is concluded from that.
    /// </summary>
    private void NoticeSession(double clock, ReadOnlySpan<byte> car)
    {
        var number = Raw.Int(_session, SessionAt.Session);
        var address = Raw.Int(_session, SessionAt.ServerAddress) ^ Raw.Short(_session, SessionAt.ServerPort);
        var elsewhere = _track.Take(Raw.Text(_session, SessionAt.TrackName, 64)) | _server.Take(Raw.Text(_session, SessionAt.ServerName, 32)) | address != _serverAddress;
        var otherCar = !car.IsEmpty && !_carName.Is([]) && !_carName.Is(car);
        if (!car.IsEmpty) _carName.Take(car);
        var sameEvent = !elsewhere && number > _sessionNumber;
        if (_sessionId != 0 && !elsewhere && !otherCar && number == _sessionNumber && clock > _lastClock - 5)
        {
            _lastClock = clock;
            return;
        }
        (_sessionNumber, _serverAddress, _lastClock) = (number, address, clock);
        _sessionId = ((long)Sim << 56) | ++_sessions;
        _grid.Clear();
        _own.Forget();
        Array.Fill(_cars, CarSample.Unknown);
        (_reportCount, _place, _greenAt, _sessionLength, _factsOld) = (0, double.NaN, double.NaN, double.NaN, true);
        if (elsewhere) ForgetLane();
        SessionChanged(sameEvent, !otherCar);
    }

    private void TakeSession(double clock)
    {
        _race = _sessionNumber >= FirstRace;
        _driving = Raw.Flag(_session, SessionAt.Driving);
        // 9 is a sign of life while the game is paused, no part of the session.
        if (_session[SessionAt.Phase] <= Over) _phase = _session[SessionAt.Phase];
        _lapLimit = Raw.Int(_session, SessionAt.LapLimit) is > 0 and < (int)NoLimit and var laps ? laps : -1;
        _end = EndOf(_session, clock) is > 0 and < NoLimit and var end ? end : double.NaN;
        _timeOfDay = TimeOfDay(_session, clock);
        var (windX, windZ) = (Raw.Number(_session, SessionAt.Wind), Raw.Number(_session, SessionAt.Wind + 16));
        _weather = WeatherSample.Unknown with
        {
            AirTemp = Raw.Number(_session, SessionAt.AirTemp), TrackTemp = Raw.Number(_session, SessionAt.TrackTemp), Rain = Raw.Number(_session, SessionAt.Rain),
            Wetness = WetnessOf(Raw.Number(_session, SessionAt.Wetness)), Rubber = Rubber(_session),
        };
        // Without a wind of its own the game writes 0, which is not "calm". The numbers say where it blows to.
        if (windX == 0 && windZ == 0) return;
        _weather.WindSpeed = MathF.Sqrt((windX * windX) + (windZ * windZ));
        _weather.WindFrom = MathF.Atan2(-windX, -windZ) is var from && from < 0 ? from + MathF.Tau : from;
    }

    private protected virtual double EndOf(ReadOnlySpan<byte> session, double clock) => Raw.Double(session, SessionAt.End);

    private protected virtual double TimeOfDay(ReadOnlySpan<byte> session, double clock) => (Raw.Single(session, SessionAt.StartTime) + clock) % 86400;

    private protected virtual float Rubber(ReadOnlySpan<byte> session) => float.NaN;

    /// <summary>LMU knows 0, 5 (damp), 12.5 (slightly wet), 40 (wet), 60 (very wet) and 100 percent (extremely wet).</summary>
    internal static byte WetnessOf(float share) => share switch
    {
        float.NaN => 0, <= 0.001f => 1, <= 0.03f => 2, <= 0.08f => 3, <= 0.25f => 4, <= 0.5f => 5, <= 0.8f => 6, _ => 7,
    };

    private void Fill(Frame frame)
    {
        var now = _hasMine ? _carClock : _clock;
        frame.Clear();
        // Three game updates between two of our readings are normal; more of them were missed.
        _tick += now - _filledAt is > 0.1 and < 60 and var gap ? (long)(gap * 60) : 1;
        _filledAt = now;
        (frame.Sim, frame.Known, frame.Tick, frame.SessionTime, frame.SessionId, frame.SessionIndex) = (Sim, Known, _tick, now, _sessionId, 0);
        frame.LapLimit = _lapLimit;
        frame.TimeRemaining = _race && _phase < Green ? double.NaN : Math.Max(0, _end - now);
        frame.TimeOfDay = (float)(_timeOfDay + now - _clock);
        frame.CarCount = _grid.Count;
        frame.PlayerIndex = _me;
        _cars.AsSpan(0, _grid.Count).CopyTo(frame.Cars);
        frame.Weather = _weather;
        for (var i = 0; i < _reportCount; i++) frame.Report(_reports[i]);
        _reportCount = 0;
        // The garage cover for streams relies on it: also while nobody knows which car is ours.
        frame.Player.GarageScreenVisible = !_driving && _ownControl != InReplay;
        if (_me >= 0) FillPlayer(frame, now);
        (frame.Phase, frame.Flags) = (PhaseNow(), FlagsNow(frame));
        frame.PitsOpen = _session[SessionAt.Yellow] != 2;
    }

    private SessionPhase PhaseNow() => _phase switch
    {
        0 => SessionPhase.Garage,
        < 3 => SessionPhase.WarmUp,
        < Green => SessionPhase.Formation,
        // Every class can get its own green flag.
        Green when _race && _me >= 0 && _ownPhase is 3 or 4 && _grid[_me].Laps == 0 => SessionPhase.Formation,
        Over => SessionPhase.Checkered,
        _ => SessionPhase.Racing,
    };

    private TrackFlags FlagsNow(Frame frame)
    {
        var flags = TrackFlags.None;
        if (_phase == 4) flags |= TrackFlags.StartSet;
        if (_phase == Stopped) flags |= TrackFlags.Red;
        if (_phase == Over) flags |= TrackFlags.Checkered;
        if ((_phase == Green && Neutralised) || _phase == FullCourseYellow || (sbyte)_session[SessionAt.Yellow] is >= 1 and <= 5) flags |= TrackFlags.Caution;
        if (_blue) flags |= TrackFlags.Blue;
        // Only 1 is a yellow: 11 means clear, 2 and 3 come before the start and after the end. One behind us does not matter.
        if (frame.HasPlayer && frame.PlayerCar.Sector is >= 0 and var here && (_session[SessionAt.SectorFlags + here] == 1 || _session[SessionAt.SectorFlags + ((here + 1) % 3)] == 1))
            flags |= TrackFlags.Yellow;
        return flags == TrackFlags.None && _phase == Green ? TrackFlags.Green : flags;
    }

    /// <summary>Race control has the whole track under yellow, when the game has something beyond the engine's own signs.</summary>
    private protected virtual bool Neutralised => false;

    private protected void Report(GameReport report)
    {
        if (_reportCount < _reports.Length) _reports[_reportCount++] = report;
    }
}
