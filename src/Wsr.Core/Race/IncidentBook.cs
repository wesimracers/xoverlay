using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// The player's incidents, close calls and the budget left before a penalty. Each one is stored with everything that was
/// true at that moment, so that patterns can be found later. It never blames and never says "caused by".
/// </summary>
public sealed class IncidentBook : RaceModule
{
    /// <summary>Seconds. Trouble is over when nothing was seen for so long, after an incident a little later: what follows from it still belongs to it.</summary>
    private const double Calm = 5, CalmAfterIncident = 10, LongestStory = 30, OffFor = 0.3, LookEvery = 0.2, ReckonEvery = 10;
    /// <summary>LMU and rFactor 2 give a contact a strength without a unit. 365 is known to have left a dent.</summary>
    private const float LightContact = 200;
    /// <summary>Close calls of the same place that count in one session. More is the way this driver takes the corner.</summary>
    private const int MostAtOnePlace = 3;
    /// <summary>Degrees and seconds from which on a caught slide is worth keeping.</summary>
    private const float BigSlide = 8, LongSlide = 0.3f;
    /// <summary>LMU counts track limits in quarters of a point.</summary>
    private const float Quarter = 0.25f;
    /// <summary>Normal incidents per hour and how many points they cost, and the same for track limits in quarters of a point.</summary>
    private const double IncidentsPerHour = 3, CutsPerHour = 1.5;
    private static readonly float[] UsualPoints = [0, 0.5f, 0.15f, 0, 0.35f, 0, 0, 0, 0], UsualCuts = [0, 0.6f, 0.25f, 0, 0.15f, 0, 0, 0, 0];

    private readonly IncidentTape _tape = new();
    private readonly IncidentPlaces _places;
    private readonly IncidentBumper _bumper = new();
    private readonly int[] _counts = new int[IncidentBudget.MostPoints + 1];
    /// <summary>The trouble that goes on: when it began and when something was last seen of it (our clock), everything that was true at the beginning, what was seen in the two seconds before and since then.</summary>
    private double _storyFrom, _storyLast, _reportedAt;
    private Moment _began;
    private Signs _before, _seen;
    /// <summary>What the game called it, and its place in the list as soon as the game has counted it.</summary>
    private IncidentCause _storyCause;
    private int _storyRecord;
    private double _drivenAt, _offFrom, _slideSeen, _nextLook, _nextReckoning, _countedAt;
    private bool _offTold;
    /// <summary>The number of points at the last look, and how many the newest incident has cost.</summary>
    private int _counted, _newest;

    public IncidentBook(RaceState race) : base(race)
    {
        _places = new IncidentPlaces(race);
        Reset();
    }

    /// <summary>Points that count towards the limit (the team's in team races), -1 when the game has none.</summary>
    public int Points { get; private set; } = -1;
    /// <summary>Points at which the next penalty comes, -1 when there is no limit.</summary>
    public int NextPenaltyAt { get; private set; } = -1;
    public int DisqualifyAt { get; private set; } = -1;
    /// <summary>Points left before the next penalty, -1 when there is no limit.</summary>
    public int Left => NextPenaltyAt < 0 || Points < 0 ? -1 : Math.Max(0, NextPenaltyAt - Points);
    /// <summary>LMU: track-limit points and their limit, NaN elsewhere.</summary>
    public float TrackLimitPoints { get; private set; } = float.NaN;
    public float TrackLimitAt { get; private set; } = float.NaN;

    /// <summary>
    /// Chance to reach the next penalty before the flag at the present rate, counted as events per hour. NaN without a limit,
    /// outside of races, and before two incidents: one is no rate.
    /// </summary>
    public float PenaltyChance { get; private set; } = float.NaN;
    /// <summary>Lap on which the points will probably be gone, also when that is after the flag. Unknown whenever <see cref="PenaltyChance"/> is.</summary>
    public Reading GoneAtLap { get; private set; } = Reading.Unknown;

    /// <summary>Incidents and close calls of this session, oldest first. Every change gives a new list.</summary>
    public IReadOnlyList<IncidentRecord> Session { get; private set; } = [];
    /// <summary>Places on this track where things keep happening to this driver, strongest first. Only a <see cref="HotSpot.Proven"/> one is a hot spot.</summary>
    public IReadOnlyList<HotSpot> HotSpots { get; private set; } = [];
    /// <summary>A proven hot spot is coming up within ten seconds and today's conditions match it. On two laps, then not again before the conditions have changed.</summary>
    public HotSpot? Approaching { get; private set; }

    public override void Reset()
    {
        _tape.Clear();
        _places.Clear();
        _bumper.Clear();
        Array.Clear(_counts);
        (Points, NextPenaltyAt, DisqualifyAt, _counted, _newest) = (-1, -1, -1, -1, 0);
        (TrackLimitPoints, TrackLimitAt, PenaltyChance, GoneAtLap) = (float.NaN, float.NaN, float.NaN, Reading.Unknown);
        (Session, HotSpots, Approaching) = ([], [], null);
        (_drivenAt, _offFrom, _countedAt, _reportedAt) = (double.NaN, double.NaN, double.NaN, double.NaN);
        (_slideSeen, _nextLook, _nextReckoning, _offTold) = (double.NegativeInfinity, 0, 0, false);
        CloseStory();
    }

    private void CloseStory() => (_storyFrom, _storyLast, _seen, _storyCause, _storyRecord) = (double.NaN, double.NaN, Signs.None, IncidentCause.Unknown, -1);

    public override void Store() => _places.Store(Session);

    public override void Update()
    {
        if (Race.Me is not (>= 0 and var me)) return;
        if (_places.Open(me)) HotSpots = _places.Find(Session);
        TakePoints(me);
        Watch(me);
        TakeSlides();
        TakeReports(me);
        FollowStory();
        if (Race.Now < _nextLook) return;
        _nextLook = Race.Now + LookEvery;
        var worthIt = Race.Session is { Phase: SessionPhase.Racing, Neutralised: false, Kind: not SessionKind.Qualifying } && !Race.Pits[me].InLane && Frame.Cars[me].LapsCompleted >= 1 && Frame.Player.Speed > 10;
        Approaching = worthIt ? _places.Approaching(me, Gap(Race.Relative.Ahead), Gap(Race.Relative.Behind)) : null;
    }

    // ---- the budget ----

    private void TakePoints(int me)
    {
        var (player, rules) = (Frame.Player, Info.Rules);
        Points = rules.TeamRacing && player.TeamIncidents >= 0 ? player.TeamIncidents : player.Incidents;
        DisqualifyAt = rules.IncidentDisqualifyAt;
        NextPenaltyAt = Points < 0 ? -1 : NextLimit(Points, rules);
        (TrackLimitPoints, TrackLimitAt) = (Frame.Cars[me].TrackLimitPoints, rules.TrackLimitAt);
        var quarters = Points < 0 && TrackLimitAt > 0 && TrackLimitPoints >= 0;
        var (now, limit) = quarters ? ((int)MathF.Round(TrackLimitPoints / Quarter), (int)MathF.Round(TrackLimitAt / Quarter)) : (Points, NextPenaltyAt);
        if (now < 0) return;
        // Above the limit the next multiple of it counts.
        if (quarters) limit *= (now / Math.Max(1, limit)) + 1;
        if (Count(now)) _nextReckoning = 0;
        if (Race.Now < _nextReckoning) return;
        _nextReckoning = Race.Now + ReckonEvery;
        Reckon(me, limit < 0 ? -1 : limit - now, quarters ? UsualCuts : UsualPoints, quarters ? CutsPerHour : IncidentsPerHour);
    }

    private static int NextLimit(int points, EventRules rules)
    {
        var next = points < rules.IncidentPenaltyAt ? rules.IncidentPenaltyAt : rules is { IncidentPenaltyAt: > 0, IncidentPenaltyEvery: > 0 } ? points + rules.IncidentPenaltyEvery - ((points - rules.IncidentPenaltyAt) % rules.IncidentPenaltyEvery) : -1;
        return next < 0 || (rules.IncidentDisqualifyAt > 0 && rules.IncidentDisqualifyAt < next) ? rules.IncidentDisqualifyAt : next;
    }

    /// <summary>
    /// Every rise is an incident of that size. What rises again within ten seconds is the same one: iRacing counts a slide off
    /// the track that ends in a contact as 1 and then 3 more. True when the number has changed.
    /// </summary>
    private bool Count(int now)
    {
        var before = _counted;
        _counted = now;
        if (before < 0)
        {
            // We came later: only the sum is known, so it is taken for incidents of the usual size.
            if (Race.Session is { IsRace: true, SawStart: false }) _counts[2] += now / 2;
            return true;
        }
        if (now <= before) return now < before;
        var added = now - before;
        if (Race.Now - _countedAt < CalmAfterIncident && _newest + added <= IncidentBudget.MostPoints)
        {
            _counts[_newest]--;
            added += _newest;
        }
        _newest = Math.Min(added, IncidentBudget.MostPoints);
        _counts[_newest]++;
        _countedAt = Race.Now;
        return true;
    }

    private void Reckon(int me, int left, ReadOnlySpan<float> usual, double perHour)
    {
        (PenaltyChance, GoneAtLap) = (float.NaN, Reading.Unknown);
        var (gone, togo) = (Race.Session.TimeGone / 3600, SecondsToGo(me) / 3600);
        var incidents = 0;
        foreach (var count in _counts) incidents += count;
        if (left < 0 || incidents < 2 || Race.Session is not { IsRace: true, Racing: true } || !(gone >= 0) || !(togo >= 0)) return;
        PenaltyChance = (float)IncidentBudget.Chance(left, gone, togo, _counts, usual, perHour);
        var laps = IncidentBudget.HoursLeft(left, gone, _counts, usual, perHour) * 3600 / LapSeconds(me);
        GoneAtLap = Reading.Estimated((float)Math.Floor(Frame.Cars[me].Lap + Frame.Cars[me].LapFraction + laps));
    }

    /// <summary>Until the player takes the flag, NaN when unknown.</summary>
    private double SecondsToGo(int me) =>
        !float.IsNaN(Race.Finish.SecondsToGo) ? Race.Finish.SecondsToGo
        : !double.IsNaN(Race.Session.TimeLeft) ? Race.Session.TimeLeft
        : Frame.LapLimit > 0 ? (Frame.LapLimit - Frame.Cars[me].RaceDistance) * LapSeconds(me) : double.NaN;

    private float LapSeconds(int me)
    {
        var pace = Race.Pace[me].Now;
        return !float.IsNaN(pace) ? pace : Race.Curves.Seconds(me, 0, 0.5f).Value + Race.Curves.Seconds(me, 0.5f, 1).Value;
    }

    // ---- what happens ----

    private static float Gap(ReadOnlySpan<RelativeRow> rows) => rows.Length > 0 ? MathF.Abs(rows[0].Interval) : float.NaN;

    /// <summary>Writes the tape and notices trouble that no game reports.</summary>
    private void Watch(int me)
    {
        ref readonly var mine = ref Frame.Cars[me];
        var player = Frame.Player;
        if (player.Driving) _drivenAt = Race.Now;
        if (!player.Driving || !mine.InWorld || Race.Pits[me].InLane)
        {
            _bumper.Clear();
            _offFrom = double.NaN;
            _places.Follow(me, Signs.None, float.NaN, float.NaN, counts: false);
            return;
        }
        var (now, ahead, behind) = (Race.Now, Gap(Race.Relative.Ahead), Gap(Race.Relative.Behind));
        var signs = Look(mine, player);
        _tape.Note(new Moment(now, mine.Lap, mine.LapFraction, player.Speed, player.Throttle, player.Brake, Race.Driving.RearSlip, ahead, behind, signs));
        if (now - _offFrom >= OffFor)
        {
            if (!_offTold)
            {
                _offTold = true;
                Trouble(_offFrom, Signs.Off);
                Race.Events.Add(RaceEventKind.OffTrack, me);
            }
            Trouble(now, Signs.Off);
        }
        if ((signs & Signs.Bumper) != 0) Trouble(now, Signs.Bumper);
        var counts = Race.Session is { Racing: true, Neutralised: false } && double.IsNaN(_storyFrom) && player.Speed > 5;
        _places.Follow(me, signs, ahead, behind, counts);
    }

    private Signs Look(in CarSample mine, PlayerSample player)
    {
        var signs = Signs.None;
        var (kerb, loose) = (Race.Driving.OnKerb, 0);
        foreach (var ground in player.Ground)
        {
            kerb |= ground == GroundKind.Kerb;
            if (ground is GroundKind.Grass or GroundKind.Gravel) loose++;
        }
        if (kerb) signs |= Signs.Kerb;
        if (Race.Driving.Bottoming) signs |= Signs.Floor;
        if (player.Beside is not (SideBySide.Unknown or SideBySide.Clear)) signs |= Signs.Beside;
        if (player.Brake > 0.5f) signs |= Signs.Brake;
        // Off the throttle in the middle of a corner.
        if (player.Throttle < 0.2f && player.Brake < 0.05f && MathF.Abs(player.YawRate * player.Speed) > 5 && _tape.At(Race.Now - 0.3).Throttle > 0.6f) signs |= Signs.Lift;
        // In the formation lap and behind the safety car everybody drives nose to tail, on ovals all the time.
        if (Race.Session is not { Racing: true, Neutralised: false } || Info.Track.IsOval) _bumper.Clear();
        else if (_bumper.Backed(Race, player)) signs |= Signs.Bumper;
        var off = (mine.Spot == TrackSpot.OffTrack || loose >= 2) && player.Speed > 10;
        if (off) signs |= Signs.Off;
        if (!off) (_offFrom, _offTold) = (double.NaN, false);
        else if (double.IsNaN(_offFrom)) _offFrom = Race.Now;
        return signs;
    }

    /// <summary>A slide is told when it is over.</summary>
    private void TakeSlides()
    {
        var slides = Race.Driving.Slides;
        for (var i = slides.Count - 1; i >= 0 && slides[i].Clock > _slideSeen; i--) Take(slides[i]);
        if (slides.Count > 0) _slideSeen = Math.Max(_slideSeen, slides[^1].Clock);
    }

    internal void Take(in Slide slide)
    {
        if (Race.Now - slide.Clock > CalmAfterIncident || (!slide.Spin && slide.Seconds < LongSlide && slide.PeakAngle < BigSlide)) return;
        var sign = slide.Spin ? Signs.Spin : Signs.Slide;
        var before = slide.Cause switch { SlideCause.Power => Signs.Power, SlideCause.Braking => Signs.Brake, SlideCause.LiftOff => Signs.Lift, SlideCause.Kerb => Signs.Kerb, _ => Signs.None };
        _tape.Mark(slide.Clock, before | sign);
        // The game may have counted it already: then only now it is known where it began.
        var earlier = _storyRecord >= 0 && slide.Clock < _storyFrom;
        Trouble(slide.Clock, sign);
        if (earlier) Replace(Describe(false, Session[_storyRecord].Points, Session[_storyRecord].Cause));
        // iRacing counts a spin itself.
        if (slide.Spin && Points < 0) Happen(Race.Me, -1, IncidentCause.LossOfControl, -1);
    }

    private void TakeReports(int me)
    {
        // Somebody else drives the car, or nobody.
        if (!(Race.Now - _drivenAt < CalmAfterIncident)) return;
        for (var i = 0; i < Frame.ReportCount; i++)
        {
            ref readonly var report = ref Frame.Reports[i];
            if (report.Car != me && report.Other != me) continue;
            var other = report.Car == me ? report.Other : report.Car;
            switch (report.Kind)
            {
                case GameReportKind.Incident when report.Car == me:
                    if (report.Cause is IncidentCause.CarContact or IncidentCause.WallContact) _tape.Mark(Race.Now, Signs.Contact);
                    Happen(me, (int)report.Value, report.Cause, other);
                    break;
                case GameReportKind.Contact:
                    _tape.Mark(Race.Now, Signs.Contact);
                    Trouble(Race.Now, Signs.Contact);
                    _storyCause = report.Cause != IncidentCause.Unknown ? report.Cause : other >= 0 ? IncidentCause.CarContact : IncidentCause.WallContact;
                    // iRacing tells a touch that costs nothing, and without a strength.
                    if (report.Value >= LightContact) Happen(me, -1, _storyCause, other);
                    break;
                // It was no light touch then. When nothing was seen before, nobody knows when and where it happened.
                case GameReportKind.Damage when report.Car == me && _storyRecord < 0 && !double.IsNaN(_storyFrom):
                    Happen(me, -1, CauseSoFar, -1);
                    break;
                case GameReportKind.TrackLimits when report.Car == me:
                    _tape.Mark(Race.Now, Signs.Off);
                    Trouble(Race.Now, Signs.Off);
                    if (report.Value > 0) Happen(me, -1, IncidentCause.OffTrack, -1);
                    break;
            }
        }
    }

    /// <summary>What the game called it, else what was seen.</summary>
    private IncidentCause CauseSoFar => _storyCause != IncidentCause.Unknown ? _storyCause : (_seen & Signs.Bumper) != 0 ? IncidentCause.CarContact : (_seen & (Signs.Slide | Signs.Spin)) != 0 ? IncidentCause.LossOfControl : IncidentCause.OffTrack;

    /// <summary>Something went wrong at that time: a story begins or goes on.</summary>
    private void Trouble(double at, Signs sign)
    {
        _seen |= sign;
        if (!(_storyLast >= at)) _storyLast = at;
        if (_storyFrom <= at) return;
        (_storyFrom, _began, _before) = (at, _tape.At(at), _tape.Seen(at - 2, at + 0.1));
        // In the pits there is no tape.
        if (double.IsNaN(_began.At)) _began = _began with { At = at, Lap = Frame.PlayerCar.Lap, Place = Frame.PlayerCar.LapFraction, Speed = Frame.Player.Speed };
    }

    /// <summary>The game has counted an incident, or it is one beyond doubt.</summary>
    private void Happen(int me, int points, IncidentCause cause, int other)
    {
        Trouble(Race.Now, Signs.None);
        if (_storyRecord < 0)
        {
            _storyRecord = Session.Count;
            Keep(Describe(false, points, cause));
        }
        else
        {
            var record = Session[_storyRecord];
            Replace(record with
            {
                Points = points < 0 ? record.Points : Math.Max(0, record.Points) + points, Cause = Weight(cause) > Weight(record.Cause) ? cause : record.Cause,
                Chain = [.. record.Chain, .. _tape.Chain(_reportedAt + 0.1, Race.Now)],
            });
        }
        _reportedAt = Race.Now;
        Race.Events.Add(RaceEventKind.IncidentPoints, me, other, points < 0 ? float.NaN : points);

        static int Weight(IncidentCause cause) => cause switch { IncidentCause.CarContact => 4, IncidentCause.WallContact => 3, IncidentCause.LossOfControl => 2, IncidentCause.OffTrack => 1, _ => 0 };
    }

    private void Keep(IncidentRecord record)
    {
        Session = [.. Session, record];
        HotSpots = _places.Find(Session);
    }

    /// <summary>More has become known about the incident of the running story.</summary>
    private void Replace(IncidentRecord record)
    {
        var changed = Session.ToArray();
        changed[_storyRecord] = record;
        Session = changed;
        HotSpots = _places.Find(Session);
    }

    private void FollowStory()
    {
        if (double.IsNaN(_storyFrom)) return;
        var quiet = Race.Now - _storyLast;
        if (quiet < (_storyRecord < 0 ? Calm : CalmAfterIncident) && Race.Now - _storyFrom < LongestStory) return;
        if (_storyRecord < 0) KeepCloseCall();
        CloseStory();
    }

    private void KeepCloseCall()
    {
        var record = Describe(true, Points < 0 ? -1 : 0, CauseSoFar);
        var same = 0;
        foreach (var earlier in Session)
            if (earlier.CloseCall && MathF.Abs(TrafficTrail.Way(earlier.Fraction, record.Fraction)) < 0.01f) same++;
        if (same >= MostAtOnePlace) return;
        Keep(record);
        Race.Events.Add(RaceEventKind.NearMiss, Race.Me);
    }

    /// <summary>The running story with everything that was true when it began.</summary>
    private IncidentRecord Describe(bool closeCall, int points, IncidentCause cause)
    {
        var (me, now) = (Race.Me, Race.Now);
        return new IncidentRecord
        {
            At = DateTimeOffset.Now, SessionTime = Math.Round(Frame.SessionTime - (now - _began.At), 1), Session = Race.Session.Kind, Lap = _began.Lap, Fraction = MathF.Round(_began.Place, 4) % 1,
            Corner = Race.Track.CornerAt(_began.Place)?.Number ?? 0, CloseCall = closeCall, Points = points, Cause = cause, Car = Info.PlayerCar.Path, GameBuild = Info.GameBuild, Visit = _places.Visit,
            Conditions = _places.ConditionsNow(me, _before, _began.Ahead, _began.Behind),
            Wetness = Frame.Weather.Wetness, TrackTemp = Frame.Weather.TrackTemp, HeadWind = Race.Weather.HeadWind, SideWind = Race.Weather.SideWind,
            TyreLaps = _places.TyreLaps(me), Tread = _places.WorstTread(), Tyre = TyreMark.KindOf(Frame.Cars[me].Tyre), Fuel = Frame.Player.FuelLitres, StintLap = Race.Pits[me].StintLaps + 1,
            Speed = _began.Speed, Throttle = _began.Throttle, Brake = _began.Brake, PeakSlide = _tape.LargestSlip(_storyFrom - 3, now), OnKerb = (_before & Signs.Kerb) != 0, Bottomed = (_before & Signs.Floor) != 0,
            GapAhead = _began.Ahead, GapBehind = _began.Behind, Chain = _tape.Chain(now - 10, now),
        };
    }
}
