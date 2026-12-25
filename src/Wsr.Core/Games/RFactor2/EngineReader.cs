using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// Reads the tables of rFactor 2's engine, on which Le Mans Ultimate is built: a timing table with a row for every car, five
/// times a second, and a table with the instruments of every car, 50 or 100 times. Where the tables lie, how a whole copy of
/// them is taken while the game keeps writing, and what is special is up to the reader of each game.
/// </summary>
/// <param name="now">Our own steady clock in seconds.</param>
/// <param name="library">Knows the wheelbase of the cars.</param>
public abstract partial class EngineReader(Func<double> now, ICarLibrary? library) : IGameReader
{
    /// <summary>Seconds between two looks for the game's memory, and until we say that there is none. While a game starts it has nothing to show either.</summary>
    private const double LookEverySeconds = 1, SilentSeconds = 60;
    private double _nextLook = double.NegativeInfinity, _waitingSince = double.NaN;
    /// <summary>The green flag; higher numbers are later parts of the session. Not known at first: the engine also writes 9, which is no part of it.</summary>
    private const int NotKnown = -1, Green = 5, FullCourseYellow = 6, Stopped = 7, Over = 8;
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
    private int _sessionNumber = -1, _network, _serverAddress, _me = -1, _reportCount, _strange;
    /// <summary>Clock of the newest timing table, which can be that of a replay, and of the newest instruments of the player's car.</summary>
    private double _clock = double.NaN, _carClock = double.NaN;
    /// <summary>Time of the running session: of its newest timing table, and of the last reading we handed out.</summary>
    private double _lastClock, _filledAt = double.NaN;
    private bool _hasMine, _isReplay;

    // What the session table said.
    private int _phase = NotKnown, _lapLimit;
    private double _end, _length, _timeOfDay, _greenAt = double.NaN;
    private bool _race, _driving;
    private WeatherSample _weather;

    // Where the player's car is, moved on between two timing tables.
    private double _place = double.NaN, _placeAt;

    public abstract Sim Sim { get; }

    public abstract IReadOnlyList<string> ProcessNames { get; }

    public abstract IReadOnlyList<(string Name, IGameMemory Memory)> Blocks { get; }

    public virtual nint NewsEvent => 0;

    public RaceInfo Info { get; private set; } = RaceInfo.Empty;

    public string? Problem { get; private set; }

    private const string UnknownForm = "This version of the game sends its data in a form we do not know yet. Please look for an update of wesimracers.";
    private const string Replay = "The game shows a replay. Overlays and engineer come back when you join a session.";

    private protected Grid Grid => _grid;

    /// <summary>The driver sits in the car, not in front of the garage screens. Any thread.</summary>
    public bool Driving => Volatile.Read(ref _driving);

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

    /// <summary>How often a copy is tried before it waits for the next look.</summary>
    private protected const int Attempts = 3;

    private protected double Now => now();

    private protected abstract bool TryOpenMemory();

    private protected abstract void CloseMemory();

    /// <summary>The memory is open and as large as we know it.</summary>
    private protected abstract bool HasMemory { get; }

    /// <summary>What the driver has to do when the game runs and shows nothing.</summary>
    private protected abstract string WhenSilent { get; }

    /// <summary>The tables as they are right now, while the game keeps writing.</summary>
    private protected abstract ReadOnlySpan<byte> SessionTable { get; }

    private protected abstract ReadOnlySpan<byte> TimingTable { get; }

    private protected abstract ReadOnlySpan<byte> InstrumentTable { get; }

    private protected abstract int InstrumentRows { get; }

    /// <summary>Copies a piece of a table so that all of it is from one update. False when the game was writing just now: try again at the next look.</summary>
    private protected abstract bool TryCopy(ReadOnlySpan<byte> from, Span<byte> to);

    /// <summary>What tells one car of the player from another, empty when unknown.</summary>
    private protected abstract ReadOnlySpan<byte> CarOf(ReadOnlySpan<byte> timing, ReadOnlySpan<byte> instruments);

    /// <summary>Copies what else belongs to this update. False = try the whole update again at the next look, so that nothing of it is lost.</summary>
    private protected virtual bool TryCopyMore() => true;

    /// <summary>A new timing table has been taken in: what else does this game say?</summary>
    /// <param name="standing">The player has a car and it stands still.</param>
    private protected abstract void TakeMore(bool standing);

    /// <param name="sameSession">For the game it is still the same one: the driver only took another car.</param>
    /// <param name="sameEvent">The next session of the same race weekend, not another track or server.</param>
    private protected abstract void SessionChanged(bool sameSession, bool sameEvent, bool sameCar);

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
        else if (_isReplay || !TakeMine())
        {
            return ReadResult.Nothing;
        }
        Fill(frame);
        return ReadResult.Fresh;
    }

    public void GoOnFrom(RaceInfo earlier, IReadOnlyList<int> places)
    {
        _grid.Arrange(places, earlier.Drivers);
        ArrangeClasses(earlier);
        Array.Fill(_cars, CarSample.Unknown);
        for (var car = 0; car < _drivers.Length; car++) _drivers[car] = earlier.Driver(car);
        // Somebody who comes to a running race cannot see how long it is.
        if (_race && double.IsNaN(_greenAt) && earlier.Session(0) is { TimeLimit: > 0 and var length }) _greenAt = _end - length;
        // The next look takes the whole table in again.
        (_clock, _factsOld) = (double.NaN, true);
    }

    /// <summary>False = nothing there yet; it says so in <see cref="Problem"/> when that lasts.</summary>
    private bool TryOpen()
    {
        if (HasMemory) return true;
        if (Now < _nextLook) return false;
        _nextLook = Now + LookEverySeconds;
        if (TryOpenMemory())
        {
            (_waitingSince, Problem) = (double.NaN, HasMemory ? null : UnknownForm);
            if (!HasMemory) CloseMemory();
        }
        else if (double.IsNaN(_waitingSince)) _waitingSince = Now;
        else if (Now - _waitingSince > SilentSeconds) Problem = WhenSilent;
        return HasMemory;
    }

    public virtual void Close()
    {
        // The session can go on when the game comes back, so everything about it stays.
        (_clock, _carClock, _hasMine, _driving) = (double.NaN, double.NaN, false, false);
        (_waitingSince, _nextLook, Problem) = (double.NaN, double.NegativeInfinity, null);
        CloseMemory();
    }

    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    /// <summary>The instruments of the player's car, when they are newer than the last ones.</summary>
    private bool TakeMine()
    {
        if (_me < 0 || !HasInstruments(_grid[_me])) return false;
        var table = Instruments(_grid[_me].CarRow);
        return !Raw.Double(table, CarAt.Clock).Equals(_carClock) && TryCopy(table, _mine) && UseMine();
    }

    /// <summary>Instruments of another session, or of a car that nobody simulates any more, keep standing in the memory.</summary>
    private bool UseMine()
    {
        _carClock = Raw.Double(_mine, CarAt.Clock);
        _hasMine = Math.Abs(_carClock - _clock) < 1;
        return _hasMine;
    }

    private ReadOnlySpan<byte> Instruments(int row) => InstrumentTable.Slice(row * CarAt.Bytes, CarAt.Bytes);

    /// <summary>Finds the row of a car again when somebody has left and the rows behind him have moved up, which happens at any time.</summary>
    private bool HasInstruments(Grid.Entry entry)
    {
        if (entry.CarRow < 0 || entry.CarRow >= InstrumentRows || Raw.Int(Instruments(entry.CarRow), CarAt.Slot) != entry.Slot) entry.CarRow = RowOf(entry.Slot);
        return entry.CarRow >= 0;
    }

    /// <summary>First everything of an update is copied, then it is looked at: what cannot be read whole now is read again at the next look.</summary>
    private bool TakeTiming()
    {
        var (count, clock, length) = (Raw.Int(_session, SessionAt.Cars), Raw.Double(_session, SessionAt.Clock), Raw.Double(_session, SessionAt.TrackLength));
        if (count < 0 || count > TimingTable.Length / RowAt.Bytes || !(length is > 100 and < 100_000) || !double.IsFinite(clock) || _session[SessionAt.Phase] > 9)
        {
            if (++_strange == StrangeReadings) Problem = UnknownForm;
            return false;
        }
        var rows = _rows.AsSpan(0, count * RowAt.Bytes);
        if (!TryCopy(TimingTable[..rows.Length], rows) || !Raw.Double(SessionTable, SessionAt.Clock).Equals(clock)) return false;
        _isReplay = ShowsReplay(rows);
        (_strange, Problem) = (0, _isReplay ? Replay : null);
        if (_isReplay)
        {
            // Its cars and its clock are not those of the running session, which goes on afterwards.
            (_clock, _sessionId) = (clock, _sessionId == 0 ? NextSessionId() : _sessionId);
            return true;
        }
        var (own, instruments) = FindOwn(rows);
        if ((instruments >= 0 && !TryCopy(Instruments(instruments), _mine)) || !TryCopyMore()) return false;
        _length = length;
        var isHere = own >= 0 && (sbyte)rows[own + RowAt.Control] != Remote;
        NoticeSession(clock, isHere ? CarOf(rows.Slice(own, RowAt.Bytes), instruments < 0 ? default : _mine) : default);
        _clock = clock;
        if (instruments >= 0) UseMine();
        else (_hasMine, _carClock) = (false, double.NaN);
        TakeSession(rows, clock);
        TakeCars(rows, own);
        TakeMore(_me >= 0 && _cars[_me].Speed < 1);
        CheckFacts();
        if (_factsOld) WriteFacts();
        return true;
    }

    private static bool ShowsReplay(ReadOnlySpan<byte> rows)
    {
        for (var at = RowAt.Control; at < rows.Length; at += RowAt.Bytes)
            if (rows[at] == InReplay) return true;
        return false;
    }

    /// <summary>
    /// The player's row in the timing table, and that of his instruments: the rows of the two are in a different order, only the
    /// slot joins them. Two rows of the timing table can be marked as his for a while: the one with living instruments is right.
    /// </summary>
    private (int At, int Instruments) FindOwn(ReadOnlySpan<byte> rows)
    {
        var (own, instruments, newest) = (-1, -1, double.NegativeInfinity);
        for (var at = 0; at < rows.Length; at += RowAt.Bytes)
        {
            if (!Raw.Flag(rows, at + RowAt.IsPlayer)) continue;
            var row = RowOf(Raw.Int(rows, at + RowAt.Slot));
            var seen = row < 0 ? -1 : Raw.Double(Instruments(row), CarAt.Clock);
            if (seen > newest) (own, instruments, newest) = (at, row, seen);
        }
        return (own, instruments);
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
    /// player's car is not known (just reconnected, spectating, a team mate drives) nothing is concluded from that, and neither
    /// from a server that the game does not name at the moment: a race that is forgotten by mistake is lost.
    /// </summary>
    private void NoticeSession(double clock, ReadOnlySpan<byte> car)
    {
        var (number, network) = (Raw.Int(_session, SessionAt.Session), _session[SessionAt.Network]);
        var address = Raw.Int(_session, SessionAt.ServerAddress) is not 0 and var server ? server ^ Raw.Short(_session, SessionAt.ServerPort) : _serverAddress;
        var elsewhere = IsOther(_track, Raw.Text(_session, SessionAt.TrackName, 64)) | IsOther(_server, Raw.Text(_session, SessionAt.ServerName, 32)) | network != _network
            | (_serverAddress != 0 && address != _serverAddress);
        var otherCar = IsOther(_carName, car);
        var sameEvent = !elsewhere && number > _sessionNumber;
        var goesOn = !elsewhere && number == _sessionNumber && clock > _lastClock - 5;
        (_sessionNumber, _network, _serverAddress, _lastClock) = (number, network, address, clock);
        if (goesOn && !otherCar) return;
        _sessionId = NextSessionId();
        _grid.Clear();
        _own.Forget();
        Array.Fill(_cars, CarSample.Unknown);
        (_reportCount, _phase, _place, _greenAt, _sessionLength, _factsOld) = (0, NotKnown, double.NaN, double.NaN, double.NaN, true);
        if (elsewhere) ForgetLane();
        SessionChanged(goesOn, sameEvent, !otherCar);
    }

    private long NextSessionId() => ((long)Sim << 56) | ++_sessions;

    /// <summary>Remembers a text. True when it was known and has changed.</summary>
    private static bool IsOther(Grid.Label known, ReadOnlySpan<byte> text)
    {
        var wasKnown = !known.Is([]);
        return !text.IsEmpty && known.Take(text) && wasKnown;
    }

    private void TakeSession(ReadOnlySpan<byte> rows, double clock)
    {
        _race = _sessionNumber >= FirstRace;
        _driving = Raw.Flag(_session, SessionAt.Driving);
        _phase = PhaseOf(rows);
        _lapLimit = Raw.Int(_session, SessionAt.LapLimit) is > 0 and < (int)NoLimit and var laps ? laps : -1;
        _end = EndOf(_session, clock) is > 0 and < NoLimit and var end ? end : double.NaN;
        if (_race && _phase >= Green && double.IsNaN(_greenAt) && MostLaps(rows) == 0) _greenAt = GreenFlag(rows);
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

    /// <summary>
    /// 9 only says that the driver looks at a menu, perhaps for a whole stint of his team mate. How far the race is then shows
    /// the car that leads it, and that laps have been driven.
    /// </summary>
    private int PhaseOf(ReadOnlySpan<byte> rows)
    {
        if (_session[SessionAt.Phase] <= Over) return _session[SessionAt.Phase];
        var phase = _phase;
        for (var at = 0; at < rows.Length; at += RowAt.Bytes)
            if (rows[at + RowAt.Place] == 1 && rows[at + RowAt.Phase] <= Over) phase = rows[at + RowAt.Phase];
        return !_race || MostLaps(rows) > 0 ? Math.Max(phase, Green) : phase;
    }

    private static int MostLaps(ReadOnlySpan<byte> rows)
    {
        var most = 0;
        for (var at = RowAt.Laps; at < rows.Length; at += RowAt.Bytes) most = Math.Max(most, Raw.Short(rows, at));
        return most;
    }

    /// <summary>
    /// Everybody's first lap begins with the green flag, and a timed race lasts whole minutes from there. A class can start
    /// later, and so can a guest: the earliest one is right. NaN when no first lap fits.
    /// </summary>
    private double GreenFlag(ReadOnlySpan<byte> rows)
    {
        var green = double.NaN;
        for (var at = RowAt.LapStart; at < rows.Length; at += RowAt.Bytes)
            if (Raw.Double(rows, at) is > 0 and var start && !(start >= green) && Math.Abs(_end - start - WholeMinutes(_end - start)) < 1) green = start;
        return green;
    }

    private static double WholeMinutes(double seconds) => Math.Round(seconds / 60) * 60;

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
        frame.Clear();
        if (_isReplay)
        {
            // The running session stands still meanwhile; nobody takes the cars of the replay for real ones.
            (frame.Sim, frame.Tick, frame.SessionTime, frame.SessionId, frame.ReplayTime) = (Sim, ++_tick, _filledAt, _sessionId, _clock);
            frame.Player.InReplay = true;
            return;
        }
        var now = _hasMine ? _carClock : _clock;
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
        frame.Player.GarageScreenVisible = !_driving;
        if (_me >= 0) FillPlayer(frame, now);
        (frame.Phase, frame.Flags) = (PhaseNow(), FlagsNow(frame));
        frame.PitsOpen = _session[SessionAt.Yellow] != 2;
    }

    private SessionPhase PhaseNow() => _phase switch
    {
        NotKnown => SessionPhase.Unknown,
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
