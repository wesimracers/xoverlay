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
    private const float SureEnough = 0.7f;
    /// <summary>Seconds that waiting one lap with a stop is worth in changing weather, and at most: a lap later it may be clear which tyres are the right ones, and that saves a whole stop.</summary>
    private const float ChangingTrack = 1.5f, ChangingMost = 10;
    /// <summary>Share of its price that a stop is cheaper while the field crawls behind the safety car.</summary>
    private const float CheaperUnderYellow = 0.55f;
    /// <summary>Saving more than this share of fuel costs more than it brings.</summary>
    private const float MostSaving = 0.08f;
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
    /// <summary>Laps: a tank that is short of a whole lap by so little is good for it.</summary>
    private const float Hair = 0.02f;
    private const int FullestTank = 150, MostStates = 20000;

    private readonly List<StrategyPlanner> _planners = [];
    private readonly Draw[] _draws = new Draw[Draws];
    /// <summary>Room for the stops of a race of a day with stints of ten minutes.</summary>
    private readonly Stop[] _buffer = new Stop[150];
    private StrategyInput _in = new();
    private World[] _worlds = [];
    private readonly Dictionary<int, RejoinForecast[]> _exits = [];
    private int _used, _fewest;
    /// <summary>The plans of the best way to save.</summary>
    private List<Idea> _saved = [];

    /// <summary>The luck of one race: standard deviations of what is not known.</summary>
    private readonly record struct Draw(float Lane, float Tyres, float Fade, float Weight, float Saving, float Traffic, float World);

    /// <summary>One way the race may go on: how long it lasts and when it rains.</summary>
    private readonly record struct World(StrategyPlanner Planner, StintProblem Problem, int Laps, float Chance);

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
        if (best is null) return new StrategyAnswer { Rejoin = ExitsWith(1) };
        var least = saving is not null && saving.Cost < best.Cost ? saving : best;
        var plan = StandBy(least, normal, saving);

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
        var places = Places(ideas, costs, out var chances);
        var options = new List<StopOption>();
        for (var i = 0; i < ideas.Count; i++)
            options.Add(OptionOf(ideas[i]) with { Cost = ideas[i].Cost - cheapest, Position = places[i], Chance = i == 0 ? float.NaN : Better(costs[i], costs[0]), Hinge = i == 0 ? default : HingeOf(ideas[i], plan) });
        var chosen = options[0];
        options.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        var more = Cheapest(normal.Where(idea => idea.Likely.Length == best.Likely.Length + 1));
        var (goal, wish) = GoalOf(chosen, plan);
        return new StrategyAnswer
        {
            Options = options, Plan = chosen, Window = WindowOf(plan, normal), Rejoin = ExitsWith(Math.Max(1, plan.Likely.Length)), FreeTyres = FreeTyresAt(chosen),
            LitreWorth = LitreWorthOf(plan, share), ExtraStop = more is null ? _worlds[0].Problem.StopCost(1, false) : more.Bare - best.Bare,
            StopSeconds = SecondsOf(plan), Doors = DoorsOf(plan, best, saving, share), Goal = goal, Wish = wish, PlaceChances = chances, Letters = LettersOf(normal, plan, chosen, options),
        };
    }

    /// <summary>The driver's own plan against the one we stand by, with the same luck. Null when nobody can say.</summary>
    public StopOption? Try(StrategyInput input, PlanQuestion question)
    {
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
            if (question.Tyres is { } tyres) exact = exact with { Tyres = tyres == TyreKind.Unknown ? -1 : tyres == TyreMark.KindOf(_in.Tyre) || _worlds[0].Problem.OnOther is null ? 0 : 1 };
            if (RangeAfter(question, first) is { } range) exact = exact with { Range = range };
            own = Enumerable.Range(1, planned.Likely.Length + 2).Select(count => Make(_worlds, count, first, 0, (exact.Range, exact.Tyres))).Where(idea => idea is not null).MinBy(idea => idea!.Cost);
        }
        if (own is null || !(own.Cost < 1e6f)) return null;
        var plan = StandBy(best, normal, saving);
        var (mine, ours) = (Sample(own), Sample(plan));
        return OptionOf(own, question) with { Cost = Math.Max(0, own.Cost - Math.Min(best.Cost, own.Cost)), Position = Places([plan, own], [ours, mine], out _)[1], Chance = Better(mine, ours), Hinge = HingeOf(own, plan) };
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
            _worlds = [.. ways.OrderByDescending(way => way.Chance).Select(way => new World(Next(), InRain(problem, way.From, likely), likely, way.Chance))];
            // Three times as much to work out, so one stop more than needed has to do.
            foreach (var world in _worlds) world.Planner.Solve(world.Problem, Math.Max(0, CountsFor(world.Problem) - 1));
        }
        else
        {
            var planner = Next();
            planner.Solve(problem with { Laps = Math.Max(0, laps) }, CountsFor(problem with { Laps = laps }), laps - (input.Lengths.Min(length => length.Laps) - input.Lap));
            _worlds = [.. input.Lengths.Select(length => new World(planner, problem, Math.Max(0, length.Laps - input.Lap), length.Chance))];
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
        var (range, home, full, fill) = (float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, 0f);
        foreach (var (supply, rate) in Supplies())
        {
            var use = supply.PerLap * (1 - save);
            (range, home) = (Math.Min(range, AtTheLine(supply, supply.Reserve) / use), Math.Min(home, AtTheLine(supply, KeptToTheFlag(supply)) / use));
            (full, fill) = (Math.Min(full, (supply.Capacity - supply.Reserve) / use), Math.Max(fill, use / rate));
        }
        if (_in.Lengths[0].Laps - _in.Lap <= (int)(home + Hair)) range = home;
        var second = _in.Pace / 95;
        var underYellow = CheaperUnderYellow * (_in.Drive + _in.Extra + 30);
        // A tank that holds more than the race needs is as good as one that holds just that.
        var most = Math.Clamp(_in.Lengths.Max(length => length.Laps) - _in.Lap + 1, 1, FullestTank);
        var unit = new StintProblem
        {
            Laps = Math.Max(0, _in.Lengths[0].Laps - _in.Lap), Range = (int)Math.Clamp(range + Hair, 0, most), Full = (int)Math.Clamp(full + Hair, 1, most),
            Age = Math.Max(0, _in.TyreAge) + 1, Life = Life(_in.TyreLife, _in.TyreAge + 1), NewLife = Life(_in.NewTyreLife, 0),
            Lane = _in.Drive + _in.Extra + _in.Late + _in.Crew.FuelHose, FillLap = fill, FourTyres = _in.Crew.FourTyres, Together = _in.Crew.TyresBesideFuel,
            Fade = _in.Fade, Weight = LitreOnBoard * second * _in.Fuel.PerLap, Warming = _in.Pace * ColdTyres,
            Waiting = (_in.Yellows * _in.Pace / 3600 * underYellow) + (_in.IsChanging ? ChangingTrack : 0), WaitingMost = (_in.Yellows > 0 ? underYellow : 0) + (_in.IsChanging ? ChangingMost : 0),
        };
        if (_in.Sets == 0) unit = unit with { FourTyres = 1000 };
        if (float.IsNaN(_in.Gain)) return unit;
        // Nobody can look far ahead: the trend of now counts for ten laps, then it stays as it is.
        var other = new float[11];
        for (var lap = 0; lap < other.Length; lap++) other[lap] = -Math.Clamp(_in.Gain + (_in.GainTrend * (lap + 1)), -0.3f * _in.Pace, 0.15f * _in.Pace);
        return unit with { OnOther = other };

        static int Life(float left, int age) => float.IsNaN(left) ? int.MaxValue : age + (int)Math.Clamp(left, 0, 1000);
    }

    /// <summary>What is used up, and how much of it per second the crew fills in.</summary>
    private IEnumerable<(Supply Supply, float Rate)> Supplies()
    {
        yield return (_in.Fuel, Math.Max(0.1f, _in.Crew.LitresPerSecond));
        if (_in.HasEnergy) yield return (_in.Energy, Math.Max(0.1f, _in.Crew.EnergyPerSecond * 100));
    }

    /// <summary>What can still be used at the next line when so much has to stay in the tank, never below 0.</summary>
    private float AtTheLine(in Supply supply, float kept) => Math.Max(0, supply.Level - kept - (supply.PerLap * (1 - _in.Share)));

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
        const float wetInTheDry = 0.115f, wetInTheRain = 0.12f, dryInTheRain = 0.27f, perLap = 0.05f;
        var (dry, wet) = (new float[laps + 1], new float[laps + 1]);
        for (var lap = 0; lap <= laps; lap++)
        {
            var rained = lap + 1 - from;
            (dry[lap], wet[lap]) = rained > 0 ? (Math.Min(dryInTheRain, perLap * rained) * _in.Pace, wetInTheRain * _in.Pace) : (0, wetInTheDry * _in.Pace);
        }
        var onWets = TyreMark.KindOf(_in.Tyre) == TyreKind.Wet;
        return problem with { Laps = laps, OnMine = onWets ? wet : dry, OnOther = onWets ? dry : wet };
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
                if (Make(worlds, count, first, save) is { } idea) ideas.Add(idea);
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
            var found = first >= laps ? 0 : planner.Best(count, first, laps, _buffer, exact);
            if (found < 0 && i == 0) return null;
            // A lap more can cost a stop more.
            if (found < 0) found = planner.Best(count + 1, first, laps, _buffer, exact);
            stops[i] = _buffer[..Math.Max(0, found)];
            cost += chance * (problem.CostOf(stops[i], laps) + SavingSeconds(save, laps));
        }
        var bare = cost;
        cost += TrafficAfter(stops[0].Length, first);
        if (first is 0 or 1) cost -= YellowGain;
        return new Idea(worlds, stops, stops[0].Length == 0 ? -1 : stops[0][0].After, save, bare, cost);
    }

    private float SavingSeconds(float save, int laps) => laps * SavingCost * save * save * _in.SavingPrice * _in.Pace / 95;

    /// <summary>Under a full-course yellow the field crawls: whoever stops now loses only half as much.</summary>
    private float YellowGain => _in.Yellow ? CheaperUnderYellow * (_in.Drive + _in.Extra + 30) : 0;

    private static Idea? Cheapest(IEnumerable<Idea> ideas) => ideas.MinBy(idea => idea.Cost);

    /// <summary>The same idea: as many stops, on the same kinds of tyres. On which lap is a detail.</summary>
    private static bool IsSame(Idea one, Idea other) => one.Likely.Length == other.Likely.Length && KindsOn(one).SequenceEqual(KindsOn(other));

    /// <summary>In a race of a day the number of stops is no idea of its own: it follows from the stints.</summary>
    private bool HasAsMany(Idea idea, int stops) => idea.Likely.Length == stops || (!_worlds[0].Planner.Counted && idea.Likely.Length > 0 && stops > 0);

    private static int[] KindsOn(Idea idea)
    {
        var (kinds, kind) = (new int[idea.Likely.Length], 0);
        for (var i = 0; i < kinds.Length; i++) kinds[i] = kind = idea.Likely[i].Tyres < 0 ? kind : idea.Likely[i].Tyres;
        return kinds;
    }

    /// <summary>
    /// How much less has to be used per lap to get along with one stop less, or without the one that only a longer race would need.
    /// </summary>
    /// <param name="share">Share to save for one stop less in the likeliest race; NaN when there is none to save.</param>
    private Idea? SavingIdea(List<Idea> normal, out float share)
    {
        share = _fewest > 0 ? ShareFor(_fewest - 1, _worlds[0].Laps) : float.NaN;
        if (normal.Count == 0 || _in.Rain.Chance > 0.1f) return null;
        Idea? best = null;
        foreach (var laps in _worlds.Select(world => world.Laps).Distinct())
        {
            var stops = Math.Max(0, _fewest - 1);
            var save = ShareFor(_fewest == 0 ? 0 : stops, laps);
            if (save is not (> 0 and <= MostSaving) || (_fewest == 0 && laps <= _worlds[0].Laps)) continue;
            var problem = ProblemOf(save) with { Laps = _worlds.Max(world => world.Laps) };
            var planner = Next();
            planner.Solve(problem, CountsFor(problem), problem.Laps - _worlds.Min(world => world.Laps));
            World[] worlds = [.. _worlds.Select(world => world with { Planner = planner, Problem = problem })];
            var ideas = Ideas(worlds, save);
            if (Cheapest(ideas) is { } idea && (best is null || idea.Cost < best.Cost)) (best, _saved) = (idea, ideas);
        }
        return best;
    }

    /// <summary>Share of the use per lap that has to be saved to drive so many laps with so many full tanks more.</summary>
    private float ShareFor(int stops, int laps)
    {
        var most = float.NegativeInfinity;
        foreach (var (supply, _) in Supplies()) most = Math.Max(most, 1 - ((AtTheLine(supply, stops == 0 ? KeptToTheFlag(supply) : supply.Reserve) + (stops * (supply.Capacity - supply.Reserve))) / (laps * supply.PerLap)));
        return laps > 0 ? most + (Hair / 2 / laps) : float.NaN;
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
    /// old one cannot be done any more: advice that changes from lap to lap is none.
    /// </summary>
    private Idea StandBy(Idea best, List<Idea> normal, Idea? saving)
    {
        if (_in.Standing is not { } standing) return best;
        // A lap that is just out of reach for the tank: the same idea on the next possible one is no other plan. When he has stayed out on it, the best of the laps that are left counts.
        var first = standing.Length == 0 ? -1 : standing[0].Lap - _in.Lap;
        var same = (_in.StandingSave > 0 && saving is not null ? _saved : normal).Where(idea => HasAsMany(idea, standing.Length));
        var old = standing.Length > 0 && first < 0 ? Cheapest(same) : same.MinBy(idea => Math.Abs(idea.First - first));
        if (old is null || !(old.Cost < 1e6f)) return best;
        if (old.Cost - best.Cost > WorthChanging && Better(Sample(best), Sample(old)) >= SureEnough) return best;
        // New tyres or not is often the same to a tenth of a second. What was said stays.
        if (standing.Length == 0 || TyresOf(standing[0]) is var tyres && old.Likely[0].Tyres == tyres) return old;
        return Make(old.Worlds, old.Likely.Length, old.First, old.Save, (old.Likely[0].Range, tyres)) is { } kept && kept.Cost - old.Cost < WorthChanging ? kept : old;
    }

    /// <summary>What an earlier plan said about the tyres at a stop, as the planner says it.</summary>
    private int TyresOf(in PlannedStop stop) => stop.Tyres == TyreMark.Unknown ? -1 : TyreMark.KindOf(stop.Tyres) == TyreMark.KindOf(_in.Tyre) || _worlds[0].Problem.OnOther is null ? 0 : 1;

    // ---- luck ----

    /// <summary>What the plan costs in each of the races that might come.</summary>
    private float[] Sample(Idea idea)
    {
        var costs = new float[Draws];
        var (second, traffic) = (_in.Pace / 95, TrafficAfter(idea.Likely.Length, idea.First));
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
            costs[i] += traffic * Math.Max(0, 1 + (0.5f * luck.Traffic));
            if (idea.First is 0 or 1) costs[i] -= YellowGain;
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
