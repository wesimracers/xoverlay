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
    /// <summary>Seconds and metres per second from which on another car is close and a wind is felt.</summary>
    private const float Close = 0.8f, FeltWind = 4;
    /// <summary>Points that a single contact costs in iRacing.</summary>
    public const int OneContact = 4;
    /// <summary>
    /// Seconds before a place that catches drivers from which on it is worth a word. Somewhere in them there is mostly a quiet moment: before the Porsche curves the last one
    /// is half a minute away from their end.
    /// </summary>
    public const float InTime = 30;
    /// <summary>LMU counts track limits in quarters of a point, and most cuts cost no more than one.</summary>
    private const float Quarter = 0.25f;
    public const float OneCut = 1;
    /// <summary>Normal incidents per hour and how many points they cost, and the same for track limits in quarters of a point.</summary>
    private const double IncidentsPerHour = 3, CutsPerHour = 1.5;
    private static readonly float[] UsualPoints = [0, 0.5f, 0.15f, 0, 0.35f, 0, 0, 0, 0], UsualCuts = [0, 0.6f, 0.25f, 0, 0.15f, 0, 0, 0, 0];

    private readonly IncidentTape _tape = new();
    private readonly IncidentPlaces _places;
    private readonly IncidentBumper _bumper = new();
    private readonly int[] _counts = new int[IncidentBudget.MostPoints + 1];
    /// <summary>The trouble that goes on: when it began and when something was last seen of it (our clock), everything that was true when it began, and what was seen since then.</summary>
    private double _storyFrom, _storyLast;
    private IncidentRecord _story = new();
    private Signs _seen;
    /// <summary>What the game called it, and its place in the list as soon as the game has counted it.</summary>
    private IncidentCause _storyCause;
    private int _storyRecord;
    private double _drivenAt, _offFrom, _slideSeen, _nextLook, _nextReckoning, _countedAt;
    private bool _offTold;
    /// <summary>The number of points at the last look, and how many the newest incident has cost.</summary>
    private int _counted, _newest;

    public IncidentBook(RaceState race) : base(race)
    {
        _places = new IncidentPlaces(race, _tape);
        Reset();
    }

    /// <summary>Points that count towards the limit (the team's in team races), -1 when the game has none.</summary>
    public int Points { get; private set; } = -1;
    /// <summary>Points at which the next penalty comes, -1 when there is no limit.</summary>
    public int NextPenaltyAt { get; private set; } = -1;
    public int DisqualifyAt { get; private set; } = -1;
    /// <summary>Points left before the next penalty, -1 when there is no limit.</summary>
    public int Left => NextPenaltyAt < 0 || Points < 0 ? -1 : Math.Max(0, NextPenaltyAt - Points);
    /// <summary>LMU: track-limit points and the number of them at which the next penalty comes, NaN elsewhere.</summary>
    public float TrackLimitPoints { get; private set; } = float.NaN;
    public float TrackLimitAt { get; private set; } = float.NaN;
    public float TrackLimitLeft => TrackLimitAt - TrackLimitPoints;
    /// <summary>One more contact, or in LMU one more cut, may be the penalty.</summary>
    public bool IsNearlyGone => Left is >= 0 and <= OneContact || (TrackLimitPoints > 0 && TrackLimitLeft <= OneCut);

    /// <summary>
    /// Chance to reach the next penalty before the flag at the present rate, counted as events per hour. NaN without a limit,
    /// outside of races, and before two incidents: one is no rate.
    /// </summary>
    public float PenaltyChance { get; private set; } = float.NaN;
    /// <summary>Lap on which the points will probably be gone, also when that is after the flag. Unknown whenever <see cref="PenaltyChance"/> is.</summary>
    public Reading GoneAtLap { get; private set; } = Reading.Unknown;

    /// <summary>Incidents and close calls of this session, oldest first. Every change gives a new list.</summary>
    public IReadOnlyList<IncidentRecord> Session { get; private set; } = [];
    /// <summary>In how many of the driver's last races, on any track, he had a spin or a contact in the first lap. Without this one.</summary>
    public (int Trouble, int Races) FirstLaps => _places.FirstLaps;
    /// <summary>Places on this track where things keep happening to this driver, strongest first. Only a <see cref="HotSpot.Proven"/> one is a hot spot.</summary>
    public IReadOnlyList<HotSpot> HotSpots { get; private set; } = [];
    /// <summary>A place where it keeps going wrong comes within <see cref="InTime"/> and today's conditions match it, see <see cref="IncidentPlaces.Approaching"/>.</summary>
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
        (_drivenAt, _offFrom, _countedAt) = (double.NaN, double.NaN, double.NaN);
        (_slideSeen, _nextLook, _nextReckoning) = (double.NegativeInfinity, 0, 0);
        CloseStory();
    }

    private void CloseStory() => (_storyFrom, _storyLast, _seen, _storyCause, _storyRecord, _offTold) = (double.NaN, double.NaN, Signs.None, IncidentCause.Unknown, -1, false);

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
        Approaching = worthIt ? _places.Approaching(me) : null;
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
        if (now < 0)
        {
            (PenaltyChance, GoneAtLap, _nextReckoning) = (float.NaN, Reading.Unknown, 0);
            return;
        }
        // Above the limit the next multiple of it counts.
        if (quarters && now >= limit)
        {
            limit *= (now / Math.Max(1, limit)) + 1;
            TrackLimitAt = limit * Quarter;
        }
        if (Count(now)) _nextReckoning = 0;
        if (Race.Now < _nextReckoning) return;
        _nextReckoning = Race.Now + ReckonEvery;
        Reckon(me, limit < 0 ? -1 : limit - now, quarters ? UsualCuts : UsualPoints, quarters ? CutsPerHour : IncidentsPerHour);
    }

    /// <summary>Points at which the next penalty comes, or the end of the race when that is sooner; below 1 when there is no limit.</summary>
    public static int NextLimit(int points, EventRules rules)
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
        var laps = IncidentBudget.HoursLeft(left, gone, _counts, usual, perHour) * 3600 / Race.Pace.LapOf(me);
        GoneAtLap = Reading.Estimated((float)Math.Floor(Frame.Cars[me].Lap + Frame.Cars[me].LapFraction + laps));
    }

    /// <summary>Until the player takes the flag, NaN when unknown.</summary>
    private double SecondsToGo(int me) =>
        !float.IsNaN(Race.Finish.SecondsToGo) ? Race.Finish.SecondsToGo
        : !double.IsNaN(Race.Session.TimeLeft) ? Race.Session.TimeLeft
        : Frame.LapLimit > 0 ? (Frame.LapLimit - Frame.Cars[me].RaceDistance) * Race.Pace.LapOf(me) : double.NaN;

    // ---- what happens ----

    /// <summary>
    /// In the formation lap, behind the safety car and after the flag drivers warm their tyres or turn round for fun: what we
    /// notice ourselves says nothing then. What the game counts always counts.
    /// </summary>
    private bool InEarnest(int me) => Race.Session is { Racing: true, Neutralised: false } && !Race.Laps[me].Finished;

    /// <summary>The next car on the track. One in the pit lane beside it disturbs nobody.</summary>
    private RelativeRow Next(ReadOnlySpan<RelativeRow> rows)
    {
        foreach (ref readonly var row in rows)
            if (!Frame.Cars[row.Car].OnPitRoad && Frame.Cars[row.Car].Spot is TrackSpot.OnTrack or TrackSpot.OffTrack) return row;
        return new RelativeRow { Car = -1, Interval = float.NaN, Metres = float.NaN };
    }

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
            _places.Follow(me, counts: false);
            return;
        }
        var (now, ahead, behind) = (Race.Now, Next(Race.Relative.Ahead), Next(Race.Relative.Behind));
        var signs = Look(mine, player);
        if (MathF.Abs(ahead.Interval) < Close || MathF.Abs(behind.Interval) < Close) signs |= Signs.Close;
        var inEarnest = InEarnest(me);
        // On ovals everybody drives nose to tail all the time.
        if (!inEarnest || Info.Track.IsOval) _bumper.Clear();
        else if (_bumper.Backed(now, player, ahead)) signs |= Signs.Bumper;
        _tape.Note(new Moment(now, mine.Lap, mine.LapFraction, player.Speed, player.Throttle, player.Brake, Race.Driving.RearSlip, MathF.Abs(ahead.Interval), MathF.Abs(behind.Interval),
            Race.Weather.HeadWind, Race.Weather.SideWind, signs));
        if (inEarnest)
        {
            if (now - _offFrom >= OffFor) GoOff(me, now);
            if ((signs & Signs.Bumper) != 0) Trouble(now, Signs.Bumper);
        }
        _places.Follow(me, counts: inEarnest && double.IsNaN(_storyFrom) && player.Speed > 5);
    }

    private void GoOff(int me, double now)
    {
        Trouble(_offFrom, Signs.Off);
        Trouble(now, Signs.Off);
        if (_offTold) return;
        _offTold = true;
        Retell();
        Race.Events.Add(RaceEventKind.OffTrack, me);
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
        var (along, across) = (Race.Weather.HeadWind, Race.Weather.SideWind);
        signs |= along > FeltWind ? Signs.HeadWind : along < -FeltWind ? Signs.TailWind : Signs.None;
        if (MathF.Abs(across) > FeltWind) signs |= Signs.SideWind;
        // Whoever has left the track fast is off it until he is back, however slowly.
        if ((mine.Spot != TrackSpot.OffTrack && loose < 2) || !(player.Speed > 10 || _offFrom <= Race.Now))
        {
            _offFrom = double.NaN;
            return signs;
        }
        if (double.IsNaN(_offFrom)) _offFrom = Race.Now;
        return signs | Signs.Off;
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
        if (!InEarnest(Race.Me) || Race.Now - slide.Clock > CalmAfterIncident || (!slide.Spin && slide.Seconds < LongSlide && slide.PeakAngle < BigSlide)) return;
        var sign = slide.Spin ? Signs.Spin : Signs.Slide;
        var before = slide.Cause switch { SlideCause.Power => Signs.Power, SlideCause.Braking => Signs.Brake, SlideCause.LiftOff => Signs.Lift, SlideCause.Kerb => Signs.Kerb, _ => Signs.None };
        _tape.Mark(slide.Clock, before | sign, slide.PeakAngle);
        Trouble(slide.Clock, sign);
        Trouble(Math.Min(Race.Now, slide.Clock + slide.Seconds), sign);
        Retell();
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
        (_storyFrom, _story) = (at, Describe(at));
    }

    /// <summary>The game has counted an incident, or it is one beyond doubt.</summary>
    private void Happen(int me, int points, IncidentCause cause, int other)
    {
        Trouble(Race.Now, Signs.None);
        // LMU tells every touch along a wall: news is only the first one, and what is worse.
        var isNews = true;
        if (_storyRecord < 0)
        {
            _storyRecord = Session.Count;
            Keep(Tell(false, points, cause));
        }
        else
        {
            var known = Session[_storyRecord];
            var isWorse = Weight(cause) > Weight(known.Cause);
            isNews = points > 0 || isWorse;
            Replace(Tell(false, points < 0 ? known.Points : Math.Max(0, known.Points) + points, isWorse ? cause : known.Cause));
        }
        if (isNews) Race.Events.Add(RaceEventKind.IncidentPoints, me, other, points < 0 ? float.NaN : points);

        static int Weight(IncidentCause cause) => cause switch { IncidentCause.CarContact => 4, IncidentCause.WallContact => 3, IncidentCause.LossOfControl => 2, IncidentCause.OffTrack => 1, _ => 0 };
    }

    private void Keep(IncidentRecord record)
    {
        Session = [.. Session, record];
        HotSpots = _places.Find(Session);
    }

    /// <summary>The game may have counted it already: then only now it is known where it began and what belongs to it.</summary>
    private void Retell()
    {
        if (_storyRecord >= 0) Replace(Tell(false, Session[_storyRecord].Points, Session[_storyRecord].Cause));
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
        // One trip over the grass is one story, however long it takes.
        if (Race.Now - _storyLast < (_storyRecord < 0 ? Calm : CalmAfterIncident) && (Race.Now - _storyFrom < LongestStory || _offFrom <= Race.Now)) return;
        if (_storyRecord < 0) KeepCloseCall();
        CloseStory();
    }

    private void KeepCloseCall()
    {
        var record = Tell(true, Points < 0 ? -1 : 0, CauseSoFar);
        var same = 0;
        foreach (var earlier in Session)
            if (earlier.CloseCall && LapPlace.Apart(earlier.Fraction, record.Fraction) < 0.01f) same++;
        if (same >= MostAtOnePlace) return;
        Keep(record);
        Race.Events.Add(RaceEventKind.NearMiss, Race.Me);
    }

    /// <summary>The running story as far as it is known.</summary>
    private IncidentRecord Tell(bool closeCall, int points, IncidentCause cause) => _story with
    {
        CloseCall = closeCall, Points = points, Cause = cause, PeakSlide = _tape.LargestSlip(_storyFrom - 3, _storyLast), Chain = _tape.Chain(_storyFrom, _storyLast),
    };

    /// <summary>Everything that was true at a moment that has just passed.</summary>
    private IncidentRecord Describe(double at)
    {
        var (me, now, seen) = (Race.Me, _tape.At(at), _tape.Seen(at - IncidentPlaces.JustBefore, at + 0.1));
        // In the pits there is no tape.
        if (double.IsNaN(now.At)) now = now with { Lap = Frame.PlayerCar.Lap, Place = Frame.PlayerCar.LapFraction, Speed = Frame.Player.Speed };
        return new IncidentRecord
        {
            At = DateTimeOffset.Now, SessionTime = Math.Round(Frame.SessionTime - (Race.Now - at), 1), Session = Race.Session.Kind, Lap = now.Lap, Fraction = MathF.Round(now.Place, 4) % 1,
            Car = Info.PlayerCar.Path, GameBuild = Info.GameBuild, Visit = _places.Visit, Conditions = _places.ConditionsNow(me, seen),
            Wetness = Frame.Weather.Wetness, TrackTemp = Frame.Weather.TrackTemp, HeadWind = now.HeadWind, SideWind = now.SideWind,
            TyreLaps = _places.TyreLaps(me), Tread = _places.WorstTread(), Tyre = TyreMark.KindOf(Frame.Cars[me].Tyre), Fuel = Frame.Player.FuelLitres, StintLap = Race.Pits[me].StintLaps + 1,
            Speed = now.Speed, Throttle = now.Throttle, Brake = now.Brake, OnKerb = (seen & Signs.Kerb) != 0, Bottomed = (seen & Signs.Floor) != 0, GapAhead = now.Ahead, GapBehind = now.Behind,
        };
    }
}
