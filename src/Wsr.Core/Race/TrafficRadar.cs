using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum HazardKind : byte
{
    None,
    SlowCar,
    /// <summary>Standing on the track.</summary>
    StoppedCar,
    /// <summary>Off the track or just coming back onto it, and slow.</summary>
    OffTrackCar,
    /// <summary>Leaving the pits in front of the player.</summary>
    PitExit,
}

/// <summary>Cars the player will meet soon.</summary>
public struct TrafficItem
{
    /// <summary>The first car of the group: the one the player meets first.</summary>
    public int Car;
    /// <summary>Cars that meet the player within 1.5 seconds of each other count as one group, wherever they are on the road; cars in trouble when they are within 1.5 seconds of road.</summary>
    public int GroupSize;
    /// <summary>The group holds cars of more than one class: say "three cars", not "three GTPs".</summary>
    public bool Mixed;
    /// <summary>Seconds on the road from the player, always positive.</summary>
    public float Seconds;
    public float Metres;
    /// <summary>Seconds until they are side by side, NaN when they will not meet within a minute.</summary>
    public float MeetsIn;
    /// <summary>Place on the lap where they meet, NaN when unknown. To show or say it: <see cref="TrackModel.PlaceAt"/>.</summary>
    public float MeetsAt;
    /// <summary>The place may be named: it is less than eight seconds away, and forecasts like this one have been right often enough. That of a car that stands is known.</summary>
    public bool PlaceSure;
    public HazardKind Hazard;
}

/// <summary>Who comes from behind, who is in the way, what is dangerous, and what stands beside the car.</summary>
public sealed class TrafficRadar : RaceModule
{
    private const int MostItems = 8;
    private const float LookBehind = 12, LookAhead = 8, MeetWithin = 60, OneGroup = 1.5f;
    /// <summary>Seconds.</summary>
    private const double Every = 0.2, Window = 1;
    /// <summary>After the green flag and after a yellow the field bunches up and spreads again: that is no danger.</summary>
    private const double AfterGreen = 20, AfterGreenForCrashes = 8, Parked = 60;
    /// <summary>
    /// A car is slow when it needs this many times as long as usual for a second, or for two, and normal again below the third
    /// number. Braking a little early for a hairpin already costs half a second: that is not slow.
    /// </summary>
    private const float SlowFrom = 3, SlowForLong = 2, SlowUntil = 1.25f, OffTrackFrom = 1.35f, Standing = 10;

    private readonly TrafficTrail _trail = new();
    private readonly TrafficItem[] _faster = new TrafficItem[MostItems], _slower = new TrafficItem[MostItems], _hazards = new TrafficItem[MostItems];
    /// <summary>What was wrong with the cars ahead at the last look.</summary>
    private readonly HazardKind[] _trouble = new HazardKind[Frame.MaxCars];
    private int _fasterCount, _slowerCount, _hazardCount;
    private double _next, _green, _closingUntil;
    private float _lostBefore, _lostNow;
    private bool _rejoining;

    public TrafficRadar(RaceState race) : base(race)
    {
        Meetings = new TrafficMeetings(race, _trail);
        Reset();
    }

    /// <summary>The forecasts made in silence and how good they were.</summary>
    internal TrafficMeetings Meetings { get; }

    /// <summary>Cars beside the player as the game reports it. iRacing knows only left and right, never how far.</summary>
    public SideBySide Beside => Frame.Player.Beside;
    /// <summary>Faster classes behind within 12 seconds. Whoever arrives first comes first, who does not arrive within a minute last.</summary>
    public ReadOnlySpan<TrafficItem> FasterBehind => _faster.AsSpan(0, _fasterCount);
    /// <summary>Slower classes ahead within 8 seconds, in the same order. Cars in trouble are not here but among the hazards.</summary>
    public ReadOnlySpan<TrafficItem> SlowerAhead => _slower.AsSpan(0, _slowerCount);
    /// <summary>Slow, stopped or returning cars ahead within 8 seconds, closest first.</summary>
    public ReadOnlySpan<TrafficItem> Hazards => _hazards.AsSpan(0, _hazardCount);

    /// <summary>The gap to the car ahead shrinks dangerously fast: at most 5 s away and closing by 0.8 s per second for two seconds, or what the driver has chosen.</summary>
    public bool ClosingFast { get; private set; }
    public int ClosingCar { get; private set; } = -1;
    public float ClosingGap { get; private set; } = float.NaN;
    /// <summary>A car that is a lap ahead, or a faster class, is right behind.</summary>
    public bool LetPass { get; private set; }
    /// <summary>While the player stands or creeps, after a spin for example: seconds until the next car comes past. NaN when not needed or nobody comes.</summary>
    public float RejoinGap { get; private set; } = float.NaN;
    /// <summary>Seconds the traffic has cost the player so far, an estimate.</summary>
    public float TimeLost { get; private set; }

    private float Length => Race.Track.Length > 0 ? Race.Track.Length : 5000;
    private double SinceGreen => Race.Now - _green;

    public override void Reset()
    {
        _trail.Clear();
        Meetings.Clear();
        (_next, _green, _lostBefore, _lostNow, TimeLost) = (0, double.NaN, 0, 0, 0);
        Clear();
    }

    /// <summary>Nothing to warn of: before the start, under a full-course yellow, in the pits, after the flag.</summary>
    private void Clear()
    {
        _fasterCount = _slowerCount = _hazardCount = 0;
        Array.Clear(_trouble);
        (LetPass, _rejoining, RejoinGap) = (false, false, float.NaN);
        StopClosing();
    }

    private void StopClosing() => (ClosingFast, ClosingCar, ClosingGap) = (false, -1, float.NaN);

    public override void Forget(int car) => _trail.Break(car);

    public override void Update()
    {
        for (var car = 0; car < Frame.MaxCars; car++) _trail.Note(car, Frame.Cars[car], Length);
        CountLostTime();
        var running = Race.Session is { Racing: true, Neutralised: false };
        if (!running) _green = double.NaN;
        else if (double.IsNaN(_green)) _green = Race.Session.IsRace ? Race.Now : Race.Now - AfterGreen;
        if (running) Meetings.Follow();
        var me = Race.Me;
        // LMU's online qualifying is private: the others are on the timing sheet, but not on the track.
        var alone = Frame.Sim == Sim.LeMansUltimate && Race.Session.Kind == SessionKind.Qualifying;
        if (!running || alone || me < 0 || !Frame.Player.Driving || !Frame.Cars[me].InWorld || Race.Laps[me].Finished || Race.Pits[me].InLane)
        {
            Clear();
            return;
        }
        if (Race.Now < _next) return;
        _next = Race.Now + Every;
        FindHazards(me);
        _fasterCount = Find(_faster, Race.Relative.Behind, RelativeRole.FasterClass, LookBehind, me);
        // Whoever limps himself overtakes nobody.
        _slowerCount = Slower(me, 2 * Window) > SlowForLong ? 0 : Find(_slower, Race.Relative.Ahead, RelativeRole.SlowerClass, LookAhead, me);
        WatchBehind();
        WatchClosing(me);
        WatchRejoin(me);
    }

    /// <summary>What the finished laps have cost, and the running one.</summary>
    private void CountLostTime()
    {
        if (Race.Me < 0) return;
        if (Race.Passed(Race.Me, 0, out _)) _lostBefore += _lostNow;
        _lostNow = Race.Prices.OnThisLap(Race.Me);
        TimeLost = _lostBefore + _lostNow;
    }

    /// <summary>Cars of another class that the player meets, in the order in which he meets them. A fast car far behind can arrive together with a slower one that is close.</summary>
    private int Find(TrafficItem[] items, ReadOnlySpan<RelativeRow> rows, RelativeRole role, float within, int me)
    {
        Span<(float In, float At, int Row)> met = stackalloc (float, float, int)[rows.Length];
        var (cars, groups, last) = (0, 0, float.NaN);
        for (var i = 0; i < rows.Length; i++)
        {
            ref readonly var row = ref rows[i];
            if (!(MathF.Abs(row.Interval) <= within) || row.Role != role || _trouble[row.Car] != HazardKind.None || !IsTraffic(row.Car)) continue;
            // Whoever has spun behind the player does not arrive.
            if (role == RelativeRole.FasterClass && Slower(row.Car, Window) > SlowForLong) continue;
            met[cars++] = Meet(row, me, out var seconds, out var place) ? (seconds, place, i) : (float.PositiveInfinity, float.NaN, i);
        }
        met[..cars].Sort(static (one, other) => one.CompareTo(other));
        foreach (var (seconds, place, i) in met[..cars])
        {
            if (seconds - last <= OneGroup) Join(ref items[groups - 1], rows[i].Car);
            else if (groups == items.Length) break;
            else
            {
                items[groups] = Alone(rows[i]);
                if (float.IsFinite(seconds)) Forecast(ref items[groups], seconds, place, seconds <= TrafficMeetings.NameFrom && Meetings.AreTrusted(me, rows[i].Car));
                groups++;
            }
            last = seconds;
        }
        return groups;
    }

    private bool Meet(in RelativeRow row, int me, out float seconds, out float place)
    {
        if (row.Interval > 0) return Meetings.Meet(me, row.Car, MeetWithin, out seconds, out place);
        // After a spin, or with a broken car, the others are there much sooner.
        var slower = Slower(me, 2 * Window);
        (seconds, place) = (-row.Interval, Frame.Cars[me].LapFraction);
        return slower > Standing || Meetings.Meet(row.Car, me, MeetWithin, out seconds, out place, slower > SlowForLong ? slower : 1);
    }

    private static TrafficItem Alone(in RelativeRow row) => new() { Car = row.Car, GroupSize = 1, Seconds = MathF.Abs(row.Interval), Metres = MathF.Abs(row.Metres), MeetsIn = float.NaN, MeetsAt = float.NaN };

    private void Join(ref TrafficItem group, int car)
    {
        group.GroupSize++;
        group.Mixed |= !Race.SameClass(group.Car, car);
    }

    private static void Forecast(ref TrafficItem item, float seconds, float place, bool sure) => (item.MeetsIn, item.MeetsAt, item.PlaceSure) = (seconds, place, sure);

    private void FindHazards(int me)
    {
        _hazardCount = 0;
        Span<HazardKind> before = stackalloc HazardKind[Frame.MaxCars];
        _trouble.CopyTo(before);
        Array.Clear(_trouble);
        // In the rain, or behind a slow train, everybody is slow: only who is slower than that is a danger.
        var everybody = Slower(me, 4) is > 1 and var mine ? Math.Min(mine, 1.6f) : 1;
        var last = float.NaN;
        foreach (ref readonly var row in Race.Relative.Ahead)
        {
            if (!(row.Interval <= LookAhead) || !IsTraffic(row.Car)) continue;
            var slower = Slower(row.Car, Window);
            var kind = Judge(row.Car, slower, everybody, before[row.Car]);
            _trouble[row.Car] = kind;
            if (kind == HazardKind.None) continue;
            var isNext = row.Interval - last <= OneGroup;
            last = row.Interval;
            if (isNext)
            {
                ref var group = ref _hazards[_hazardCount - 1];
                Join(ref group, row.Car);
                if (Worse(kind, group.Hazard)) group.Hazard = kind;
                continue;
            }
            ref var item = ref _hazards[_hazardCount++];
            item = Alone(row) with { Hazard = kind };
            // In recorded races four of five slow cars were passed where this says. Who comes out of the pits soon drives faster.
            if (slower > Standing) Forecast(ref item, row.Interval, Frame.Cars[row.Car].LapFraction, sure: true);
            else if (Meetings.Meet(me, row.Car, MeetWithin, out var seconds, out var place, slower)) Forecast(ref item, seconds, place, kind != HazardKind.PitExit && seconds <= TrafficMeetings.NameFrom);
        }
        foreach (ref readonly var row in Race.Relative.Ahead)
            if (row.Interval <= LookAhead && Race.Pits[row.Car].InLane) MeetAtPitExit(me, row.Car);
        _hazards.AsSpan(0, _hazardCount).Sort(static (a, b) => a.Seconds.CompareTo(b.Seconds));
    }

    private HazardKind Judge(int car, float slower, float everybody, HazardKind before)
    {
        if (float.IsNaN(slower) || SinceGreen < AfterGreenForCrashes) return HazardKind.None;
        var off = Race.Laps[car].Off >= 0.5f;
        if (slower > Standing) return off ? HazardKind.OffTrackCar : HazardKind.StoppedCar;
        slower /= everybody;
        // Some drivers use the run-off on every lap at full speed. Whoever comes back slowly is a danger until he is on pace again.
        if (off ? slower > OffTrackFrom : before == HazardKind.OffTrackCar && slower > SlowUntil) return HazardKind.OffTrackCar;
        if (Race.Pits[car].Visiting || Frame.SessionTime - Race.Pits[car].LeftAt < 10) return slower > SlowUntil ? HazardKind.PitExit : HazardKind.None;
        if (SinceGreen < AfterGreen) return HazardKind.None;
        return slower > (before == HazardKind.None ? SlowFrom : SlowUntil) || Slower(car, 2 * Window) / everybody > SlowForLong ? HazardKind.SlowCar : HazardKind.None;
    }

    private static bool Worse(HazardKind one, HazardKind other)
    {
        return Rank(one) > Rank(other);

        static int Rank(HazardKind kind) => kind switch { HazardKind.StoppedCar => 4, HazardKind.SlowCar => 3, HazardKind.OffTrackCar => 2, _ => 1 };
    }

    /// <summary>A car on its way out of the pits that will be on the track just in front of the player.</summary>
    private void MeetAtPitExit(int me, int car)
    {
        ref readonly var his = ref Frame.Cars[car];
        var exit = Race.Track.PitExit;
        var (way, speed) = (TrafficTrail.Way(his.LapFraction, exit) * Length, Speed(car, Window));
        if (_hazardCount == _hazards.Length || !(way > 0) || !(speed > 5) || Frame.SessionTime - his.SeenAt > 1) return;
        var mine = Race.Curves.Seconds(me, Frame.Cars[me].LapFraction, exit).Value;
        // The lane ends far below racing speed: whoever comes out up to four seconds before the player is caught at once.
        if (!(mine <= LookAhead) || mine - (way / speed) is < -0.7f or > 4) return;
        ref var item = ref _hazards[_hazardCount++];
        item = new TrafficItem { Car = car, GroupSize = 1, Seconds = mine, Metres = TrafficTrail.Way(Frame.Cars[me].LapFraction, exit) * Length, Hazard = HazardKind.PitExit };
        Forecast(ref item, mine, exit, sure: true);
    }

    private void WatchBehind()
    {
        var near = LetPass ? 2 : 1.2f;
        var let = false;
        foreach (ref readonly var row in Race.Relative.Behind)
        {
            if (!(-row.Interval <= near)) continue;
            let |= row is { Role: RelativeRole.FasterClass } or { Role: RelativeRole.SameClassOtherLap, LapsApart: > 0 } && IsTraffic(row.Car);
        }
        LetPass = let && SinceGreen >= AfterGreen && Race.Session.Kind != SessionKind.Qualifying;
    }

    private void WatchClosing(int me)
    {
        var settings = Race.Settings;
        var found = false;
        if (SinceGreen >= AfterGreen && Race.Session.Kind != SessionKind.Qualifying && Frame.Player.Speed >= 25)
        {
            foreach (ref readonly var row in Race.Relative.Ahead)
            {
                if (!(row.Interval <= settings.ClosingGap) || !IsTraffic(row.Car) || !Shrinks(me, row.Car, settings.ClosingTime, settings.ClosingRate)) continue;
                found = true;
                // Several cars in one accident, or two side by side, are one alarm.
                if (!ClosingFast) Race.Events.Add(RaceEventKind.ClosingFast, me, row.Car, row.Interval);
                (ClosingFast, ClosingCar, ClosingGap, _closingUntil) = (true, row.Car, row.Interval, Race.Now + 1);
                break;
            }
        }
        if (!found && Race.Now >= _closingUntil) StopClosing();
    }

    /// <summary>
    /// The gap has become smaller by so many seconds per second, not in one jump but in both halves of the time. The player's
    /// own times can be wrong somewhere, after a trip off the track for example: his class must say so too. On the first two
    /// laps both are rough, and everybody who brakes for a hairpin looks like a crash: then the car must almost stand.
    /// </summary>
    private bool Shrinks(int me, int car, float time, float rate)
    {
        if (Frame.Cars[me].LapsCompleted < 2 && Speed(car, Window) > 8) return false;
        Span<float> own = stackalloc float[3], usual = stackalloc float[3];
        for (var i = 0; i < 3; i++)
        {
            var at = Frame.Cars[car].SeenAt - (time * i / 2);
            var (mine, his) = (_trail.PlaceAt(me, at), _trail.PlaceAt(car, at));
            own[i] = Race.Curves.Seconds(me, mine, his).Value;
            usual[i] = Meetings.Usual(me, mine, his - mine - MathF.Floor(his - mine));
        }
        var least = rate * time;
        return least > 0 && Shrinks(own) && (float.IsNaN(usual[0]) || Shrinks(usual));

        bool Shrinks(ReadOnlySpan<float> gap) => gap[2] - gap[0] >= least && gap[2] - gap[1] >= least * 0.3f && gap[1] - gap[0] >= least * 0.3f;
    }

    private void WatchRejoin(int me)
    {
        ref readonly var mine = ref Frame.Cars[me];
        var slower = Slower(me, Window);
        _rejoining = SinceGreen >= AfterGreenForCrashes && slower > (_rejoining ? SlowUntil : mine.Spot == TrackSpot.OffTrack ? SlowFrom : 2);
        RejoinGap = float.NaN;
        if (!_rejoining) return;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (car == me || !IsTraffic(car)) continue;
            // Who stands does not come. Who slows down for the player still does.
            var pace = Slower(car, Window);
            if (pace > Standing) continue;
            var place = Frame.Cars[car].LapFraction;
            var way = mine.LapFraction - place;
            var seconds = pace > SlowUntil ? Meetings.Usual(car, place, way - MathF.Floor(way)) * pace : Race.Curves.Seconds(car, place, mine.LapFraction).Value;
            // Nobody knows how fast it is: about as fast as the player.
            if (float.IsNaN(seconds)) seconds = Race.Curves.Seconds(me, place, mine.LapFraction).Value;
            RejoinGap = float.MinNumber(RejoinGap, Math.Max(0, seconds - (float)(Frame.SessionTime - Frame.Cars[car].SeenAt)));
        }
    }

    /// <summary>On the track, and measured without a break. A car that has been parked beside it for a while is no news for anybody who comes by.</summary>
    private bool IsTraffic(int car) => _trail.OnTrack(Frame, car) && !(Race.Laps[car].Off > 0 && Race.Pits[car].Still > Parked);

    /// <summary>
    /// How many times as long as usual the car has needed for its last bit of way: 1 = normal, 2 = half as fast, infinite =
    /// it stands. Compared with its class, because a damaged car would soon be normal for itself. NaN when nobody knows.
    /// </summary>
    private float Slower(int car, double seconds)
    {
        ref readonly var sample = ref Frame.Cars[car];
        var from = _trail.PlaceAt(car, sample.SeenAt - seconds);
        var way = TrafficTrail.Way(from, sample.LapFraction);
        return way * Length < 2 * seconds ? float.PositiveInfinity : (float)seconds / Meetings.Usual(car, from, way);
    }

    private float Speed(int car, double seconds) => TrafficTrail.Way(_trail.PlaceAt(car, Frame.Cars[car].SeenAt - seconds), Frame.Cars[car].LapFraction) * Length / (float)seconds;
}
