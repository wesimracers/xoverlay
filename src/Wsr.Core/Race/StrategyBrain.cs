using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Thinks about the player's race: which stops, how good are the others, what would change the choice. Input in, answer out; it
/// belongs to the worker. Every number that is not known for sure is drawn again and again, the same way for all plans, so that a
/// comparison does not depend on luck.
/// </summary>
internal sealed partial class StrategyBrain
{
    /// <summary>Seconds: laps that cost less more than the best one belong to the window, and a new plan must be better by more than this.</summary>
    private const float AsGood = 2, WorthChanging = 2;
    private const float SureEnough = 0.7f, LikelyEnough = 0.65f;
    /// <summary>Saving more than this share of fuel over a stint costs more than it brings. Over few laps a driver can do nearly twice as much.</summary>
    private const float LongSaving = 0.08f;
    private const int FewLaps = 5, ManyLaps = 20;
    /// <summary>What saving costs per lap of 95 s: this times the square of the saved share. Lifting a little is nearly free, a lot is dear.</summary>
    public const float SavingCost = 100;
    /// <summary>Laps for which the traffic after a stop is looked at, and how much of it is still true one lap later.</summary>
    private const int LapsAhead = 8;
    private const float TrafficHolds = 0.8f;
    /// <summary>What costs so many seconds more is no choice any more.</summary>
    private const float WorthALook = 45;
    private const int Draws = 64;
    /// <summary>Seconds that a litre on board costs on a lap of 95 s, and the share of its time that the first full lap on new tyres takes longer.</summary>
    private const float LitreOnBoard = 0.0223f, ColdTyres = 0.006f;
    /// <summary>Share of a lap that wet tyres cost on a dry road.</summary>
    private const float WetInTheDry = 0.115f;
    /// <summary>Laps: a tank that is short of a whole lap by so little is good for it.</summary>
    private const float Hair = 0.02f;
    private const int FullestTank = 150, MostStates = 20000;

    private readonly List<StrategyPlanner> _planners = [];
    private readonly Draw[] _draws = new Draw[Draws];
    /// <summary>Room for the stops of a race of a day with stints of ten minutes.</summary>
    private readonly Stop[] _buffer = new Stop[150];
    private StrategyInput _in = new();
    private World[] _worlds = [];
    private readonly Dictionary<(StrategyPlanner, int, int?), RejoinForecast[]> _exits = [];
    private int _used, _fewest;
    /// <summary>The plans of the best way to save.</summary>
    private List<Idea> _saved = [];

    /// <summary>The luck of one race: standard deviations of what is not known.</summary>
    private readonly record struct Draw(float Lane, float Tyres, float Fade, float Weight, float Saving, float Traffic, float World);

    /// <summary>One way the race may go on: how long it lasts and when it rains.</summary>
    private readonly record struct World(StrategyPlanner Planner, StintProblem Problem, int Laps, float Chance)
    {
        /// <summary>From the end of this lap on he sees that the rain comes otherwise than in the likeliest world, and what is best from there. Null: how long a race lasts he does not see.</summary>
        public int Apart { get; init; }
        public Stop[]? Else { get; init; }
    }

    /// <summary>A plan, worked out for every world.</summary>
    /// <param name="First">Laps before the first stop, -1 = no stop in the likeliest world.</param>
    /// <param name="Save">Share of the fuel to be saved on every lap.</param>
    /// <param name="Bare">Seconds to be expected. Cost: the same with the traffic after the first stop.</param>
    private sealed record Idea(World[] Worlds, Stop[][] Stops, int First, float Save, float Bare, float Cost)
    {
        public Stop[] Likely => Stops[0];
    }

    public StrategyBrain()
    {
        var dice = new Random(20261224);
        for (var i = 0; i < Draws; i++) _draws[i] = new Draw(Bell(dice), Bell(dice), Bell(dice), Bell(dice), Bell(dice), Bell(dice), (i + 0.5f) / Draws);
    }

    private static float Bell(Random dice) => MathF.Sqrt(-2 * MathF.Log(1 - dice.NextSingle())) * MathF.Cos(MathF.Tau * dice.NextSingle());

    public StrategyAnswer Solve(StrategyInput input)
    {
        if (!Prepare(input)) return new StrategyAnswer();
        var normal = Ideas(_worlds, 0);
        var best = Cheapest(normal);
        var saving = SavingIdea(normal, out var share);
        if (best is null) return new StrategyAnswer { Rejoin = ExitsWith(_worlds[0], 1, TyresPlanned) };
        var least = saving is not null && saving.Cost < best.Cost ? saving : best;
        // One more stop than he needs is a bet on tyres that fade. How fast they do is often only what is usual in the class, so it has to be nearly certain.
        if (Cheapest(normal.Append(saving).OfType<Idea>().Where(idea => idea.Likely.Length < least.Likely.Length)) is { } fewer && Better(Sample(least), Sample(fewer)) < SureEnough) least = fewer;
        var plan = StandBy(least, normal, saving);
        // On the last lap nobody can stop any more, but the tank may still be short of the line.
        if (_worlds[0].Laps == 0 && ShareFor(0, 0) is > 0 and var rest) plan = plan with { Save = Math.Min(rest, ResourcePlan.MostSaving) };

        // The best one of every idea: another number of stops, other tyres.
        List<Idea> ideas = [plan];
        void Offer(Idea? idea)
        {
            if (idea is not null && idea.Cost < plan.Cost + WorthALook && !ideas.Any(other => IsSame(other, idea))) ideas.Add(idea);
        }
        Offer(least);
        Offer(best);
        Offer(saving);
        foreach (var same in normal.GroupBy(idea => idea.Likely.Length)) Offer(Cheapest(same));
        if (plan.First >= 0 && _worlds[0].Problem.OnOther is not null)
            Offer(Make(plan.Worlds, plan.Likely.Length, plan.First, plan.Save, (plan.Likely[0].Range, plan.Likely[0].Tyres == 1 ? 0 : 1)));

        var costs = ideas.ConvertAll(Sample);
        var cheapest = ideas.Min(idea => idea.Cost);
        var places = Places(ideas, costs);
        var options = new List<StopOption>();
        for (var i = 0; i < ideas.Count; i++)
            options.Add(OptionOf(ideas[i]) with { Cost = ideas[i].Cost - cheapest, Position = places[i], Chance = i == 0 ? float.NaN : Better(costs[i], costs[0]), Hinge = i == 0 ? default : HingeOf(ideas[i], plan) });
        var chosen = options[0];
        options.RemoveAll(option => option != chosen && option.Stops.Any(static stop => stop is { Fuel: <= 0, Energy: not > 0, Tyres: TyreMark.Unknown }));
        options.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        var more = Cheapest(normal.Where(idea => idea.Likely.Length == best.Likely.Length + 1));
        var (goal, wish) = GoalOf(chosen, plan);
        return new StrategyAnswer
        {
            Options = options, Plan = chosen, Window = WindowOf(plan, normal), Rejoin = ExitsWith(plan.Worlds[0], Math.Max(1, plan.Likely.Length), plan.First < 0 ? null : plan.Likely[0].Tyres), FreeTyres = FreeTyresAt(chosen),
            ExtraStop = more is null ? _worlds[0].Problem.StopCost(1, false) : more.Bare - best.Bare,
            StopSeconds = SecondsOf(plan), Doors = DoorsOf(plan, best, saving, share), Goal = goal, Wish = wish, Letters = LettersOf(normal, plan, chosen, options),
        };
    }

    /// <summary>The driver's own plan against the one we stand by, with the same luck. Null when nobody can say.</summary>
    public StopOption? Try(StrategyInput input, PlanQuestion question)
    {
        // What wet tyres cost on a dry road is known. How dry ones go on a wet road nobody knows before somebody has tried.
        var isNew = float.IsNaN(input.Gain) && input.Rain.Chance == 0;
        if (isNew && question.Tyres == TyreKind.Dry && IsWet(input.Tyre)) return null;
        if (isNew && question.Tyres == TyreKind.Wet && !IsWet(input.Tyre)) input = input with { Gain = -WetInTheDry * input.Pace };
        if (!Prepare(input)) return null;
        var normal = Ideas(_worlds, 0);
        var saving = SavingIdea(normal, out _);
        if (Cheapest(saving is null ? normal : [.. normal, saving]) is not { } best) return null;
        Idea? own;
        if (question.StopInLaps < 0) own = WithoutStops(normal, saving);
        else
        {
            var first = Math.Min(question.StopInLaps, _worlds[0].Problem.Range);
            var planned = Cheapest(normal.Where(idea => idea.First == first));
            if (planned is null) return null;
            var exact = planned.Likely[0];
            if (question.Tyres is { } tyres) exact = exact with { Tyres = TyresOf(tyres) };
            if (RangeAfter(question, first) is { } range) exact = exact with { Range = range };
            own = Enumerable.Range(1, planned.Likely.Length + 2).Select(count => Make(_worlds, count, first, 0, (exact.Range, exact.Tyres))).Where(idea => idea is not null).MinBy(idea => idea!.Cost);
        }
        if (own is null || !(own.Cost < 1e6f)) return null;
        var plan = StandBy(best, normal, saving);
        var (mine, ours) = (Sample(own), Sample(plan));
        return OptionOf(own, question) with { Cost = Math.Max(0, own.Cost - Math.Min(best.Cost, own.Cost)), Position = Places([plan, own], [ours, mine])[1], Chance = Better(mine, ours), Hinge = HingeOf(own, plan) };
    }

    // ---- the problem ----

    private bool Prepare(StrategyInput input)
    {
        _in = input;
        _used = 0;
        _saved = [];
        _exits.Clear();
        if (input.Lengths.Length == 0 || !input.Fuel.IsKnown || !(input.Pace > 0) || (input.HasEnergy && !input.Energy.IsKnown)) return false;
        var problem = ProblemOf(0);
        var laps = input.Lengths.Max(length => length.Laps) - input.Lap;
        if (input.Rain.Chance > 0.1f && !float.IsNaN(input.Rain.Earliest))
        {
            // Three ways: it stays dry, it rains as early as it can, or as late as it can.
            var (chance, likely) = (input.Rain.Chance, input.Lengths[0].Laps - input.Lap);
            (float From, float Chance)[] ways = [(float.NaN, 1 - chance), (input.Rain.Earliest, chance / 2), (input.Rain.Latest, chance / 2)];
            ways = [.. ways.OrderByDescending(way => way.Chance)];
            _worlds = new World[ways.Length];
            for (var i = 0; i < ways.Length; i++)
            {
                var world = new World(Next(), InRain(problem, ways[i].From, likely), likely, ways[i].Chance);
                // Three times as much to work out, so one stop more than needed has to do.
                world.Planner.Solve(world.Problem, Math.Max(0, CountsFor(world.Problem) - 1));
                var apart = (int)MathF.Ceiling(float.MinNumber(ways[0].From, ways[i].From));
                _worlds[i] = i == 0 ? world : world with { Apart = apart, Else = BestIn(world, apart, likely - 1) };
            }
        }
        else
        {
            var planner = Next();
            planner.Solve(problem with { Laps = Math.Max(0, laps) }, CountsFor(problem with { Laps = laps }), laps - (input.Lengths.Min(length => length.Laps) - input.Lap));
            // Numbers that are hardly possible are left out before: what is left is the whole.
            var all = input.Lengths.Sum(length => length.Chance);
            _worlds = [.. input.Lengths.Select(length => new World(planner, problem, Math.Max(0, length.Laps - input.Lap), length.Chance / all))];
        }
        _fewest = FewestStops(_worlds[0].Problem, _worlds[0].Laps);
        return true;
    }

    private StrategyPlanner Next()
    {
        if (_used == _planners.Count) _planners.Add(new StrategyPlanner());
        return _planners[_used++];
    }

    private static int FewestStops(StintProblem problem, int laps) => laps <= problem.Range ? 0 : (int)Math.Ceiling((laps - problem.Range) / (double)Math.Max(1, problem.Full));

    /// <summary>Every number of stops up to two more than needed, or in very long races just the best: more would take too long.</summary>
    private static int CountsFor(StintProblem problem) => FewestStops(problem, problem.Laps) + 2 is var counts && counts <= StrategyPlanner.MostCounted && problem.Laps * problem.Full * counts < MostStates ? counts : 0;

    /// <param name="save">Share of the fuel saved per lap.</param>
    private StintProblem ProblemOf(float save)
    {
        var (range, spare, home, full, fill) = (float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, 0f);
        foreach (var (supply, rate) in Supplies())
        {
            var use = supply.PerLap * (1 - save);
            (range, home) = (Math.Min(range, AtTheLine(supply, supply.Reserve, use) / use), Math.Min(home, AtTheLine(supply, KeptToTheFlag(supply), use) / use));
            spare = Math.Min(spare, AtTheLine(supply, supply.Reserve / 2, use) / use);
            (full, fill) = (Math.Min(full, (supply.Capacity - supply.Reserve) / use), Math.Max(fill, use / rate));
        }
        // For this there is a reserve: some drops more than usual, and the stop that was planned for the next lap would come at the end of this one, with seconds to go.
        if (_in.Standing is [{ Lap: var planned }, ..] && (int)(range + Hair) == planned - _in.Lap - 1 && spare + Hair >= planned - _in.Lap) range = planned - _in.Lap;
        if (_in.Lengths[0].Laps - _in.Lap <= (int)(home + Hair)) range = home;
        var second = _in.Pace / 95;
        // A tank that holds more than the race needs is as good as one that holds just that.
        var most = Math.Clamp(_in.Lengths.Max(length => length.Laps) - _in.Lap + 1, 1, FullestTank);
        var unit = new StintProblem
        {
            Laps = Math.Max(0, _in.Lengths[0].Laps - _in.Lap), Range = (int)Math.Clamp(range + Hair, 0, most), Full = (int)Math.Clamp(full + Hair, 1, most),
            Age = Math.Max(0, _in.TyreAge) + 1, Life = Life(_in.TyreLife, _in.TyreAge + 1), NewLife = Life(_in.NewTyreLife, 0),
            Lane = _in.Drive + _in.Extra + _in.Late + _in.Crew.FuelHose, FillLap = fill, FourTyres = _in.Crew.FourTyres, Together = _in.Crew.TyresBesideFuel,
            Fade = _in.Fade, Weight = LitreOnBoard * second * _in.Fuel.PerLap, Warming = _in.Pace * ColdTyres,
            Yellows = _in.Yellows * _in.Pace / 3600, IsChanging = _in.IsChanging,
        };
        // Only dry tyres can run out.
        if (_in.Sets == 0) unit = unit with { Sets = IsWet(_in.Tyre) ? (true, false) : (false, true) };
        if (float.IsNaN(_in.Gain)) return unit;
        // Nobody can look far ahead: the trend of now counts for ten laps, then it stays as it is.
        var other = new float[11];
        for (var lap = 0; lap < other.Length; lap++) other[lap] = -Math.Clamp(_in.Gain + (_in.GainTrend * (lap + 1)), -0.3f * _in.Pace, 0.15f * _in.Pace);
        return unit with { OnOther = other };

        static int Life(float left, int age) => float.IsNaN(left) ? int.MaxValue : age + (int)Math.Clamp(left, 0, 1000);
    }

    /// <summary>A tyre that nobody knows is taken for a dry one.</summary>
    private static bool IsWet(char tyre) => TyreMark.KindOf(tyre) == TyreKind.Wet;

    /// <summary>What is used up, and how much of it per second the crew fills in.</summary>
    private IEnumerable<(Supply Supply, float Rate)> Supplies()
    {
        yield return (_in.Fuel, Math.Max(0.1f, _in.Crew.LitresPerSecond));
        if (_in.HasEnergy) yield return (_in.Energy, Math.Max(0.1f, _in.Crew.EnergyPerSecond * 100));
    }

    /// <summary>What can still be used at the next line when so much has to stay in the tank, never below 0.</summary>
    private float AtTheLine(in Supply supply, float kept, float use) => Math.Max(0, supply.Level - kept - (use * (1 - _in.Share)));

    /// <summary>
    /// The nearer the flag, the less can go wrong: with two laps to go nobody comes in for a cup of fuel because of the reserve. Only that
    /// part of it counts that the laps to come may really need.
    /// </summary>
    private float KeptToTheFlag(in Supply supply)
    {
        const float least = 0.1f, nineOfTen = 1.6f;
        var laps = Math.Min(_in.Lengths[0].Laps - _in.Lap + 1, supply.Level / supply.PerLap);
        return supply.Noise > 0 ? Math.Clamp(nineOfTen * supply.Noise * MathF.Sqrt(laps), supply.Reserve * least, supply.Reserve) : supply.Reserve / 2;
    }

    /// <summary>Dry tyres lose more and more from the first drops on; wet ones lose on a dry track.</summary>
    private StintProblem InRain(StintProblem problem, float from, int laps)
    {
        const float wetInTheRain = 0.12f, dryInTheRain = 0.27f, perLap = 0.05f;
        var (dry, wet) = (new float[laps + 1], new float[laps + 1]);
        for (var lap = 0; lap <= laps; lap++)
        {
            var rained = lap + 1 - from;
            (dry[lap], wet[lap]) = rained > 0 ? (Math.Min(dryInTheRain, perLap * rained) * _in.Pace, wetInTheRain * _in.Pace) : (0, WetInTheDry * _in.Pace);
        }
        return problem with { Laps = laps, OnMine = IsWet(_in.Tyre) ? wet : dry, OnOther = IsWet(_in.Tyre) ? dry : wet };
    }

    // ---- ideas ----

    /// <summary>Every plan worth a look: for each number of stops, each lap on which the first one can be made.</summary>
    private List<Idea> Ideas(World[] worlds, float save)
    {
        var (problem, laps) = (worlds[0].Problem, worlds[0].Laps);
        var fewest = FewestStops(problem, laps);
        var ideas = new List<Idea>();
        for (var count = fewest; count <= (worlds[0].Planner.Counted ? fewest + 1 : fewest); count++)
        {
            if (count == 0)
            {
                if (Make(worlds, 0, -1, save) is { } none) ideas.Add(none);
                continue;
            }
            for (var first = 0; first <= problem.Range && first < laps; first++)
            {
                if (Make(worlds, count, first, save) is { } idea) ideas.Add(idea);
                // What would be right at this stop if the weather goes the other way can be the better bet.
                foreach (var world in worlds)
                    if (first < world.Apart && BestIn(world, first, first) is [var work, ..] && Make(worlds, count, first, save, (work.Range, work.Tyres)) is { } bet) ideas.Add(bet);
            }
        }
        return ideas;
    }

    /// <summary>One plan in every world. Null when it cannot be done in the likeliest.</summary>
    private Idea? Make(World[] worlds, int count, int first, float save, (int, int)? exact = null)
    {
        var stops = new Stop[worlds.Length][];
        var cost = 0f;
        for (var i = 0; i < worlds.Length; i++)
        {
            var (planner, problem, laps, chance) = worlds[i];
            // Until he sees what the weather does, the stop is the same: on this lap, with as much fuel and these tyres.
            if (worlds[i].Else is { } other) stops[i] = first < 0 || first >= worlds[i].Apart ? other : BestIn(worlds[i], first, first, (stops[0][0].Range, stops[0][0].Tyres));
            else
            {
                var found = first >= laps ? 0 : planner.Best(count, first, laps, _buffer, exact);
                if (found < 0 && i == 0) return null;
                // A lap more can cost a stop more.
                if (found < 0) found = planner.Best(count + 1, first, laps, _buffer, exact);
                stops[i] = _buffer[..Math.Max(0, found)];
            }
            if (chance > 0) cost += chance * (problem.CostOf(stops[i], laps) + SavingSeconds(save, laps) - YellowGain(problem, stops[i]));
        }
        return new Idea(worlds, stops, stops[0].Length == 0 ? -1 : stops[0][0].After, save, cost, cost + TrafficAfter(worlds[0], stops[0].Length, first));
    }

    /// <summary>The best stops in one world when the first one is made between these laps, however many it takes; none when nobody has said what to do there and that is best.</summary>
    private Stop[] BestIn(in World world, int from, int to, (int, int)? work = null)
    {
        Stop[] best = [];
        var least = work is null ? world.Problem.CostOf([], world.Laps) : float.PositiveInfinity;
        for (var first = from; first <= Math.Min(to, world.Problem.Range); first++)
        {
            for (var count = 1; count <= (world.Planner.Counted ? StrategyPlanner.MostCounted : 1); count++)
            {
                if (world.Planner.Best(count, first, world.Laps, _buffer, work) is not (> 0 and var found) || !(world.Problem.CostOf(_buffer.AsSpan(0, found), world.Laps) is var cost && cost < least)) continue;
                (best, least) = (_buffer[..found], cost);
            }
        }
        return best;
    }

    private float SavingSeconds(float save, int laps) => (laps + 1 - _in.Share) * SavingCost * save * save * _in.SavingPrice * _in.Pace / 95;

    /// <summary>
    /// Under a full-course yellow the field crawls: whoever stops now loses only half as much. A lap later it may be green again, and only behind a closed lane that lap
    /// is the first one. A stop that only a longer race would see wins nothing in the shorter one.
    /// </summary>
    private float YellowGain(StintProblem problem, Stop[] stops)
    {
        const float stillYellow = 0.8f;
        if (!_in.Yellow || stops is not [{ After: 0 or 1 } first, ..]) return 0;
        var share = (first.After == 0) != _in.Closed ? 1 : _in.Closed ? 0 : stillYellow;
        return share * StintProblem.CheaperUnderYellow * problem.StopCost(Math.Max(0, first.Range - problem.Range + first.After), first.Tyres >= 0);
    }

    private static Idea? Cheapest(IEnumerable<Idea> ideas) => ideas.MinBy(idea => idea.Cost);

    /// <summary>The same idea: as many stops, on the same kinds of tyres. On which lap is a detail.</summary>
    private static bool IsSame(Idea one, Idea other) => one.Likely.Length == other.Likely.Length && KindsOn(one).SequenceEqual(KindsOn(other));

    /// <summary>In a long race the number of stops is no idea of its own: it follows from the stints.</summary>
    private static bool HasAsMany(Idea idea, int stops) => idea.Likely.Length == stops || (!idea.Worlds[0].Planner.Counted && idea.Likely.Length > 0 && stops > 0);

    private static int[] KindsOn(Idea idea)
    {
        var (kinds, kind) = (new int[idea.Likely.Length], 0);
        for (var i = 0; i < kinds.Length; i++) kinds[i] = kind = idea.Likely[i].Tyres < 0 ? kind : idea.Likely[i].Tyres;
        return kinds;
    }

    /// <summary>
    /// How much less has to be used per lap to get along with one stop less, or without the one that only a longer race would need. Saving
    /// that leaves as many stops as before is none: its few drops less to fill would look cheaper by a tenth.
    /// </summary>
    /// <param name="share">Share to save for one stop less in the likeliest race; NaN when there is none to save.</param>
    private Idea? SavingIdea(List<Idea> normal, out float share)
    {
        var stops = Math.Max(0, _fewest - 1);
        share = _fewest > 0 ? ShareFor(stops, _worlds[0].Laps) : float.NaN;
        if (normal.Count == 0 || _in.Rain.Chance > 0.1f) return null;
        // For which length? Every lap has its price, and a race that gets longer than that brings the stop back.
        var (save, least) = (0f, float.PositiveInfinity);
        foreach (var laps in _worlds.Select(world => world.Laps).Distinct())
        {
            if (ShareFor(stops, laps) is var one && (one <= 0 || one > MostSaving(laps)) || (_fewest == 0 && laps <= _worlds[0].Laps)) continue;
            var cost = SavingSeconds(one, laps) + (_worlds.Where(world => world.Laps > laps).Sum(world => world.Chance) * _worlds[0].Problem.StopCost(1, false));
            if (cost < least) (save, least) = (one, cost);
        }
        if (save == 0) return null;
        var problem = ProblemOf(save) with { Laps = _worlds.Max(world => world.Laps) };
        var planner = Next();
        planner.Solve(problem, CountsFor(problem), problem.Laps - _worlds.Min(world => world.Laps));
        _saved = Ideas([.. _worlds.Select(world => world with { Planner = planner, Problem = problem })], save).FindAll(idea => idea.Likely.Length <= stops);
        return Cheapest(_saved);
    }

    /// <summary>The share that is still worth saving when so many laps are left.</summary>
    private static float MostSaving(int laps) => Math.Clamp(ResourcePlan.MostSaving - ((ResourcePlan.MostSaving - LongSaving) * (laps - FewLaps) / (ManyLaps - FewLaps)), LongSaving, ResourcePlan.MostSaving);

    /// <summary>Share of the use per lap that has to be saved from now on to drive so many laps after this one with so many full tanks more, 0 when nothing has.</summary>
    private float ShareFor(int stops, int laps)
    {
        const float step = 0.001f;
        var share = 0f;
        foreach (var (supply, _) in Supplies())
            share = Math.Max(share, 1 - ((supply.Level - (stops == 0 ? KeptToTheFlag(supply) : supply.Reserve) + (stops * (supply.Capacity - supply.Reserve))) / ((laps + 1 - _in.Share) * supply.PerLap)));
        // He can stop only at the end of a lap: with what is left of a tank there nobody drives another one. And a step more, or every stint would hang on a hair.
        while (laps > 0 && share <= MostSaving(laps) && FewestStops(ProblemOf(share), laps) > stops) share += step;
        return share > 0 ? share + step : 0;
    }

    /// <summary>Home without another stop, however much has to be saved for it.</summary>
    private Idea? WithoutStops(List<Idea> normal, Idea? saving)
    {
        if (normal.Find(idea => idea.Likely.Length == 0) is { } free) return saving is { Likely.Length: 0 } && saving.Cost < free.Cost ? saving : free;
        var save = ShareFor(0, _worlds[0].Laps);
        if (save is not (> 0 and < 0.5f)) return null;
        var problem = ProblemOf(save) with { Laps = _worlds[0].Laps };
        var cost = (problem with { Range = problem.Laps }).CostOf([], problem.Laps) + SavingSeconds(save, problem.Laps);
        return new Idea([new World(Next(), problem with { Range = problem.Laps }, problem.Laps, 1)], [[]], -1, save, cost, cost);
    }

    /// <summary>
    /// The plan we stand by. Another one takes its place only when it is better by more than two seconds and likely so, or when the
    /// old one cannot be done any more: advice that changes from lap to lap is none. A stop less need not be quite as certain: the one more is the
    /// bet. In a recorded race the driver filled up instead of taking half a tank twice, and was right. But from an even chance on it would come and
    /// go with every new guess at the length of the race.
    /// </summary>
    private Idea StandBy(Idea best, List<Idea> normal, Idea? saving)
    {
        if (_in.Standing is not { } standing) return best;
        // A lap that is just out of reach for the tank: the same idea on the next possible one is no other plan. When he has stayed out on it, the best of the laps that are left counts.
        var first = standing.Length == 0 ? -1 : standing[0].Lap - _in.Lap;
        var same = (_in.StandingSave > 0 && saving is not null ? _saved : normal).Where(idea => HasAsMany(idea, standing.Length));
        var old = standing.Length > 0 && first < 0 ? Cheapest(same) : same.MinBy(idea => (Math.Abs(idea.First - first), idea.Cost));
        if (old is null || !(old.Cost < 1e6f)) return best;
        if (old.Cost - best.Cost > WorthChanging && Better(Sample(best), Sample(old)) >= (best.Likely.Length < old.Likely.Length ? LikelyEnough : SureEnough)) return best;
        // New tyres or not is often the same to a tenth of a second. What was said stays.
        if (standing.Length == 0 || TyresOf(TyreMark.KindOf(standing[0].Tyres)) is var tyres && old.Likely[0].Tyres == tyres) return old;
        return Make(old.Worlds, old.Likely.Length, old.First, old.Save, (old.Likely[0].Range, tyres)) is { } kept && kept.Cost - old.Cost < WorthChanging ? kept : old;
    }

    /// <summary>A kind of tyre as the planner says it, -1 for none and when there is no new set of it.</summary>
    private int TyresOf(TyreKind kind)
    {
        var isOther = (kind == TyreKind.Wet) != IsWet(_in.Tyre) && _worlds[0].Problem.OnOther is not null;
        return kind == TyreKind.Unknown || !(isOther ? _worlds[0].Problem.Sets.Other : _worlds[0].Problem.Sets.Mine) ? -1 : isOther ? 1 : 0;
    }

    // ---- luck ----

    /// <summary>What the plan costs in each of the races that might come.</summary>
    private float[] Sample(Idea idea)
    {
        var costs = new float[Draws];
        var (second, traffic) = (_in.Pace / 95, TrafficAfter(idea.Worlds[0], idea.Likely.Length, idea.First));
        for (var i = 0; i < Draws; i++)
        {
            var luck = _draws[i];
            var (at, world) = (0, luck.World);
            while (at < idea.Worlds.Length - 1 && world >= idea.Worlds[at].Chance) world -= idea.Worlds[at++].Chance;
            var (_, problem, laps, _) = idea.Worlds[at];
            var changed = problem with
            {
                Lane = problem.Lane + (luck.Lane * (_in.LaneKnown ? 2 : 5)), FourTyres = Math.Max(0, problem.FourTyres + (luck.Tyres * (_in.LaneKnown ? 0.5f : 2))),
                Fade = Math.Max(0, problem.Fade + (luck.Fade * second * (_in.FadeKnown ? 0.0125f : 0.04f))), Weight = problem.Weight * (1 + (0.3f * luck.Weight)),
            };
            costs[i] = changed.CostOf(idea.Stops[at], laps) + (SavingSeconds(idea.Save, laps) * MathF.Exp(0.5f * luck.Saving));
            costs[i] += (traffic * Math.Max(0, 1 + (0.5f * luck.Traffic))) - YellowGain(problem, idea.Stops[at]);
        }
        return costs;
    }

    /// <summary>How often the first one was the quicker one.</summary>
    private static float Better(float[] one, float[] other)
    {
        var better = 0f;
        for (var i = 0; i < one.Length; i++) better += one[i] < other[i] ? 1 : one[i] == other[i] ? 0.5f : 0;
        return better / one.Length;
    }
}
