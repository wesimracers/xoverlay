using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The one thing most worth knowing about a car. Higher value = more important.</summary>
public enum CarStatus : byte
{
    None,
    /// <summary>First lap after a stop.</summary>
    OutLap,
    /// <summary>Clearly slower than usual without a flag to explain it.</summary>
    Slow,
    OffTrack,
    InPitLane,
    InPitBox,
    Stopped,
    /// <summary>Warned for cutting the track.</summary>
    CutWarning,
    /// <summary>Must repair damage (meatball flag).</summary>
    MustRepair,
    Penalty,
    Finished,
    /// <summary>Left the session.</summary>
    Gone,
    Disqualified,
}

/// <summary>The newest penalty of a car. Only LMU says kind and reason; iRacing just shows the black flag.</summary>
/// <param name="At">Session time at which it was given, NaN when the car has had none since we came.</param>
public readonly record struct PenaltyNote(PenaltyKind Kind, PenaltyReason Reason, double At, bool Served);

/// <summary>State of every car: penalties, pits, trouble. Also turns changes into events.</summary>
public sealed class CarStatusBoard : RaceModule
{
    /// <summary>Seconds. In recorded races cars blinked out of the world for up to 5 s, two in three minutes, and came back.</summary>
    private const double GoneAfter = 10, RetiredAfter = 120, StoppedAfter = 2, OffAfter = 0.5, OffForLong = 1.5, PaceWindow = 4, SameStory = 3;
    private const float Underway = 15;
    private readonly State[] _cars = new State[Frame.MaxCars];

    public CarStatusBoard(RaceState race) : base(race) => Reset();

    public CarStatus this[int car] => _cars[car].Status;

    /// <summary>
    /// It stands, limps or has been off the track for more than a moment, also while its state tells something else: who has
    /// crashed mostly has a repair flag too, and that comes first there.
    /// </summary>
    public bool IsInTrouble(int car) => _cars[car].Stopped || _cars[car].Slow || Race.Laps[car].Off >= OffForLong;

    /// <summary>
    /// Incident points of a car. Measured only where the game publishes them; for iRacing rivals an estimate from
    /// off-tracks, sudden stops and damage, and marked as one. LMU has no points: the number of contacts it reported.
    /// </summary>
    public Reading Incidents(int car)
    {
        if (PointsOf(car) is >= 0 and var points) return Reading.Measured(points);
        if (Frame.Sim == Sim.IRacing) return Reading.Estimated(_cars[car].Guess);
        if (Frame.Sim != Sim.LeMansUltimate) return Reading.Unknown;
        return Race.Session is { IsRace: true, SawStart: false } ? Reading.Estimated(_cars[car].Contacts) : Reading.Measured(_cars[car].Contacts);
    }

    /// <summary>The game's own number for the car, a whole team together, -1 when it gives none.</summary>
    internal int PointsOf(int car) => Frame.Cars[car].Incidents < 0 && car == Race.Me ? Frame.Player.Incidents : Frame.Cars[car].Incidents;

    /// <summary>Penalties this session, given minus served, -1 when unknown.</summary>
    public int OpenPenalties(int car) => _cars[car].Penalties.Known ? _cars[car].Penalties.Value : -1;

    public PenaltyNote LastPenalty(int car) => _cars[car].Note;

    /// <summary>A repair flag, a flat tyre where the game tells of one, or the end of his race by the stewards: the player comes in now, whatever the plan says.</summary>
    public bool MustComeIn => Race.Me >= 0 && !Race.Pits[Race.Me].IsIn
        && ((Frame.PlayerCar.Flags & CarFlags.Repair) != 0 || (Frame.Player.Trouble & CarTrouble.FlatTyre) != 0 || this[Race.Me] == CarStatus.Disqualified);

    /// <summary>
    /// In LMU and rFactor 2 the crew does nothing else at a stop as long as such a penalty is open. Seconds that LMU adds are served beside its work, and
    /// it does not always say which kind it is.
    /// </summary>
    public bool ServesFirst(int car) => OpenPenalties(car) > 0
        && (Info.Sim == Sim.RFactor2 || (Info.Sim == Sim.LeMansUltimate && LastPenalty(car).Kind is PenaltyKind.DriveThrough or PenaltyKind.StopAndGo));

    public override void Reset() => Array.Fill(_cars, State.New);

    public override void Forget(int car) => _cars[car] = State.New;

    public override void Update()
    {
        for (var i = 0; i < Frame.ReportCount; i++) Take(Frame.Reports[i]);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            if (Info.Driver(car) is not { IsPaceCar: false, IsSpectator: false }) continue;
            ref readonly var sample = ref Frame.Cars[car];
            ref var state = ref _cars[car];
            Watch(car, ref state, sample);
            var status = Judge(car, state, sample);
            if (status != state.Status || double.IsNaN(state.At)) (state.Status, state.At) = (status, Frame.SessionTime);
            state.Known = true;
        }
    }

    private CarStatus Judge(int car, in State state, in CarSample sample)
    {
        var (laps, pits) = (Race.Laps[car], Race.Pits[car]);
        var away = Frame.SessionTime - state.AwayFrom;
        if (state.Disqualified) return CarStatus.Disqualified;
        if (laps.Finished) return CarStatus.Finished;
        if (state.Out || (away > GoneAfter && !state.MayBeHome && Race.Session is { IsRace: true, Phase: >= SessionPhase.Racing })) return CarStatus.Gone;
        // It blinks: that is no news about the car. In practice a car that stays away is in the garage.
        if (!sample.InWorld) return away < GoneAfter ? state.Status : CarStatus.None;
        if (state.Penalties.Value > 0) return CarStatus.Penalty;
        if ((sample.Flags & CarFlags.Repair) != 0) return CarStatus.MustRepair;
        if ((sample.Flags & CarFlags.Warning) != 0) return CarStatus.CutWarning;
        if (state.Stopped) return CarStatus.Stopped;
        if (pits.InLane) return pits.Standing || sample.Spot == TrackSpot.PitStall ? CarStatus.InPitBox : CarStatus.InPitLane;
        if (laps.Off >= OffAfter) return CarStatus.OffTrack;
        if (state.Slow) return CarStatus.Slow;
        return (laps.RunningMarks & LapMarks.Out) != 0 ? CarStatus.OutLap : CarStatus.None;
    }

    private void Watch(int car, ref State state, in CarSample sample)
    {
        var now = Frame.SessionTime;
        var running = Race.Session is { Phase: SessionPhase.Racing } or { IsRace: false, Phase: < SessionPhase.Checkered } && !Race.Laps[car].Finished;
        var disqualified = sample.Outcome == CarOutcome.Disqualified || (sample.Flags & CarFlags.Disqualified) != 0;
        if (disqualified && !state.Disqualified && state.Known) Give(car, ref state, false, PenaltyKind.Disqualified, PenaltyReason.Unknown, float.NaN);
        state.Disqualified |= disqualified;
        var back = now - state.AwayFrom > SameStory;
        if (sample.InWorld) state.AwayFrom = double.NaN;
        else if (double.IsNaN(state.AwayFrom)) (state.AwayFrom, state.MayBeHome) = (now, Race.Session.MissedTheEnd);
        WatchRetirement(car, ref state, sample, running);
        if (!sample.InWorld)
        {
            state.Pace = float.NaN;
            return;
        }
        WatchPenalties(car, ref state, sample, back);
        state.Ran |= running && !Race.Pits[car].InLane;
        WatchStop(car, ref state, sample, running);
        WatchPace(car, ref state, sample, running);

        var off = Race.Laps[car].Off >= OffAfter;
        var broken = (sample.Flags & CarFlags.Repair) != 0;
        if (running && off && !state.Off) Blame(ref state, 1);
        if (running && broken && !state.Broken && state.Known) Blame(ref state, 4);
        (state.Off, state.Broken) = (off, broken);
    }

    private void WatchRetirement(int car, ref State state, in CarSample sample, bool running)
    {
        var retired = sample.Outcome == CarOutcome.Retired;
        if (state.Out && sample.InWorld && !retired)
        {
            state.Out = false;
            Race.Events.Add(RaceEventKind.BackUnderway, car);
        }
        // Who was never seen driving has not retired but not started, and the end of the race is no retirement.
        if (state.Out || state.Disqualified || !Race.Session.IsRace || !(retired || (running && state.Ran && Frame.SessionTime - state.AwayFrom > RetiredAfter))) return;
        state.Out = true;
        if (state.Known) Race.Events.Add(RaceEventKind.Retired, car);
    }

    private void WatchStop(int car, ref State state, in CarSample sample, bool running)
    {
        var pits = Race.Pits[car];
        if (pits.IsIn) state.Stopped = false;
        else if (state.Stopped)
        {
            if (LapPlace.Apart(sample.LapFraction, state.StopPlace) * Race.Track.AboutLength < Underway) return;
            state.Stopped = false;
            Race.Events.Add(RaceEventKind.BackUnderway, car);
        }
        // After a standing start everybody stands, and under a red flag again.
        else if (running && pits.Still >= StoppedAfter && !(Race.Session.TimeGone < 8) && (Frame.Flags & TrackFlags.Red) == 0)
        {
            (state.Stopped, state.StopPlace) = (true, sample.LapFraction);
            Blame(ref state, 2);
            Race.Events.Add(RaceEventKind.CarStopped, car);
        }
    }

    /// <summary>Compares the last four seconds with what the car usually needs for the same piece of track. On its way into and out of the pits it is slow for a good reason.</summary>
    private void WatchPace(int car, ref State state, in CarSample sample, bool running)
    {
        if (!running || sample.OnPitRoad || sample.Spot is not (TrackSpot.OnTrack or TrackSpot.OffTrack) || sample.SeenAt - Race.Pits[car].LeftAt < 20 || Race.Session.Neutralised || sample.LapsCompleted < 1)
        {
            (state.Slow, state.PaceAt, state.Pace) = (false, double.NaN, float.NaN);
            return;
        }
        var elapsed = sample.SeenAt - state.PaceAt;
        if (elapsed < PaceWindow) return;
        // Not PaceCurves.Seconds: it follows a slower car after a quarter of a lap, and a car that limps home would be a normal one.
        state.Pace = elapsed < PaceWindow * 2 ? (float)elapsed / Usual(Race.Curves.CellTimes(car), state.PaceFrom, sample.LapFraction) : float.NaN;
        (state.PaceFrom, state.PaceAt) = (sample.LapFraction, sample.SeenAt);
        state.Slow = state.Pace > 1.15f && state.Pace > (state.Slow ? 1.15f : 1.4f) * FieldPace();
    }

    /// <summary>Seconds the car needed for this piece in its own last laps. NaN when they are not known.</summary>
    private static float Usual(ReadOnlySpan<float> cells, float from, float to)
    {
        if (cells.IsEmpty) return float.NaN;
        var (at, end) = (from * cells.Length, (to < from ? to + 1 : to) * cells.Length);        // never more than two laps
        var seconds = 0f;
        while (at < end)
        {
            var next = MathF.Min(MathF.Floor(at) + 1, end);
            seconds += (next - at) * cells[(int)at % cells.Length];
            at = next;
        }
        return seconds;
    }

    /// <summary>In rain everybody is slower than usual: the middle car of the field.</summary>
    private float FieldPace()
    {
        Span<float> paces = stackalloc float[Frame.MaxCars];
        var count = 0;
        foreach (ref readonly var state in _cars.AsSpan())
            if (state.Pace > 0) paces[count++] = state.Pace;
        paces[..count].Sort();
        return paces[(count - 1) / 2];
    }

    /// <summary>LMU and rFactor 2 count the open penalties, iRacing shows the black flag until the penalty is served.</summary>
    private void WatchPenalties(int car, ref State state, in CarSample sample, bool back)
    {
        var open = sample.PenaltyCount >= 0 ? sample.PenaltyCount : Frame.Sim == Sim.IRacing ? (sample.Flags & CarFlags.Black) != 0 ? 1 : 0 : -1;
        if (open is < 0 or > 20) return;
        // iRacing takes the flag away when the driver leaves and after the race: that is not a served penalty.
        if (back || Race.Laps[car].Finished) state.Penalties = default;
        if (!state.Penalties.Take(open, Race.Now, 1, out var before)) return;
        for (var i = before; i < open; i++) Give(car, ref state, false, PenaltyKind.Unknown, PenaltyReason.Unknown, float.NaN);
        for (var i = open; i < before; i++) Serve(car, ref state, false);
    }

    private void Take(in GameReport report)
    {
        if ((uint)report.Car >= (uint)_cars.Length) return;
        ref var state = ref _cars[report.Car];
        if (report.Kind == GameReportKind.PenaltyGiven) Give(report.Car, ref state, true, report.Penalty, report.Reason, report.Value);
        else if (report.Kind == GameReportKind.PenaltyServed) Serve(report.Car, ref state, true);
        else if (report.Kind == GameReportKind.Contact)
        {
            // Two cars that rub along each other report it again and again.
            if (!(Frame.SessionTime - state.ContactAt < SameStory)) state.Contacts++;
            state.ContactAt = Frame.SessionTime;
        }
    }

    private void Give(int car, ref State state, bool byText, PenaltyKind kind, PenaltyReason reason, float seconds)
    {
        var again = state.Given.Heard(byText, Frame.SessionTime);
        if (byText || !again) state.Note = new PenaltyNote(kind, reason, Frame.SessionTime, false);
        if (!again) Race.Events.Add(RaceEventKind.PenaltyGiven, car, value: seconds);
    }

    private void Serve(int car, ref State state, bool byText)
    {
        state.Note = state.Note with { Served = true };
        if (!state.Served.Heard(byText, Frame.SessionTime)) Race.Events.Add(RaceEventKind.PenaltyServed, car);
    }

    /// <summary>iRacing counts what happens in a row as its worst part: off the track, then a contact = 4, not 5.</summary>
    private void Blame(ref State state, int points)
    {
        var row = Frame.SessionTime - state.BlamedAt < 10;
        var worst = row ? Math.Max(points, state.Blamed) : points;
        state.Guess += worst - (row ? state.Blamed : 0);
        (state.Blamed, state.BlamedAt) = (worst, Frame.SessionTime);
    }

    /// <summary>The text and the counter of the game tell the same story a moment apart: one penalty, one event.</summary>
    private struct Echo
    {
        private double _at;
        /// <summary>Told once so far: above 0 by text, below 0 by the counter.</summary>
        private int _open;

        /// <summary>True when this is only the other half of what is known already.</summary>
        public bool Heard(bool byText, double now)
        {
            if (!(now - _at < SameStory)) _open = 0;
            var again = byText ? _open < 0 : _open > 0;
            _open += byText ? 1 : -1;
            _at = now;
            return again;
        }
    }

    private struct State
    {
        public static readonly State New = new() { At = double.NaN, AwayFrom = double.NaN, PaceAt = double.NaN, Pace = float.NaN, BlamedAt = double.NaN, ContactAt = double.NaN, Note = new(PenaltyKind.Unknown, PenaltyReason.Unknown, double.NaN, false) };

        /// <summary>Known = seen before, so that a change is news. Ran = seen driving. Out = retired. MayBeHome = nobody knows whether it had finished when it went.</summary>
        public bool Known, Ran, Out, MayBeHome, Disqualified, Stopped, Slow, Off, Broken;
        public CarStatus Status;
        public double At, AwayFrom, PaceAt, BlamedAt, ContactAt;
        /// <summary>Pace: time for the last piece of track against the usual one, 1 = as always.</summary>
        public float StopPlace, PaceFrom, Pace, Guess;
        public int Blamed, Contacts;
        public Steady<int> Penalties;
        public Echo Given, Served;
        public PenaltyNote Note;
    }
}
