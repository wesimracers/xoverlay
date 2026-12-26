using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The player among the others: where a stop leads to, how hard to drive, and what place there will be at the flag.</summary>
internal sealed partial class StrategyBrain
{
    /// <summary>Laps after the stop for which the traffic is counted, and the seconds that two cars of a train are apart at most.</summary>
    private const int LapsOut = 3;
    /// <summary>A stop so few laps away leads to a place that is as good as measured.</summary>
    private const int Near = 3;
    private const float Train = 1.5f;
    /// <summary>Seconds a pass costs where nobody has measured it: passing a slower class, being passed by a faster one.</summary>
    private const float Passing = 0.3f, BeingPassed = 0.25f;
    /// <summary>Chance from which on the stop of a rival counts as certain.</summary>
    private const float Expected = 0.7f;
    private const int Races = 256;
    /// <summary>Seconds that a repair takes on average, seen in recorded races.</summary>
    private const float Repair = 240;

    // ---- where a stop leads to ----

    /// <summary>
    /// Plays a stop on each of the next laps: my way through the lane, everybody else going on at his own pace and making his own stop.
    /// </summary>
    /// <param name="world">The likeliest one of the plan: whoever saves gets along with a stop less, and fills more at this one.</param>
    /// <param name="count">Stops still to make, that one included: who comes in once more later fills less now and is out sooner.</param>
    /// <param name="tyres">What is done with them in the plan, null = what is best on that lap.</param>
    private RejoinForecast[] ExitsWith(in World world, int count, int? tyres)
    {
        var (planner, problem, laps, _) = world;
        if (_exits.TryGetValue((planner, count, tyres), out var known)) return known;
        if (_in.Cars.Length == 0 || laps < 1) return _exits[(planner, count, tyres)] = [];
        var exits = new RejoinForecast[Math.Min(LapsAhead, Math.Min(problem.Range + 1, laps))];
        for (var first = 0; first < exits.Length; first++)
        {
            var found = planner.Best(count, first, laps, _buffer);
            if (found < 0) found = planner.Best(count + 1, first, laps, _buffer);
            // Nothing to fill any more: whoever comes in all the same gets a drop, and new tyres only where they are worth their time.
            var drop = new Stop(first, Math.Min(problem.Full, laps - first), -1);
            var stop = found > 0 && (tyres is not null || problem.Range < laps || problem.CostOf(_buffer.AsSpan(0, found), laps) < problem.CostOf([drop], laps)) ? _buffer[0] : drop;
            if (found > 0 && tyres is { } same) stop = stop with { Tyres = same };
            exits[first] = ExitAfter(first, problem.StopCost(Math.Max(0, stop.Range - (problem.Range - first)), stop.Tyres >= 0));
        }
        return _exits[(planner, count, tyres)] = exits;
    }

    /// <summary>What the plan we stand by does with the tyres at its first stop, null when it has none.</summary>
    private int? TyresPlanned => _in.Standing is [var planned, ..] ? TyresOf(TyreMark.KindOf(planned.Tyres)) : null;

    /// <summary>Seconds lost to traffic after the first of so many stops. What is said for later laps is less and less true.</summary>
    private float TrafficAfter(in World world, int count, int first) => first >= 0 && ExitsWith(world, count, TyresPlanned) is var exits && first < exits.Length && exits[first].TrafficCost is > 0 and var cost ? cost * MathF.Pow(TrafficHolds, first) : 0;

    private RejoinForecast ExitAfter(int laps, float loss)
    {
        var mine = _in.Lap - 1 + laps + (_in.ExitAfterLine ? 1 : 0) + _in.Exit;
        var seconds = ((mine - (_in.Lap - 1 + _in.Share)) * _in.Pace) + loss - _in.WayOut;
        var place = 1;
        var road = new List<(float Laps, StrategyCar Car)>();
        foreach (var car in _in.Cars)
        {
            var driven = (seconds - car.Lane) / car.Pace;
            var stops = driven >= car.LastStop || StrategyGap.Below(driven - car.NextStop, car.Doubt) >= Expected;
            // His stop may be going on when I come out: then he is not on the road.
            var inLane = stops && driven - car.NextStop < car.StopLoss / car.Pace;
            var his = car.Laps + car.Share + (stops ? Math.Max(car.NextStop, driven - (car.StopLoss / car.Pace)) : driven) - car.Exit + _in.Exit;
            if (car.Class == _in.Class && his > mine) place++;
            if (inLane) continue;
            road.Add((LapPlace.Way(mine, his), car));
        }
        // Behind the safety car the field closes up: who passes him while he stands can still be told, but not who will be near him then.
        if (_in.Yellow) return RejoinForecast.Unknown with { ClassPosition = place, PitLoss = loss * (laps < 2 ? 1 - StintProblem.CheaperUnderYellow : 1), Trust = Trust.Estimated };
        road.Sort(static (a, b) => a.Laps.CompareTo(b.Laps));
        var next = road.FindIndex(static other => other.Laps >= 0);
        var (first, last) = (next < 0 ? default : road[next], next < 0 ? road.Count - 1 : next - 1);
        var train = 0;
        for (var i = next; i >= 0 && i < road.Count && road[i].Car.Class == first.Car.Class && (i == next || (road[i].Laps - road[i - 1].Laps) * _in.Pace < Train); i++) train++;
        return new RejoinForecast
        {
            ClassPosition = place, CarAhead = next < 0 ? -1 : first.Car.Car, GapAhead = next < 0 ? float.NaN : first.Laps * _in.Pace, TrainAhead = train,
            CarBehind = last < 0 ? -1 : road[last].Car.Car, GapBehind = last < 0 ? float.NaN : -road[last].Laps * road[last].Car.Pace, TrafficCost = TrafficOf(road), PitLoss = loss,
            Trust = _in.LaneKnown && laps < Near ? Trust.Measured : Trust.Estimated,
        };
    }

    /// <summary>Seconds lost in the first laps after the stop: every meeting with another class at its price, and the laps stuck behind somebody of the own class.</summary>
    private float TrafficOf(List<(float Laps, StrategyCar Car)> road)
    {
        var (cost, stuck) = (0f, 0f);
        var usual = StrategyClass.Of(_in.ClassName);
        foreach (var (ahead, car) in road)
        {
            var closing = 1 - (_in.Pace / car.Pace);        // laps won on him with every lap of mine
            if (car.Class == _in.Class)
            {
                if (ahead < 0 || !(closing > -0.002f)) continue;
                var reached = Math.Max(0, ahead - (1 / _in.Pace)) / Math.Max(closing, 1e-4f);
                if (reached < LapsOut) stuck = Math.Max(stuck, (LapsOut - reached) * (usual.Stuck + Math.Clamp(closing * _in.Pace, 0, 0.5f)));
                continue;
            }
            if (MathF.Abs(closing) is not (> 0.005f and < 1)) continue;
            // The first meeting, and the next ones a lap later.
            for (var way = closing > 0 ? ahead < 0 ? ahead + 1 : ahead : ahead > 0 ? 1 - ahead : -ahead; way < MathF.Abs(closing) * LapsOut; way++)
                cost += PriceOf(car.Class, _in.Exit + (way / MathF.Abs(closing)), closing > 0);
        }
        return cost + stuck;
    }

    private float PriceOf(int other, float place, bool passing)
    {
        var usual = passing ? Passing : BeingPassed;
        if (Array.Find(_in.Prices, price => price.Class == other) is not { Seconds.Length: > 0 } known) return usual;
        var price = known.Seconds[(int)(LapPlace.Within(place) * known.Seconds.Length) % known.Seconds.Length];
        return float.IsNaN(price) ? usual : price;
    }

    // ---- the flag ----

    /// <summary>
    /// The place at the flag for every plan: the same races for all of them. In each one everybody has his own luck, and some have an
    /// accident.
    /// </summary>
    private float[] Places(List<Idea> ideas, List<float[]> costs)
    {
        var rivals = _in.Cars.Where(car => !float.IsNaN(car.NetGap)).ToArray();
        var places = new float[ideas.Count];
        var laps = Math.Max(1, _worlds[0].Laps + 1 - _in.Share);
        var ((gap, counted), accident) = (StrategyGap.ToTheFlag(StrategyClass.Of(_in.ClassName), laps, _in.Pace), 1 - MathF.Exp(-RaceFinish.Repairs * laps));
        // Two cars together spread like their gap does.
        var spread = gap / MathF.Sqrt(2);
        var dice = new Random(8);
        var ahead = new float[rivals.Length];
        for (var race = 0; race < Races; race++)
        {
            var mine = Luck();
            for (var i = 0; i < rivals.Length; i++) ahead[i] = rivals[i].NetGap - ((rivals[i].Pace - _in.Pace) * counted) - Luck() + mine;
            for (var idea = 0; idea < ideas.Count; idea++)
            {
                var (more, place) = (costs[idea][race % Draws] - costs[0][race % Draws], 1);
                foreach (var lead in ahead) place += lead + more > 0 ? 1 : 0;
                places[idea] += place / (float)Races;
            }
        }
        return places;

        // Seconds lost: much more often a little than a lot, and now and then minutes.
        float Luck()
        {
            var tail = MathF.Sqrt(4 / (-2 * MathF.Log(Math.Max(1e-9f, (1 - dice.NextSingle()) * (1 - dice.NextSingle())))));
            var lost = spread * Bell(dice) * tail / MathF.Sqrt(2);
            return dice.NextSingle() < accident ? lost - (Repair * MathF.Log(1 - dice.NextSingle())) : lost;
        }
    }

    // ---- how hard to drive ----

    /// <summary>
    /// Save when that wins a stop or reaches the flag, push when a car can take the place or can be caught within fifteen laps, everybody's stops
    /// counted, else hold. A word stays for two laps and changes only when the reason for the new one has lasted for two: only a real danger
    /// breaks that, a tank that does not reach the flag, or a plan that does not ask for saving any more.
    /// </summary>
    private (PaceGoal Goal, GoalWish Wish) GoalOf(StopOption plan, Idea idea)
    {
        // What stands stays until its reason is clearly gone.
        const float likely = 0.1f, hardly = 0.06f, danger = 0.3f, saving = 0.01f, hardlySaving = 0.003f;
        const float muchLikelier = 2, wider = 1.2f, tooFast = 0.015f;
        const int longest = 15, shortest = 2, known = 5;
        var before = _in.Goal;
        // How hard to fight nobody can say before the others have shown what they can do. What is missing in the tank he hears as soon as his own use is known.
        var isSaving = idea.Save >= (before.Kind == GoalKind.Save ? hardlySaving : saving) && _in.Lap > known && !_in.Yellow;
        if (!_in.GoalPossible && !isSaving) return (PaceGoal.None, default);
        var laps = Math.Clamp(_worlds[0].Laps + 1, 1, longest);
        var usual = StrategyClass.Of(_in.ClassName);
        var (ahead, behind, rival, chance, isBehind, still, isComing) = (float.NaN, float.NaN, -1, 0f, false, 0f, false);
        foreach (var car in _in.Cars)
        {
            if (float.IsNaN(car.NetGap)) continue;
            var isAhead = car.NetGap > 0;
            if (isAhead) ahead = float.MinNumber(ahead, car.NetGap);
            else behind = float.MinNumber(behind, -car.NetGap);
            // Whoever will be there before the flag leaves no room, also from half a minute away. And nobody holds up for long a car that wins a second and a half on every lap.
            var closing = _in.Pace - car.Pace;
            isComing |= !isAhead && closing * (_worlds[0].Laps + 1) > -car.NetGap;
            if (!isAhead && closing > tooFast * _in.Pace) continue;
            // Me past him, or him past me.
            var pass = isAhead ? StrategyGap.InFront(usual, car.NetGap, car.Pace - _in.Pace, _in.Pace, laps, wider) : StrategyGap.InFront(usual, -car.NetGap, _in.Pace - car.Pace, car.Pace, laps, wider);
            if (pass > chance) (rival, chance, isBehind) = (car.Car, pass, !isAhead);
            if (car.Car == before.Car && isAhead == (before.Reason == GoalReason.CarAheadIsInReach)) still = pass;
        }
        var goal = new PaceGoal(GoalKind.Hold, _in.PointsLeft is >= 0 and <= IncidentBook.OneContact ? GoalReason.PointsNearlyGone : GoalReason.NobodyNear, -1, ahead, behind, float.NaN, _in.Lap);
        // A plan that counts on saving fails when he pushes: then a stop costs more than any car could take from him.
        if (isSaving) goal = goal with { Kind = GoalKind.Save, Reason = plan.Stops.Count == 0 ? GoalReason.SavingReachesTheFlag : GoalReason.SavingSkipsAStop, Amount = plan.Save };
        else if (chance >= (before.Kind == GoalKind.Push ? hardly : likely)) goal = goal with { Kind = GoalKind.Push, Reason = isBehind ? GoalReason.CarBehindIsAThreat : GoalReason.CarAheadIsInReach, Car = rival };
        // Of two that are about as near, the one that was named stays.
        if (goal.Kind == GoalKind.Push && before.Kind == GoalKind.Push && still >= hardly && chance < still * muchLikelier) goal = goal with { Reason = before.Reason, Car = before.Car };
        if (goal is { Kind: GoalKind.Hold, Reason: GoalReason.NobodyNear } && isComing) goal = PaceGoal.None;
        var wish = _in.Wish.Kind == goal.Kind ? _in.Wish : new GoalWish(goal.Kind, _in.Lap);
        if (before.Kind == goal.Kind) return (goal with { SinceLap = before.SinceLap }, wish);
        var cannotWait = goal.Kind == GoalKind.Push ? chance >= danger : goal.Reason == GoalReason.SavingReachesTheFlag;
        var mayChange = before.Kind == GoalKind.None || cannotWait || (before.Kind == GoalKind.Save && plan.Save == 0) || (_in.Lap - before.SinceLap >= shortest && wish.SinceLap < _in.Lap);
        return (mayChange ? goal : before with { Ahead = ahead, Behind = behind }, wish);
    }
}
