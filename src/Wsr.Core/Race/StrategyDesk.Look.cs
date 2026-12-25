using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Copies what the strategist needs out of the race, and looks what is coming up.</summary>
public sealed partial class StrategyDesk
{
    /// <summary>An accident in one of the laps to come makes every length of the race uncertain: that is taken out of the finish forecast again.</summary>
    private const float Repairs = 0.006f;
    /// <summary>Full-course yellows per hour before this race has shown its own: that of real American endurance races.</summary>
    private const float UsualYellows = 0.8f;
    /// <summary>The word for how hard to drive needs a race of an hour, a third of it gone, ten laps, and five clean laps of everybody it is about.</summary>
    private const float ShortestRace = 3600;
    private const int GoalFromLap = 10, CleanLaps = 5;
    private const float OutOfReach = 60;
    private const int LapsAhead = 15;
    /// <summary>No race is as long as that: a limit above it means "no limit".</summary>
    private const int MostLaps = 2000;
    private const float SureEnough = 0.7f;
    /// <summary>Seconds after which the comparison of wet and dry tyres is surely the one for the tyres of now.</summary>
    private const double OldComparison = 8;

    private StrategyInput? _input;
    private int _reckoned, _likelierSince;
    private TyreKind _kind;
    private double _kindSince;

    /// <summary>Null as long as fuel, pace or the length of the race are unknown.</summary>
    private StrategyInput? LookAround()
    {
        var me = Race.Me;
        if (me < 0 || Info.Driver(me) is not { } driver || _field.IsGuess(Race.Fuel) || _field.IsGuess(Race.Energy)) return null;
        var isRacing = Race.Session is { IsRace: true, Racing: true };
        if (isRacing && !Frame.PlayerCar.InWorld) return null;
        var pace = _field.PaceOf(me) is > 0 and var own ? own : Race.Pace.Learned(driver.ClassId) is > 0 and var learned ? learned : driver.ReferenceLap * 1.04f;
        ref readonly var car = ref Frame.PlayerCar;
        var lap = isRacing ? Math.Max(1, car.Lap) : 1;
        var lengths = Race.Session.IsRace ? LengthsOf(lap) : LengthsAhead(pace);
        var fuel = SupplyOf(Race.Fuel, isRacing, lengths);
        if (!(pace > 0) || lengths.Length == 0 || !fuel.IsKnown) return null;
        var gone = Race.Session.TimeGone / Race.Session.TimeLimit is >= 0 and var share ? share : lap / (double)lengths[0].Laps;
        var fade = Race.Tyres.Fade;
        var (entry, exit) = (Race.Track.PitEntry, Race.Track.PitExit);
        // Just after a change of tyres the comparison is still the one of the old kind.
        var kind = Race.Tyres.Kind(me);
        if (kind != _kind) (_kind, _kindSince) = (kind, Race.Now);
        var (gain, trend) = isRacing && Race.Weather.Crossover.Active && Race.Now - _kindSince > OldComparison ? OtherTyres(Race.Weather.Crossover, pace, kind, Race.Weather.Track) : (float.NaN, 0);
        var input = new StrategyInput
        {
            Lap = lap, Share = isRacing ? ShareOf(me, car.LapFraction) : 0, Exit = ShareOf(me, exit), ExitAfterLine = !(exit > entry), Class = driver.ClassId, ClassName = StrategyClass.NameOf(driver), Pace = pace,
            Gone = (float)gone, Minutes = (float)(Race.Session.TimeLimit > 0 ? Race.Session.TimeLimit : lengths[0].Laps * pace) / 60, IsAhead = !isRacing || !_begun, Lengths = lengths,
            Fuel = fuel, Energy = SupplyOf(Race.Energy, isRacing, lengths), HasEnergy = Race.Energy.Available, SavingPrice = _saving.Price,
            TyreAge = isRacing ? Math.Max(0, Race.Tyres.Laps >= 0 ? Race.Tyres.Laps : Race.Pits[me].StintLaps) : 0, TyreLife = Race.Tyres.LapsLeft.Value, NewTyreLife = LifeOfNewTyres(),
            Fade = fade.IsKnown ? fade.Value : StrategyClass.Of(StrategyClass.NameOf(driver)).Fade * pace / 95, FadeKnown = fade.IsKnown,
            Tyre = Race.Tyres.Mark(me), Dry = MarkOf(TyreKind.Dry, driver.ClassId), Wet = 'W', Sets = Frame.Player.TyreSetsLeft,
            Gain = gain, GainTrend = trend, Rain = RainOf(pace),
            IsChanging = isRacing && (Race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter || kind == TyreKind.Wet), IsDrying = Race.Weather.Track == TrackTrend.Drying, Wetness = Frame.Weather.Wetness,
            Crew = _pits.Crew, Drive = _pits.Drive, Extra = _pits.Extra, WayOut = _pits.WayOut, Late = _pits.Stand(_pits.FullStop) - _pits.Crew.Stand(_pits.FullStop), LaneKnown = _pits.Trust == Trust.Measured,
            Yellows = Info.Rules.FullCourseCautions && isRacing ? (float)((1 + _yellows) / ((1 / UsualYellows) + (Race.Session.TimeGone / 3600))) : 0, Yellow = Race.Session.Neutralised && isRacing,
            Cars = isRacing && car.LapsCompleted >= 1 ? Others(me) : [], Prices = isRacing ? Prices(driver.ClassId) : [],
            Standing = isRacing && Plan is { } plan ? [.. plan.Stops] : null, StandingSave = Plan?.Save ?? 0, Agreed = _agreed, Made = isRacing ? StopsMade(me) : [],
            Goal = Goal, Wish = _wish, PointsLeft = Race.Incidents.Left,
        };
        return input with { GoalPossible = GoalIsPossible(input, me) };
    }

    /// <summary>
    /// What the other kind of tyre would bring per lap, and how much more with every lap. A single car that has just tried it proves neither: in a
    /// recorded race it was 2 s slower and got quicker with every corner, because its tyres were still cold. And no track dries faster than that.
    /// But one that dries makes slicks better with every lap, whatever the numbers of a few cars say: in another race the first of them was 3 s slower
    /// and spun, and four laps later everybody had changed. So nobody goes back to wets for what they bring now, and none to slicks while it gets wetter.
    /// </summary>
    internal static (float Gain, float Trend) OtherTyres(in Crossover other, float pace, TyreKind mine = TyreKind.Unknown, TrackTrend track = TrackTrend.Unknown)
    {
        const float steepest = 0.01f, whileItChanges = 0.006f;
        var trend = other.Trust == Trust.Measured && !float.IsNaN(other.GainTrend) ? Math.Clamp(other.GainTrend, -steepest * pace, steepest * pace) : 0;
        var most = whileItChanges * pace;
        if (track == TrackTrend.Drying && mine == TyreKind.Wet) trend = Math.Max(trend, most);
        if ((track, mine) is (TrackTrend.Drying, TyreKind.Dry) or (TrackTrend.GettingWetter, TyreKind.Wet)) trend = Math.Min(trend, -most);
        return (other is { Better: TyreKind.Unknown, Cars: > 0 } ? Math.Min(other.Gain, 0) : other.Gain, trend);
    }

    /// <summary>Share of its lap time a car has behind it at a place of the lap.</summary>
    private float ShareOf(int car, float place)
    {
        if (float.IsNaN(place)) return 0;
        place = Math.Min(place, RaceFinish.JustBefore);
        var share = Race.Curves.Seconds(car, 0, place).Value / (Race.Curves.Seconds(car, 0, 0.5f).Value + Race.Curves.Seconds(car, 0.5f, 0).Value);
        return share is >= 0 and < 1 ? share : place;
    }

    /// <summary>How many laps the player will have done: the likely number, the next likely one and the longest race that must be reckoned with.</summary>
    private RaceLength[] LengthsOf(int lap)
    {
        var finish = Race.Finish;
        if (finish.LapsTotal < lap) return [];
        var sure = Math.Clamp(finish.Certainty * MathF.Exp(Repairs * finish.LapsToGo), 0.4f, 0.97f);
        List<RaceLength> lengths = [new(finish.LapsTotal, sure)];
        var longest = finish.LapsTotalSafe > Math.Max(finish.LapsTotal, finish.LapsTotalOther) ? Math.Min(0.1f, (1 - sure) / 2) : 0;
        if (finish.LapsTotalOther != finish.LapsTotal && finish.LapsTotalOther >= lap) lengths.Add(new(finish.LapsTotalOther, 1 - sure - longest));
        if (longest > 0) lengths.Add(new(finish.LapsTotalSafe, longest));
        return Steady(lengths, lap);
    }

    /// <summary>
    /// When the winner reaches the line just before or just after the time is over, the likelier number of laps changes with every look, and
    /// for a leader even with his own plan: with one more stop the race is a lap shorter, and he does not need that stop. So the number that
    /// was reckoned with stays the first one until the other has been the likelier one for two laps.
    /// </summary>
    private RaceLength[] Steady(List<RaceLength> lengths, int lap)
    {
        const int longEnough = 2;
        const float stillPossible = 0.2f, certain = 0.97f;
        var likely = lengths[0].Laps;
        if (likely == _reckoned || Math.Abs(likely - _reckoned) > 1 || _reckoned < lap || Race.Finish.Certainty > certain) (_reckoned, _likelierSince) = (likely, int.MaxValue);
        else if (_likelierSince > lap) _likelierSince = lap;
        else if (lap - _likelierSince >= longEnough) (_reckoned, _likelierSince) = (likely, int.MaxValue);
        if (_reckoned == likely) return [.. lengths];
        var chance = lengths.Find(length => length.Laps == _reckoned) is { Laps: > 0 } known ? known.Chance : stillPossible;
        return [new RaceLength(_reckoned, chance), .. lengths.Where(length => length.Laps != _reckoned)];
    }

    /// <summary>In practice and qualifying: the race of this event.</summary>
    private RaceLength[] LengthsAhead(float pace)
    {
        foreach (var session in Info.Sessions)
        {
            if (session.Kind != SessionKind.Race || session.Index <= Frame.SessionIndex) continue;
            var (timed, counted) = (session.TimeLimit > 0 ? (int)(session.TimeLimit / pace) + 1 : int.MaxValue, session.LapLimit > 0 ? session.LapLimit : int.MaxValue);
            if (Math.Min(timed, counted) < MostLaps) return timed < counted ? [new(timed, 0.6f), new(timed + 1, 0.4f)] : [new(counted, 1)];
        }
        return [];
    }

    /// <summary>Before the start the tank is that of the start: full in practice, what is left after the formation lap on the grid.</summary>
    private Supply SupplyOf(ResourcePlan plan, bool isRacing, RaceLength[] lengths)
    {
        if (isRacing) return new Supply(plan.Level, plan.PerLap, plan.Capacity, plan.Reserve, plan.Noise, plan.Need);
        var level = Race.Session.IsRace ? plan.Level - (plan.Kind == ResourceKind.Fuel ? ResourcePlan.FormationLap * plan.PerLap : 0) : plan.Capacity;
        return new Supply(level, plan.PerLap, plan.Capacity, plan.Reserve, plan.Noise, lengths.Length == 0 ? 0 : (lengths.Max(length => length.Laps) * plan.PerLap) + plan.Reserve - level);
    }

    private float LifeOfNewTyres()
    {
        var most = 0f;
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++) most = float.MaxNumber(most, Race.Tyres.WearPerLap((Wheel)wheel).Value);
        return most > 0 ? 0.5f / most : float.NaN;
    }

    /// <summary>What a new set of dry tyres is called: like the one on the car, else like the one most of the class use.</summary>
    private char MarkOf(TyreKind kind, int classId)
    {
        if (Race.Tyres.Kind(Race.Me) == kind) return Race.Tyres.Mark(Race.Me);
        for (var car = 0; car < Frame.CarCount; car++)
            if (Info.Driver(car)?.ClassId == classId && Race.Tyres.Kind(car) == kind) return Race.Tyres.Mark(car);
        foreach (var mark in Info.PlayerCar.TyreMarks)
            if (TyreMark.KindOf(mark) == kind) return mark;
        return kind == TyreKind.Wet ? 'W' : 'D';
    }

    /// <summary>The first rain of the forecast, as long as the track is dry and the forecast holds.</summary>
    private RainAhead RainOf(float pace)
    {
        const float worthPlanning = 0.2f, longest = 1200;
        if (Race.Weather.ForecastTrust != Trust.Estimated || Frame.Weather.Wetness > 2 || Race.Tyres.Kind(Race.Me) == TyreKind.Wet) return new RainAhead(0, float.NaN, float.NaN);
        foreach (var point in Race.Weather.Forecast)
        {
            if (point.Chance < worthPlanning || point.To <= Frame.SessionTime) continue;
            var from = Math.Max(0, point.From - Frame.SessionTime);
            return new RainAhead(point.Chance, (float)from / pace, (float)Math.Min(point.To - Frame.SessionTime, from + longest) / pace);
        }
        return new RainAhead(0, float.NaN, float.NaN);
    }

    private StrategyCar[] Others(int me)
    {
        var cars = new List<StrategyCar>();
        for (var car = 0; car < Frame.CarCount; car++)
        {
            if (car == me || !_field.IsRacing(car) || Info.Driver(car) is not { } driver) continue;
            ref readonly var sample = ref Frame.Cars[car];
            var (plan, pace) = (_field.PlanOf(car), _field.PaceOf(car));
            if (!sample.InWorld || !(pace > 0)) continue;
            cars.Add(new StrategyCar(car, driver.ClassId, sample.LapsCompleted, ShareOf(car, sample.LapFraction), ShareOf(car, Race.Track.PitExit), pace, _field.StillInLane(car), plan.LapsUntilStop, _field.DoubtOf(car),
                plan.MustStopIn, _field.NextStopLoss(car), plan.NetGap));
        }
        return [.. cars];
    }

    private ClassPrice[] Prices(int mine)
    {
        var prices = new List<ClassPrice>();
        foreach (var table in Race.Standings.Classes)
        {
            if (table.ClassId == mine) continue;
            var seconds = new float[TrafficPrices.Places];
            for (var place = 0; place < seconds.Length; place++) seconds[place] = Race.Prices.Price(mine, table.ClassId, (place + 0.5f) / seconds.Length).Value;
            if (seconds.Any(price => !float.IsNaN(price))) prices.Add(new ClassPrice(table.ClassId, seconds));
        }
        return [.. prices];
    }

    private PlannedStop[] StopsMade(int me)
    {
        var stops = new List<PlannedStop>();
        foreach (var stop in Race.Pits[me].Stops)
            if (!stop.DriveThrough) stops.Add(new PlannedStop(stop.Lap, float.IsNaN(stop.FuelAdded) ? 0 : stop.FuelAdded, stop.EnergyAdded, stop.NewTyres ? stop.TyreAfter : TyreMark.Unknown));
        return [.. stops];
    }

    private bool GoalIsPossible(StrategyInput input, int me)
    {
        if (!(input.Minutes * 60 >= ShortestRace) || !(input.Gone >= 1 / 3f) || input.Lap <= GoalFromLap || Race.Pace[me].CleanLaps < CleanLaps) return false;
        if (input.Yellow || Race.Weather.Track is not (TrackTrend.Steady or TrackTrend.Unknown)) return false;
        var (ahead, behind) = (-1, -1);
        var (gapAhead, gapBehind) = (float.PositiveInfinity, float.PositiveInfinity);
        foreach (var car in input.Cars)
        {
            if (car.NetGap > 0 && car.NetGap < gapAhead) (ahead, gapAhead) = (car.Car, car.NetGap);
            if (car.NetGap <= 0 && -car.NetGap < gapBehind) (behind, gapBehind) = (car.Car, -car.NetGap);
        }
        // How fast somebody is who is a minute away makes no difference.
        return IsKnown(ahead, gapAhead) && IsKnown(behind, gapBehind);

        bool IsKnown(int car, float gap) => car < 0 || gap > OutOfReach || Race.Pace[car].CleanLaps >= CleanLaps;
    }

    // ---- what comes next ----

    /// <summary>For the strip of the next laps: only what is likely enough.</summary>
    private List<NextMark> ComingUp(StrategyInput input)
    {
        var marks = new List<NextMark>();
        var (me, now, last) = (Race.Me, input.Lap + input.Share, input.Lap + LapsAhead - 1);
        if (Window is ( > 0, > 0) window && window.First <= last) marks.Add(new(NextKind.StopWindow, window.First, window.Last, me));
        if (Plan is { Stops: [var stop, ..] } && stop.Lap <= last) marks.Add(new(NextKind.PlannedStop, stop.Lap, stop.Lap, me));
        AddRivals(marks, input.Cars, me, now, last);
        if (Race.Finish.LapsTotal is > 0 and var total && Math.Min(total, Race.Finish.LapsTotalOther) <= last && Race.Finish.LapsTotalOther > 0)
            marks.Add(new(NextKind.LastLap, Math.Min(total, Race.Finish.LapsTotalOther), Math.Max(total, Race.Finish.LapsTotalOther), -1));
        if (Race.Standings.Mine is { Rows: [var leader, ..] } && leader.Car != me && _field.Catch(leader.Car, me, LapsAhead) is { Trust: Trust.Estimated } comes) AddLapping(marks, leader.Car, me, now, last, comes);
        AddSun(marks, input.Lap, last);
        return marks;
    }

    /// <summary>The two next in front and behind with everybody's stops counted.</summary>
    /// <param name="now">The running lap and how much of it is over.</param>
    private void AddRivals(List<NextMark> marks, StrategyCar[] cars, int me, float now, int last)
    {
        var others = cars.Where(car => !float.IsNaN(car.NetGap)).ToList();
        foreach (var car in others.Where(car => car.NetGap > 0).OrderBy(car => car.NetGap).Take(2).Concat(others.Where(car => car.NetGap <= 0).OrderByDescending(car => car.NetGap).Take(2)))
        {
            var plan = _field.PlanOf(car.Car);
            if (float.IsNaN(plan.LapsUntilStop) || plan.Trust == Trust.Unknown) continue;
            // His laps are not mine: the bar is on the lap that I am on when he comes in, and on the two beside it.
            var at = (int)(now + (plan.LapsUntilStop * _field.PaceOf(car.Car) / _field.PaceOf(me)));
            if (at - 1 <= last && _field.StopsInBar(car.Car) >= SureEnough) marks.Add(new(NextKind.RivalStop, Math.Max((int)now, at - 1), at + 1, car.Car));
        }
    }

    /// <summary>When the leader of the class comes past: he has to win the rest of a lap.</summary>
    private void AddLapping(List<NextMark> marks, int leader, int me, float now, int last, in CatchForecast forecast)
    {
        if (!(forecast.PerLap > 0)) return;
        var lead = -forecast.Gap / Race.Pace[me].Forecast;
        var laps = (MathF.Ceiling(lead) - lead) * Race.Pace[me].Forecast / forecast.PerLap;
        if (laps < 1 || now + laps > last || laps * 0.2f > 2) return;
        marks.Add(new(NextKind.LeaderLapsMe, (int)(now + (laps * 0.8f)), (int)(now + (laps * 1.2f)), leader));
    }

    // ---- low sun ----

    /// <summary>Radians: lower than this the sun blinds, this far to either side of the road.</summary>
    private const float LowSun = 12 * MathF.PI / 180, InTheEyes = 20 * MathF.PI / 180;
    private const double SunEvery = 60, SunWay = 180;
    /// <summary>Where it stood in the last ten minutes, once a minute.</summary>
    private readonly Queue<(double At, float Height, float From)> _sun = new(12);
    private double _sunSeen = double.NegativeInfinity;

    private void WatchSun()
    {
        var weather = Frame.Weather;
        if (float.IsNaN(weather.SunHeight) || float.IsNaN(weather.SunFrom) || Race.Now - _sunSeen < SunEvery) return;
        _sunSeen = Race.Now;
        if (_sun.Count > 10) _sun.Dequeue();
        _sun.Enqueue((Race.Now, weather.SunHeight, weather.SunFrom));
    }

    /// <summary>Its way of the last minutes goes on. Does it shine into a braking zone?</summary>
    private void AddSun(List<NextMark> marks, int lap, int last)
    {
        if (_sun.Count == 0 || !(Race.Pace[Race.Me].Typical > 0)) return;
        var (then, now) = (_sun.Peek(), _sun.Last());
        var passed = now.At - then.At;
        var (rises, turns) = passed < SunWay ? (0, 0) : ((now.Height - then.Height) / passed, MathF.IEEERemainder(now.From - then.From, MathF.Tau) / passed);
        var (first, until) = (-1, -1);
        for (var on = lap; on <= last; on++)
        {
            var seconds = Race.Now - now.At + ((on - lap) * Race.Pace[Race.Me].Typical);
            if (now.Height + (rises * seconds) is not (> 0 and < LowSun) || !Blinds((float)(now.From + (turns * seconds)))) continue;
            (first, until) = (first < 0 ? on : first, on);
        }
        if (first > 0) marks.Add(new(NextKind.LowSun, first, until, -1));
    }

    private bool Blinds(float from)
    {
        foreach (var corner in Race.Track.Corners)
            if (corner.Slows && MathF.Abs(MathF.IEEERemainder(Race.Track.DirectionAt(corner.BrakingStart) - from, MathF.Tau)) < InTheEyes) return true;
        return false;
    }
}
