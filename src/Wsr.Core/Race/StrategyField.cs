using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// The rest of everybody's race: when does he stop next, how much does he still owe, and who is really in front? LMU shows the
/// energy of all cars and their stop requests. Elsewhere the player's own tank tells how far his class gets, and the longest stints the others.
/// </summary>
internal sealed class StrategyField(RaceState race, StrategyPits pits)
{
    public StrategyRanges Ranges { get; } = new(race);
    public StrategyLifts Lifts { get; } = new(race);

    /// <summary>Seconds: a full stop of an unknown class, and a stand in which hardly any fuel gets in.</summary>
    private const float UsualStand = 41, ShortestStand = 10;
    /// <summary>A car whose own stints were shorter than this share of the usual one has stopped early for another reason. One that is so much longer is two, with a stop that nobody saw.</summary>
    private const float EarlyStop = 0.85f, TwoInOne = 1.25f;
    /// <summary>Whoever comes in before he has used up this share of the player's own tank does not come for fuel.</summary>
    private const float TankLeft = 0.5f;
    /// <summary>A stint that ended with other tyres was one for fuel, too, when it was as long as this share of what is to be expected.</summary>
    private const float FullTank = 0.8f, NearlyFull = 0.9f;
    private const float OneStint = 0.7f, TwoStints = 0.85f, NearlyLongest = 0.9f;
    /// <summary>Laps that everybody keeps in the tank when he comes in, and that every stint is shorter than the tank at least: he can stop only at the line.</summary>
    private const float LastLaps = 1.5f, LineLoss = 1;
    /// <summary>Doubt about the lap of the next stop: own stint seen, that of the class, energy on the screen, and when he should have been in already.</summary>
    private const float OwnDoubt = 1.5f, ClassDoubt = 2.5f, EnergyDoubt = 0.5f, Overdue = 4;
    /// <summary>Chance per lap of a stop nobody can foresee.</summary>
    private const float Surprise = 0.008f;
    /// <summary>
    /// Whoever misses a little to the flag stretches his tank and saves. In real and in recorded races half of the cars came in once more when a
    /// sixth of a tank was missing; in the game all did from a fifth on (255 of 255). In the player's class the size of the tank is known, and
    /// in nine recorded races nobody came in for less than a tenth of it, but all did from a fifth on. Where the energy can be seen there is less to guess.
    /// </summary>
    private const float Stretch = 0.15f, TankDoubt = 0.08f, OwnTankDoubt = 0.03f, FillDoubt = 0.08f, EnergyStretch = 0.04f, EnergyTankDoubt = 0.05f;
    /// <summary>Seconds that everybody stands longer than the work takes, and that nobody knows of every stop of the others.</summary>
    private const float Lateness = 2, StopNoise = 8;
    private const int Soon = 3;
    /// <summary>Nobody saves more than such a share of the fuel for the laps to go, and nobody comes in for less than such a share of a tank when he can save it.</summary>
    private const float MostSaved = 0.1f, ADrop = 0.1f;
    /// <summary>Two cars that miss about as much of a tank do the same.</summary>
    private const float Alike = 0.08f;
    /// <summary>A stop that is expected is never none. And the chance from which on he is said to need one for sure.</summary>
    private const float FewestOwed = 0.05f, Certain = 0.9f;

    private readonly Tank[] _tanks = new Tank[Frame.MaxCars];
    /// <summary>What was in the tank when this stint began, as a share of a full one.</summary>
    private readonly float[] _filled = new float[Frame.MaxCars];
    private readonly Dictionary<int, (float Laps, float Later, bool Known)> _classes = [];
    private readonly Dictionary<int, StrategyClass> _usual = [];
    /// <summary>Who counts as ahead with all stops made: 1 ahead, -1 behind, 0 not looked at yet.</summary>
    private readonly sbyte[] _order = new sbyte[Frame.MaxCars];
    private IReadOnlyList<float>? _ownStops;
    private float _ownSeconds, _ownNeed = float.NaN, _ownTank = float.NaN;

    /// <param name="Laps">Of this stint with a full tank as the car has shown it, NaN when unknown: then he comes in.</param>
    /// <param name="Holds">Laps that a full tank lasts to the last drop: so far he can go when he wants to.</param>
    /// <param name="Later">Of the stints after the next stop.</param>
    /// <param name="Use">Percent of virtual energy per lap (LMU), else NaN.</param>
    /// <param name="Sure">Chance that this stint ends like those before. One stint tells little: in 157 real races every second car then stopped at another time, in simulators every third.</param>
    private readonly record struct Tank(float Laps, float Holds, float Later, float Doubt, float Use, bool Known, float Sure);

    /// <summary>Seconds the player will lose at each of his own stops, as he plans them. Null = no plan: then he is judged like the others.</summary>
    public IReadOnlyList<float>? OwnStops
    {
        get => _ownStops;
        set => (_ownStops, _ownSeconds, _ownNeed) = (value, value?.Sum() ?? 0, OwnNeed());
    }
    /// <summary>The player's own plan takes new tyres. The others of his class weigh the same things: what is right for him is the best guess for them.</summary>
    public bool TakesTyres { get; set; } = true;

    public void Reset()
    {
        Ranges.Reset();
        Lifts.Reset();
        for (var car = 0; car < _tanks.Length; car++) Forget(car);
        _classes.Clear();
        _usual.Clear();
        (OwnStops, TakesTyres) = (null, true);
    }

    public void Forget(int car)
    {
        (_tanks[car], _filled[car], _order[car]) = (new Tank(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, false, 0), 1, 0);
        Ranges.Forget(car);
        Lifts.Forget(car);
    }

    /// <summary>A car has finished a lap of the race.</summary>
    public void TakeLap(int car, int lap)
    {
        Lifts.TakeLap(car);
        var ahead = -1;
        foreach (var table in race.Standings.Classes)
        {
            var rows = table.Rows;
            for (var i = 1; i < rows.Length && ahead < 0; i++)
                if (rows[i].Car == car) ahead = rows[i - 1].Car;
        }
        Ranges.TakeLap(car, lap, ahead, this, UsualFor(car));
    }

    /// <summary>Every few seconds: how far does a tank go, in every class and for every car?</summary>
    public void Look()
    {
        _classes.Clear();
        _ownTank = OwnTank().Full;
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (race.Info.Driver(car) is { IsPaceCar: false, IsSpectator: false } driver) _tanks[car] = TankOf(car, driver);
        if (race.Me < 0 || !race.Pits[race.Me].Visiting) _ownNeed = OwnNeed();
    }

    /// <summary>A car has left the pits. In iRacing nobody shows what it has taken, but more than fits through the hose in that time it cannot be.</summary>
    /// <returns>True when it needed a full tank.</returns>
    public bool TakeStop(int car, in PitStop stop, int stintLaps)
    {
        if (stop.DriveThrough) return false;
        var tank = _tanks[car].Holds;
        var filling = 0.95f * pits.Crew.LitresPerSecond is > 0 and var rate && race.SameClass(car, race.Me) && race.Info.PlayerCar.TankLitres is > 0 and var litres ? litres / rate : pits.UsualCrew(car).Fill;
        var left = tank > 0 ? Math.Max(0, _filled[car] - (stintLaps / tank)) : 0;
        // When nobody saw how long he stood he has filled up, as most do.
        _filled[car] = stop.StandSeconds >= 0 ? Math.Min(1, left + (stop.StandSeconds / filling)) : 1;
        return stintLaps >= tank * FullTank && LapsToGo(car) >= tank * NearlyFull;
    }

    /// <summary>
    /// How long the running stint gets, the car itself has shown. For the stops after it the class knows better: in 157 real races the difference
    /// between two cars was 0.86 stops off with their own longest stints, more than when nobody counted (0.71), and 0.65 with that of the class.
    /// </summary>
    private Tank TankOf(int car, DriverEntry driver)
    {
        var use = race.Frame.Sim == Sim.LeMansUltimate && race.Frame.Cars[car].EnergyFraction > 0 ? EnergyUse(car, driver.ClassId) : float.NaN;
        if (use > 0) return new Tank(100 / use, 100 / use, 100 / use, EnergyDoubt, use, true, 1);
        var (usual, later, known) = UsualOf(driver);
        // In the player's class it is the same tank as his, however early they come in.
        var holds = later;
        if (IsMyTank(car))
        {
            (holds, later) = (_ownTank, Math.Max(1, _ownTank - LineLoss));
            if (car == race.Me) return new Tank(holds, holds, later, OwnDoubt, float.NaN, true, 1);
        }
        // The running stint shows that a tank goes at least so far.
        var running = race.Pits[car].StintLaps / _filled[car];
        var own = LongestStint(car, usual, out var stints);
        if (own < usual * EarlyStop || (known && own > usual * TwoInOne)) return new Tank(Math.Max(usual, running), holds, later, running >= usual ? Overdue : known ? ClassDoubt : usual * 0.08f, float.NaN, known, OneStint);
        // The first stint alone may have begun with less than a full tank.
        if (stints < 2) own = (own + Math.Max(own, usual)) / 2;
        return new Tank(Math.Max(own, running), holds, later, running >= own ? Overdue : OwnDoubt, float.NaN, true, stints switch { < 2 => OneStint, 2 => TwoStints, _ => 1 });
    }

    /// <summary>
    /// The longest stint that has ended with an empty tank, 0 when there is none. Not every stop is for fuel: after a repair nobody
    /// knows, and whoever changes from wet to dry tyres may have come in early for them.
    /// </summary>
    private float LongestStint(int car, float usual, out int stints)
    {
        var (longest, from, repair) = (0f, race.Pits[car].Complete ? 0 : -1, pits.LongestStand(car));
        stints = 0;
        foreach (ref readonly var stop in race.Pits[car].Stops)
        {
            if (stop.DriveThrough) continue;
            var laps = stop.Lap - from;
            var otherTyres = TyreMark.KindOf(stop.TyreBefore) != TyreMark.KindOf(stop.TyreAfter);
            if (from >= 0 && stop.StandSeconds > ShortestStand && stop.StandSeconds < repair && (!otherTyres || laps >= usual * FullTank)) (longest, stints) = (Math.Max(longest, laps + (otherTyres ? LastLaps : 0)), stints + 1);
            from = stop.Lap;
        }
        return longest;
    }

    /// <summary>
    /// How many laps a full tank lasts in a class. Laps = the longest stint of every car, the running one included, and of these the middle one.
    /// Later = what it can last: nearly the longest of these, but not the very longest, that may be two with a stop that nobody saw. Both are
    /// believed once half of the cars have come in for fuel: the first ones have damage. Before that the player's own tank stands for his class. In a
    /// recorded race half of them had early stops, the others had only changed to slicks: for a quarter of an hour everybody was to stop at once.
    /// </summary>
    private (float Laps, float Later, bool Known) UsualOf(DriverEntry driver)
    {
        if (_classes.TryGetValue(driver.ClassId, out var known)) return known;
        var mine = driver.ClassId == race.Info.Driver(race.Me)?.ClassId ? _ownTank : float.NaN;
        var guess = mine > 0 ? Math.Max(1, mine - LastLaps) : RaceFinish.UsualStint / race.Pace.ClassGuess(driver.ClassId);
        Span<float> stints = stackalloc float[Frame.MaxCars];
        var (count, emptied) = (0, 0);
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            if (race.Info.Driver(car)?.ClassId != driver.ClassId || race.Status[car] is CarStatus.Gone or CarStatus.Disqualified) continue;
            var (done, running) = (LongestStint(car, guess, out _), race.Pits[car].StintLaps);
            if (done < mine * TankLeft) done = 0;
            if (Math.Max(done, running) > 0) stints[count++] = Math.Max(done, running);
            if (done > 0 && done >= running) emptied++;
        }
        stints[..count].Sort();
        var middle = count == 0 ? 0 : stints[count / 2];
        if (emptied >= 3 && emptied * 2 >= count) return _classes[driver.ClassId] = (middle, Math.Max(1, stints[(int)((count - 1) * NearlyLongest)] - 1), true);
        guess = float.MaxNumber(guess, middle);
        return _classes[driver.ClassId] = (guess, guess, mine > 0);
    }

    /// <summary>Laps the player gets out of a full tank and out of what he has on board, of fuel and energy the scarcer one; NaN when unknown.</summary>
    private (float Full, float Left) OwnTank()
    {
        var (full, left) = (float.PositiveInfinity, float.PositiveInfinity);
        foreach (var plan in (ReadOnlySpan<ResourcePlan>)[race.Fuel, race.Energy])
        {
            if (IsGuess(plan)) return (float.NaN, float.NaN);
            if (plan is { Available: true, Capacity: > 0, PerLap: > 0 }) (full, left) = (Math.Min(full, plan.Capacity / plan.PerLap), Math.Min(left, plan.Level / plan.PerLap));
        }
        return float.IsFinite(full) ? (full, left) : (float.NaN, float.NaN);
    }

    /// <summary>
    /// One lap says little about the use, and the first of a race least of all: a plan made from it would be another one a lap later. With what
    /// earlier sessions say it is enough, and so it is on other tyres when the laps before are known.
    /// </summary>
    public bool IsGuess(ResourcePlan plan)
    {
        if (race.Me < 0 || plan is not { Available: true, LapsKnown: 1 } || !float.IsNaN(plan.Noise)) return false;
        var laps = 0;
        foreach (ref readonly var lap in race.Laps[race.Me].All) laps += lap.CountsForFuel ? 1 : 0;
        return laps < 2;
    }

    /// <summary>A car of the player's class: it has the same tank as he, and he knows how far that goes.</summary>
    private bool IsMyTank(int car) => _ownTank > 0 && race.SameClass(car, race.Me);

    /// <summary>Middle of the last laps of the car, else of the class.</summary>
    private float EnergyUse(int car, int classId)
    {
        Span<float> uses = stackalloc float[Frame.MaxCars];
        var count = Newest(car, uses[..5]);
        if (count >= 2) return PaceBook.MedianOf(uses[..count]);
        count = 0;
        for (var other = 0; other < race.Frame.CarCount; other++)
            if (race.Info.Driver(other)?.ClassId == classId && Newest(other, uses.Slice(count, 1)) == 1) count++;
        return count == 0 ? float.NaN : PaceBook.MedianOf(uses[..count]);

        int Newest(int one, Span<float> into)
        {
            var found = 0;
            var laps = race.Laps[one].All;
            for (var i = laps.Length - 1; i >= 0 && found < into.Length; i--)
                if (laps[i].CountsForFuel && laps[i].EnergyUsed is > 0 and < 50 and var used) into[found++] = used;
            return found;
        }
    }

    private StrategyClass UsualFor(int car)
    {
        var driver = race.Info.Driver(car);
        if (!_usual.TryGetValue(driver?.ClassId ?? -1, out var known)) _usual[driver?.ClassId ?? -1] = known = StrategyClass.Of(StrategyClass.NameOf(driver));
        return known;
    }

    // ---- one car ----

    /// <summary>Seconds until the winner takes the flag, NaN when unknown.</summary>
    private double UntilTheFlag()
    {
        var finish = race.Finish;
        // The player finishes half a lap behind the winner, as far as anybody can say of any car. Whoever has had an incident on every lap has no pace of his own yet.
        if (finish.SecondsToGo >= 0) return Math.Max(0, finish.SecondsToGo - (race.Me < 0 || finish.Leader == race.Me ? 0 : PaceOf(race.Me) / 2));
        return race.Session.TimeLeft + 50;
    }

    /// <summary>Seconds per lap, the class's when the car has not shown its own.</summary>
    public float PaceOf(int car) => race.Pace[car].Forecast is > 0 and var own ? own : race.Pace[car].Early is > 0 and var early ? early : race.Pace.ClassGuess(race.Info.Driver(car)?.ClassId ?? -1);

    /// <summary>Laps this car still has to drive after its own place now. In the pits and under a yellow it is a guess like everywhere.</summary>
    public float LapsToGo(int car) => (float)((UntilTheFlag() / PaceOf(car)) + 0.5);

    public bool IsRacing(int car) =>
        race.Session is { IsRace: true, Racing: true } && race.Info.Driver(car) is { IsPaceCar: false, IsSpectator: false } && race.Frame.Cars[car].LapsCompleted >= 0
        && race.Status[car] is not (CarStatus.Gone or CarStatus.Disqualified or CarStatus.Finished);

    /// <summary>
    /// He is slower for good, on a free road. Behind others everybody is slow: in a race of four classes on an oval half of the leaders were marked as
    /// damaged, because they ran into slower cars on every lap.
    /// </summary>
    private bool HasLostPace(int car)
    {
        const int enough = 3;
        if (!(race.Pace[car].Shift > race.Pace[car].Typical * 0.015f)) return false;
        var laps = race.Laps[car].All;
        var free = 0;
        for (var i = laps.Length - 1; i >= 0 && free < enough; i--)
        {
            if (!laps[i].CountsForPace) continue;
            if ((laps[i].Marks & LapMarks.Traffic) != 0) return false;
            free++;
        }
        return free == enough;
    }

    /// <summary>What he will do next. Cheap: everybody may ask in every frame.</summary>
    public RivalPlan PlanOf(int car)
    {
        if ((uint)car >= (uint)race.Frame.CarCount || !IsRacing(car)) return RivalPlan.Unknown;
        ref readonly var sample = ref race.Frame.Cars[car];
        var tank = _tanks[car];
        var left = LeftOf(car, tank.Laps);
        var energy = tank.Use > 0 && sample.EnergyFraction >= 0 ? left : float.NaN;
        var plan = RivalPlan.Unknown with { EnergyLaps = energy, Damaged = (sample.Flags & CarFlags.Repair) != 0 || HasLostPace(car), SavingFuel = Lifts.Saves(car), NetGap = NetGap(car), Threat = Threat(car) };
        var need = NeedOf(car);
        if (float.IsNaN(left) || float.IsNaN(need) || !tank.Known) return plan;
        // Nobody stops who gets home without.
        var needs = StopsAgain(car, need, LapsToGo(car));
        var place = sample.InWorld ? sample.LapFraction : 0;
        var requested = (sample.Flags & CarFlags.PitRequested) != 0 && !race.Pits[car].InLane;
        var isExpected = needs >= 0.5f;
        plan = plan with { StopSoon = 0, StopsOwed = isExpected ? Math.Max(FewestOwed, need) : 0, Trust = energy >= 0 || requested ? Trust.Measured : Trust.Estimated };
        // Whether what he fills in now takes him to the flag, nobody knows before he is out again. The stop is in the book a second after he has left the lane.
        if (race.Pits[car].IsIn) return plan with { Trust = Trust.Unknown };
        // Whatever he did before, nobody drives farther than the tank holds, and those of the class are alike.
        var (last, doubt) = energy >= 0 || car == race.Me ? (left + place, EnergyDoubt) : LastLine(car);
        var soon = requested ? 0.95f : needs * Math.Max(tank.Sure * StopsWithin(Soon, left, tank.Doubt), StrategyGap.Below(Soon + 1 - last, doubt));
        // He comes in at the end of a lap: of the last one that his energy lasts, else of the one nearest to what he has shown.
        var line = requested ? 1 : Math.Max(1, MathF.Floor(Math.Min(last, left + place + 0.5f)));
        var must = requested ? 1 : needs >= Certain && float.IsFinite(last) ? Math.Max(1, MathF.Floor(last)) : float.NaN;
        return plan with { LapsUntilStop = requested || isExpected ? line - place : float.NaN, MustStopIn = must - place, StopSoon = soon };
    }

    /// <summary>
    /// Full tanks a car still has to take when it drives so many laps more, 0 when it gets home without, NaN when nobody knows its tank. It is asked for the number of
    /// laps of the race, and the player's own plan hangs on that number: so what he will do says nothing here.
    /// </summary>
    public float OwedFor(int car, float laps) =>
        IsRacing(car) && _tanks[car].Known && NeedOf(car, laps) is var need && !float.IsNaN(need) ? StopsAgain(car, need, laps, likeHim: false) >= 0.5f ? Math.Max(FewestOwed, need) : 0 : float.NaN;

    /// <summary>Chance of a stop within so many laps, for a car whose tank still holds so many, as far as anybody knows.</summary>
    private static float StopsWithin(float laps, float left, float doubt)
    {
        var (then, now) = (StrategyGap.Below(laps - left, doubt), StrategyGap.Below(-left, doubt));
        return 1 - ((1 - then) / Math.Max(1e-3f, 1 - now) * MathF.Pow(1 - Surprise, laps));
    }

    public float DoubtOf(int car) => _tanks[car].Doubt;

    /// <summary>Laps from the last line on that the tank of a car of the player's class lasts, and how far that may be wrong. What went in at a stop is known less well than the size of the tank.</summary>
    private (float Laps, float Doubt) LastLine(int car) =>
        IsMyTank(car) ? ((_ownTank * _filled[car]) - race.Pits[car].StintLaps, _ownTank * (_filled[car] < 1 ? FillDoubt : OwnTankDoubt)) : (float.PositiveInfinity, OwnDoubt);

    /// <summary>Chance that the next stop comes within a lap and a half of the lap on which it is expected.</summary>
    public float StopsInBar(int car) => 1 - (2 * StrategyGap.Below(-1.5f, _tanks[car].Doubt)) - (Surprise * Math.Max(0, PlanOf(car).LapsUntilStop));

    /// <summary>What a stop costs before the crew has done anything.</summary>
    private float Driving => pits.Drive + pits.Extra + Lateness;

    /// <summary>How long a car stands for such a share of a full tank. In the player's class the crew is the same as his.</summary>
    private float StandFor(int car, float share)
    {
        if (!race.SameClass(car, race.Me)) return share * (pits.UsualStand(race.Info.Driver(car)?.ClassId ?? -1) is > 0 and var seen ? seen : UsualStand);
        var full = pits.FullStop;
        return pits.Crew.Stand(new StopWork(full.Litres * share, full.Energy * share, TakesTyres ? 4 : 0));
    }

    /// <summary>Seconds the next stop of this car will cost: near the end it only takes what it needs.</summary>
    public float NextStopLoss(int car) => StopLoss(car, PlanOf(car).StopsOwed);

    /// <param name="tanks">What it still needs to the flag, in full tanks.</param>
    private float StopLoss(int car, float tanks) => Driving + StandFor(car, tanks >= 0 ? Math.Clamp(tanks, 0.15f, 1) : 1);

    /// <summary>Seconds a car that is in the lane now will still lose there.</summary>
    public float StillInLane(int car) => race.Pits[car] is { InLane: true, LaneSeconds: > 0 } ? RestOf(car, NextStopLoss(car)) : 0;

    /// <summary>
    /// What is left of so many seconds in the pits when the first visit is going on now. The way in and the time in the lane are lost already, but for what
    /// the others need for the same piece of road. The way out is still to come, and nothing else when the player's crew has let him go.
    /// </summary>
    private float RestOf(int car, float seconds)
    {
        var (visit, here, road, isMine) = (race.Pits[car], race.Frame.Cars[car].LapFraction, pits.Road(car), car == race.Me);
        var (gone, ahead) = (race.Curves.Seconds(car, race.Track.PitEntry, here).Value, race.Curves.Seconds(car, here, race.Track.PitExit).Value);
        var wayOut = pits.WayOut + (ahead > 0 && ahead < road ? ahead / road * Math.Max(0, pits.Drive - road) : 0);
        var lost = pits.WayIn + visit.LaneSeconds - (gone > 0 && gone < visit.LaneSeconds ? gone : 0);
        var first = Math.Min(seconds, race.Status.OpenPenalties(car) > 0 ? Driving : isMine && _ownStops is [var mine, ..] ? mine : StopLoss(car, NeedOf(car)));
        var isDone = !visit.InLane || (isMine && race.Pits.Mine.Step is StopStep.Go or StopStep.Out);
        return seconds - first + Math.Max(wayOut, isDone ? 0 : first - lost);
    }

    /// <summary>
    /// What a car that has just come out still loses on cold tyres until its first lap is over. Without it everybody who has stopped a lap after the driver seems to be ahead of him
    /// for one lap: in a race he came out "net P eleven" and finished where he had been before, in front of most of them.
    /// </summary>
    private float StillCold(int car)
    {
        var (pit, here, exit, usual) = (race.Pits[car], race.Frame.Cars[car].LapFraction, race.Track.PitExit, PaceOf(car));
        if (pit is { IsIn: true } or not { Stops: [.., { DriveThrough: false }] } || !(usual > 0)) return 0;
        // To the end of the first whole lap: where the lane ends before the line, that is the lap after it.
        var road = exit > 0.5f ? 2 - exit : 1 - exit;
        var (gone, done) = (Math.Max(0, race.Frame.SessionTime - pit.LeftAt) / usual, LapPlace.Ahead(exit, here));
        // Less than one lap after the exit the place on the road says how far he is, after it the clock.
        var share = (gone > 0.9 ? gone : done) / road;
        return share is >= 0 and < 1 ? pits.WayOut * (float)(1 - share) : 0;
    }

    /// <summary>Seconds this car still loses in the pits, NaN when nobody can tell. A stop that is going on has cost a part of it already.</summary>
    public float StopsToCome(int car)
    {
        var (driving, isIn) = (Driving, race.Pits[car] is { Visiting: true, LaneSeconds: > 0 });
        var seconds = StopsOf(car, driving, isIn) + (Math.Clamp(race.Status.OpenPenalties(car), 0, 3) * driving);
        return isIn && !float.IsNaN(seconds) ? RestOf(car, seconds) : seconds + StillCold(car);
    }

    /// <summary>What all its stops cost, the one that is going on included.</summary>
    private float StopsOf(int car, float driving, bool isIn)
    {
        var planned = car == race.Me && _ownStops is not null ? _ownSeconds : float.PositiveInfinity;
        // What has run into the player's tank since he came in belongs to this stop.
        var need = isIn && car == race.Me ? _ownNeed : NeedOf(car);
        if (!float.IsFinite(need)) return float.IsFinite(planned) ? planned : float.NaN;
        // Only the last two tanks are in doubt. What he needs he takes in equal parts, as the player's plan does: where the tyres are changed beside the
        // fuel a full tank and then a cup of it would take twenty seconds longer, and everybody else would seem to lose them.
        var (seconds, chance) = (0f, 1f);
        for (var stops = Math.Max(0, MathF.Floor(need) - 1); chance > 0; stops++)
        {
            var more = stops < need + 0.5f ? StopsAgain(car, need - stops, LapsToGo(car)) : 0;
            if (stops > 0) seconds += (chance - more) * stops * (driving + StandFor(car, Math.Clamp(need / stops, 0, 1)));
            chance = more;
        }
        // A plan with more stops than the others make pays for them with quicker laps, or it would not be the plan.
        return Math.Min(planned, seconds);
    }

    /// <summary>Laps a car can still do when a full tank lasts for so many, NaN when nobody can tell. The player's level is known, the others only show how long they have been out.</summary>
    private float LeftOf(int car, float full)
    {
        ref readonly var sample = ref race.Frame.Cars[car];
        var (use, stint) = (_tanks[car].Use, race.Pits[car].StintLaps);
        if (use > 0 && sample.EnergyFraction >= 0) return sample.EnergyFraction * 100 / use;
        if (car == race.Me && OwnTank() is { Left: >= 0 } own) return own.Left / own.Full * full;
        return stint < 0 ? float.NaN : (full * _filled[car]) - stint - (sample.InWorld ? sample.LapFraction : 0);
    }

    /// <summary>Full tanks a car still needs to the flag, NaN when nobody can tell.</summary>
    private float NeedOf(int car) => NeedOf(car, LapsToGo(car));

    private float NeedOf(int car, float laps) => _tanks[car] is { Later: > 0 } tank && LeftOf(car, tank.Holds) is var left && !float.IsNaN(left) ? (laps - Math.Max(0, left)) / tank.Later : float.NaN;

    private float OwnNeed() => race.Me >= 0 ? NeedOf(race.Me) : float.NaN;

    /// <summary>
    /// Chance that a car that misses so much of a tank comes in for it. The player's own plan tells something about his class: who misses as
    /// much as he does will do as he does. But nobody comes in for a drop that he can save, and what a tank misses is known only of his own and
    /// of one that was full at the start of the stint: whoever has stopped has taken enough. In a recorded race the player came in for a drop, and
    /// so the leader, who missed nothing, was to do the same.
    /// </summary>
    /// <param name="laps">Laps he still drives.</param>
    /// <param name="likeHim">The player's plan counts.</param>
    private float StopsAgain(int car, float missing, float laps, bool likeHim = true)
    {
        var (seesEnergy, isMyTank, pit) = (_tanks[car].Use > 0, IsMyTank(car), race.Pits[car]);
        var (stretch, doubt) = seesEnergy ? (EnergyStretch, EnergyTankDoubt) : (Stretch, isMyTank ? OwnTankDoubt : TankDoubt);
        var saved = isMyTank ? MostSaved * laps / _ownTank : 0;
        // What went in at a stop is a guess, and he will have taken enough. But before the first one the tank was full.
        if (!seesEnergy && isMyTank && pit is { Complete: true, Count: 0 }) stretch = Math.Min(stretch, saved);
        if (likeHim && _ownStops is { } own && race.SameClass(car, race.Me) && _ownNeed - own.Count is > -1 and < 1 and var without)
        {
            // What he will do without another stop, and what he would rather come in for.
            var (most, comesFor) = (Math.Max(stretch, without + Alike), without + 1 - Alike);
            if (car == race.Me) stretch = Math.Min(most, comesFor);
            else stretch = seesEnergy || (_filled[car] >= 1 && (pit.Complete || pit.Count > 0)) ? Math.Min(most, Math.Max(comesFor, Math.Min(saved, ADrop))) : most;
        }
        return StrategyGap.Below(missing - stretch, doubt);
    }

    // ---- two cars ----

    /// <summary>Seconds one car is in front of another in the race, whole laps included; negative when it is behind. Measured at this moment, whatever the table shows.</summary>
    public float Lead(int car, int other)
    {
        var laps = race.Frame.Cars[car].RaceDistance - race.Frame.Cars[other].RaceDistance;
        if (double.IsNaN(laps)) return float.NaN;
        var (behind, ahead) = laps >= 0 ? (other, car) : (car, other);
        var seconds = race.Standings.LiveGap(behind, ahead);
        // Side by side the game may still have the old order.
        if (float.IsNaN(seconds)) seconds = race.Curves.Gap(behind, ahead).Value + ((float)Math.Floor(Math.Abs(laps)) * PaceOf(behind));
        return laps >= 0 ? seconds : -seconds;
    }

    /// <summary>Seconds a car of the player's class is ahead with everybody's stops made. Whose stops nobody knows owes as much as the player.</summary>
    private float NetGap(int car)
    {
        if (car == race.Me || race.Me < 0 || !race.SameClass(car, race.Me)) return float.NaN;
        var more = StopsToCome(car) - StopsToCome(race.Me);
        return Lead(car, race.Me) - (float.IsNaN(more) ? 0 : more);
    }

    /// <summary>Chance that the order of the two changes before the flag: by their stops, their pace and the usual spread. Accidents are left out, or everybody would be everybody's rival.</summary>
    private float Threat(int car)
    {
        var (gap, laps) = (NetGap(car), race.Finish.LapsToGo);
        if (float.IsNaN(gap) || !(laps >= 0)) return float.NaN;
        var front = InFront(gap, PaceOf(car) - PaceOf(race.Me), laps, race.Me);
        return race.Frame.Cars[car].RaceDistance > race.Frame.PlayerCar.RaceDistance ? 1 - front : front;
    }

    /// <summary>Chance that a car that is so many seconds ahead with all stops counted, and so much slower per lap, is in front at the flag.</summary>
    private float InFront(float gap, float slower, float laps, int me)
    {
        var (spread, counted) = StrategyGap.ToTheFlag(UsualFor(me), Math.Max(laps, 0.5f), PaceOf(me));
        return StrategyGap.Below(gap - (slower * counted), MathF.Sqrt((spread * spread) + (StopNoise * StopNoise)));
    }

    /// <summary>
    /// Class position with everybody's remaining stops counted, 0 when unknown: in a replay from a file nobody knows how far a tank goes before some cars
    /// have stopped. A place is won or lost only when it is by more than a second and a half: two cars that are level would change it every time.
    /// </summary>
    public int CountPlaces()
    {
        const float play = 1.5f;
        if (race.Me < 0 || !IsRacing(race.Me) || race.Frame.PlayerCar is { InWorld: false } or { LapsCompleted: < 3 } || !_tanks[race.Me].Known) return 0;
        var place = 1;
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            // Who has taken the flag stays where he is, and does not make room for everybody who is still on his last lap.
            if (race.Laps[car].Finished && race.SameClass(car, race.Me) && race.Standings.PlaceOf(car) is > 0 and var final && final < race.Standings.PlaceOf(race.Me)) place++;
            var gap = IsRacing(car) ? NetGap(car) : float.NaN;
            _order[car] = float.IsNaN(gap) ? (sbyte)0 : gap > -play * _order[car] ? (sbyte)1 : (sbyte)-1;
            if (_order[car] > 0) place++;
        }
        return place;
    }

    /// <summary>See <see cref="StrategyDesk.Catch"/>.</summary>
    public CatchForecast Catch(int chaser, int target, int laps)
    {
        var none = new CatchForecast(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, laps, float.NaN, float.NaN, float.NaN, float.NaN, 0, Trust.Unknown);
        if (!IsRacing(chaser) || !IsRacing(target) || chaser == target) return none;
        var (one, two) = (race.Pace[chaser], race.Pace[target]);
        var gap = Lead(target, chaser);
        var clean = Math.Min(one.CleanLaps, two.CleanLaps);
        if (float.IsNaN(gap) || !(one.Forecast > 0) || !(two.Forecast > 0)) return none with { Gap = gap, CleanLaps = clean };
        var until = float.MinNumber(LapsToGo(chaser), float.MinNumber(PlanOf(chaser).LapsUntilStop, PlanOf(target).LapsUntilStop));
        var changing = race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter;
        return StrategyGap.Of(UsualFor(chaser), gap, two.Forecast - one.Forecast, one.Forecast, laps, until, changing, Ranges, clean);
    }
}
