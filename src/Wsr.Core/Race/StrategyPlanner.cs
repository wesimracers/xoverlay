namespace Wsr.Core.Race;

/// <summary>A stop in a plan, counted from now.</summary>
/// <param name="After">Laps to drive before it, not counting the running one: 0 = at the end of this lap.</param>
/// <param name="Range">Laps the car can do afterwards.</param>
/// <param name="Tyres">-1 = keep them, 0 = a new set of the kind fitted now, 1 = the other kind.</param>
internal readonly record struct Stop(int After, int Range, int Tyres);

/// <summary>
/// The rest of the player's race from the next line on. Seconds, compared with a lap on new tyres and an empty tank; laps where
/// it says laps. Fuel is counted in laps, too: of fuel and virtual energy the scarcer one.
/// </summary>
internal sealed record StintProblem
{
    /// <summary>Laps to drive after the running one.</summary>
    public int Laps { get; init; }
    /// <summary>Laps the car can do from the next line on without a stop, and with a full tank.</summary>
    public int Range { get; init; }
    public int Full { get; init; }
    /// <summary>Laps on the tyres at the next line, and laps after which this set and a new one cost real time.</summary>
    public int Age { get; init; }
    public int Life { get; init; } = int.MaxValue;
    public int NewLife { get; init; } = int.MaxValue;
    /// <summary>What every stop costs before any work is done.</summary>
    public float Lane { get; init; }
    /// <summary>Filling the use of one lap, and changing four tyres. Together = the crew does both at once.</summary>
    public float FillLap { get; init; }
    public float FourTyres { get; init; }
    public bool Together { get; init; }
    /// <summary>There is a new set of the kind fitted now, and one of the other kind.</summary>
    public (bool Mine, bool Other) Sets { get; init; } = (true, true);
    /// <summary>What one more lap of age costs per lap, and what carrying the fuel for one more lap costs.</summary>
    public float Fade { get; init; }
    public float Weight { get; init; }
    /// <summary>The first full lap on new tyres.</summary>
    public float Warming { get; init; }
    /// <summary>What a lap on the fitted kind and on the other kind of tyre costs more than on the better one, lap by lap; the last one holds for the rest. Null when there is no question.</summary>
    public float[]? OnMine { get; init; }
    public float[]? OnOther { get; init; }
    /// <summary>Chance per lap of a full-course yellow, and whether a lap later it may be clear which tyres are the right ones: whoever still has his first stop ahead wins then.</summary>
    public float Yellows { get; init; }
    public bool IsChanging { get; init; }

    /// <summary>
    /// Laps that are worked out one by one. In a race of a day nobody knows today how it fits at its end, so behind them there are no whole
    /// stops to win or lose: one best stint follows the other.
    /// </summary>
    public const int Horizon = 300;

    /// <summary>Share of its price that a stop is cheaper while the field crawls behind the safety car.</summary>
    public const float CheaperUnderYellow = 0.55f;
    /// <summary>A tyre past its life costs a second at once and then more with every lap.</summary>
    private const float WornOut = 1, WornMore = 0.15f, WornMost = 4;
    /// <summary>Seconds that waiting one lap is worth in changing weather, and at most: the right tyres at once save a whole stop.</summary>
    private const float Clearing = 1.5f, ClearingMost = 10;

    /// <summary>What the age of the tyres costs on one lap.</summary>
    public float AgeCost(int age, bool isNew)
    {
        var worn = age - (isNew ? NewLife : Life);
        return (Fade * age) + (worn > 0 ? Math.Min(WornOut + (WornMore * worn), WornMost) : 0) + (isNew && age == 1 ? Warming : 0);
    }

    /// <summary>What the fuel on board and the kind of tyre cost on one lap.</summary>
    public float LoadCost(int lap, int range, int kind) => (Weight * (range - 0.5f)) + ((kind == 0 ? OnMine : OnOther) is { Length: > 0 } extra ? extra[Math.Min(lap, extra.Length - 1)] : 0);

    public float StopCost(int fill, bool tyres)
    {
        var (fuel, change) = (fill * FillLap, tyres ? FourTyres : 0);
        return Lane + (Together ? Math.Max(fuel, change) : fuel + change);
    }

    /// <summary>What it is worth to have a stop of this price still ahead for so many laps. Never as much as the stop: who needs none does not win by planning one.</summary>
    private float Waiting(int laps, float stop) =>
        (CheaperUnderYellow * stop * (1 - MathF.Exp(-laps * Yellows))) + (IsChanging ? ClearingMost * (1 - MathF.Exp(-laps * Clearing / ClearingMost)) : 0);

    /// <summary>The stint that costs least per lap when one follows the other, and what a lap of it costs on average, its stop included.</summary>
    public (int Laps, float PerLap) BestStint()
    {
        var (best, least, tyres) = (1, float.PositiveInfinity, 0f);
        for (var laps = 1; laps <= Full; laps++)
        {
            tyres += AgeCost(laps - 1, true);
            var perLap = (StopCost(laps, true) + tyres + (Weight * laps * laps / 2)) / laps;
            if (perLap < least) (best, least) = (laps, perLap);
        }
        return (best, least);
    }

    /// <summary>
    /// What tank and tyres are still good for at the horizon, with so many laps to come behind it: he drives on as long as a lap costs less than
    /// one of a new stint does on average. Gives the laps until the next stop, and the seconds won.
    /// </summary>
    public (int Laps, float Cost) AtTheHorizon(int range, int age, int rest, float perLap)
    {
        var (laps, least, cost) = (0, 0f, 0f);
        for (var lap = 0; lap < Math.Min(range, rest); lap++)
        {
            cost += AgeCost(age + lap, true) + (Weight * (range - lap - 0.5f)) - perLap;
            if (cost < least) (laps, least) = (lap + 1, cost);
        }
        return (laps, least);
    }

    /// <summary>What <see cref="CostOf"/> adds up on the road, taken apart: for somebody who wants to know why one plan is dearer than another.</summary>
    public (float OldTyres, float Weight) OldTyresAndWeight(ReadOnlySpan<Stop> stops, int laps)
    {
        var (old, weight, range, age, isNew, next) = (0f, 0f, Range, Age, false, 0);
        for (var lap = 0; lap < Math.Min(laps, Horizon); lap++)
        {
            for (; next < stops.Length && stops[next].After == lap; next++)
            {
                range = Math.Max(range, stops[next].Range);
                if (stops[next].Tyres >= 0) (age, isNew) = (0, true);
            }
            if (range == 0) break;
            (old, weight) = (old + AgeCost(age, isNew), weight + (Weight * (range - 0.5f)));
            (range, age) = (range - 1, age + 1);
        }
        return (old, weight);
    }

    /// <summary>Seconds of the whole plan; infinite when the tank runs dry on the way.</summary>
    public float CostOf(ReadOnlySpan<Stop> stops, int laps)
    {
        var (cost, range, age, isNew, kind, next, seen) = (0f, Range, Age, false, 0, 0, Math.Min(laps, Horizon));
        for (var lap = 0; lap < seen; lap++)
        {
            while (next < stops.Length && stops[next].After == lap)
            {
                var stop = stops[next++];
                var seconds = StopCost(Math.Max(0, stop.Range - range), stop.Tyres >= 0);
                cost += next == 1 ? seconds - Waiting(lap, seconds) : seconds;
                range = Math.Max(range, stop.Range);
                if (stop.Tyres >= 0) (age, isNew, kind) = (0, true, stop.Tyres);
            }
            if (range == 0) return float.PositiveInfinity;
            cost += AgeCost(age, isNew) + LoadCost(lap, range, kind);
            (range, age) = (range - 1, age + 1);
        }
        return laps > seen ? cost + AtTheHorizon(range, age, laps - seen, BestStint().PerLap).Cost : cost;
    }
}

/// <summary>
/// Finds the best stops exactly: it works backwards from the flag through every possible state of tank and tyres. For each number
/// of stops it keeps the best way, so that plans with one stop more or less can be compared. The buffers are kept: one planner
/// belongs to one thread.
/// </summary>
internal sealed class StrategyPlanner
{
    /// <summary>Plans with a fixed number of stops are worked out up to this many; in longer races only the best one.</summary>
    public const int MostCounted = 5;
    private const int OldestTyre = 90;
    private const ushort StopNow = 1 << 15;
    /// <summary>Seconds from every state to the flag: when the next lap is driven without a stop, one lap later, and when the better of both is done.</summary>
    private float[] _drive = [], _next = [], _now = [];
    /// <summary>What a lap costs on a new set and on that of now, by age.</summary>
    private readonly float[] _new = new float[OldestTyre + 1], _old = new float[OldestTyre + 1];
    /// <summary>
    /// For every lap and state the best stop: laps to fill up to (10 bits), 1 + kind of tyre (2 bits), and whether it is better than driving on.
    /// It has room only for the ages that tyres can have on that lap, and Starts says where a lap begins.
    /// </summary>
    private ushort[] _what = [];
    private readonly int[] _starts = new int[StintProblem.Horizon + 1];
    private StintProblem _problem = new();
    private int _laps, _shorter, _full, _ages, _kinds, _counts;
    private (int Laps, float PerLap) _stint;

    /// <summary>Every number of stops has its own best way.</summary>
    public bool Counted { get; private set; }

    /// <param name="counts">Looks for the best way with 0 to so many stops, each for itself; 0 = any number.</param>
    /// <param name="shorter">The race may also be up to so many laps shorter: <see cref="Best"/> can be asked for that too. What a kind of tyre costs lap by lap is then as many laps off.</param>
    public void Solve(StintProblem problem, int counts, int shorter = 0)
    {
        (_problem, _shorter, _laps) = (problem, shorter, Math.Min(problem.Laps, StintProblem.Horizon));
        _full = Math.Max(1, Math.Max(problem.Full, problem.Range));
        _ages = Math.Min(problem.Age + _laps, OldestTyre) + 1;
        _kinds = problem.OnOther is null ? 1 : 2;
        (Counted, _counts, _stint) = (counts > 0, Math.Max(1, counts + 1), problem.BestStint());
        var size = At(_counts, 0, 0);
        if (_now.Length < size) (_drive, _next, _now) = (new float[size], new float[size], new float[size]);
        for (var lap = 0; lap < _laps; lap++) _starts[lap + 1] = _starts[lap] + (Row(_counts, 0, 0) * AgesAt(lap).Width);
        if (_what.Length < _starts[_laps]) _what = new ushort[_starts[_laps]];
        for (var age = 0; age < _ages; age++) (_new[age], _old[age]) = (problem.AgeCost(age, true), problem.AgeCost(age, false));
        AtTheEnd();
        for (var lap = _laps - 1; lap >= 0; lap--)
        {
            (_next, _now) = (_now, _next);
            Drive(lap);
            Decide(lap);
        }
    }

    private int Row(int count, int kind, int range) => (((count * _kinds) + kind) * (_full + 1)) + range;

    private int At(int count, int kind, int range) => Row(count, kind, range) * _ages;

    private void AtTheEnd()
    {
        // A stop that was not needed makes another plan.
        _now.AsSpan(At(1, 0, 0), At(_counts, 0, 0) - At(1, 0, 0)).Fill(float.PositiveInfinity);
        for (var kind = 0; kind < _kinds; kind++)
            for (var range = 0; range <= _full; range++)
                for (var age = 0; age < _ages; age++) _now[At(0, kind, range) + age] = _problem.AtTheHorizon(range, age, _problem.Laps - _laps, _stint.PerLap).Cost;
    }

    /// <summary>
    /// The ages tyres can have before this lap. A set fitted since now is no older than the laps since then: 0 to Young - 1. The set of
    /// now has one age, or a few when the race may be shorter: From to End - 1. Width = how many ages these are.
    /// </summary>
    private (int Young, int From, int End, int Width) AgesAt(int lap)
    {
        var (young, mine) = (Math.Min(lap + 1, _ages), Math.Min(_problem.Age + lap, _ages - 1));
        var (from, end) = (Math.Max(young, mine - _shorter), Math.Max(young, mine + 1));
        return (young, from, end, young + end - from);
    }

    /// <summary>With less in the tank than this the flag is out of reach with so many stops, whatever is done.</summary>
    private int LeastRange(int lap, int count) => Counted ? Math.Clamp(_laps - lap - (count * _full), 0, _full + 1) : 0;

    /// <summary>The cost of driving one more lap from every state and going on in the best way from there.</summary>
    private void Drive(int lap)
    {
        var (young, mine, end, _) = AgesAt(lap);
        for (var count = 0; count < _counts; count++)
        {
            var least = Math.Max(1, LeastRange(lap, count));
            for (var kind = 0; kind < _kinds; kind++)
            {
                _drive.AsSpan(At(count, kind, 0), least * _ages).Fill(float.PositiveInfinity);
                for (var range = least; range <= _full; range++)
                {
                    var to = _drive.AsSpan(At(count, kind, range), _ages);
                    var from = _next.AsSpan(At(count, kind, range - 1), _ages);
                    var load = _problem.LoadCost(lap, range, kind);
                    for (var age = 0; age < young; age++) to[age] = load + _new[age] + from[Math.Min(age + 1, _ages - 1)];
                    for (var age = mine; age < end; age++) to[age] = load + _old[age] + from[Math.Min(age + 1, _ages - 1)];
                }
            }
        }
    }

    /// <summary>Drive on or stop? For every level of the tank and tyres of every age.</summary>
    private void Decide(int lap)
    {
        var what = _what.AsSpan(_starts[lap], _starts[lap + 1] - _starts[lap]);
        var (young, mine, end, width) = AgesAt(lap);
        Span<float> fresh = stackalloc float[_full + 1], best = stackalloc float[_ages];
        Span<ushort> how = stackalloc ushort[_full + 1], to = stackalloc ushort[_ages];
        for (var count = 0; count < _counts; count++)
        {
            var after = Counted ? count - 1 : count;
            if (after < 0)
            {
                _drive.AsSpan(0, At(1, 0, 0)).CopyTo(_now);
                what[..(Row(1, 0, 0) * width)].Clear();
                continue;
            }
            NewTyres(after, fresh, how);
            var least = LeastRange(lap, count);
            for (var kind = 0; kind < _kinds; kind++)
            {
                _now.AsSpan(At(count, kind, 0), least * _ages).Fill(float.PositiveInfinity);
                what.Slice(Row(count, kind, 0) * width, least * width).Clear();
                best.Fill(float.PositiveInfinity);
                to.Clear();
                // Keeping the tyres: from the full tank downwards, the best amount so far stays the best one.
                for (var range = _full; range >= least; range--)
                {
                    var (at, slot, filled) = (At(count, kind, range), Row(count, kind, range) * width, range * _problem.FillLap);
                    var drive = _drive.AsSpan(at, _ages);
                    var kept = _drive.AsSpan(At(after, kind, range), _ages);
                    for (var age = 0; age < end; age = age + 1 == young ? mine : age + 1)
                    {
                        var (stop, act) = (best[age] - filled + _problem.Lane, to[age]);
                        if (fresh[range] < stop) (stop, act) = (fresh[range], how[range]);
                        var stops = stop < drive[age];
                        _now[at + age] = stops ? stop : drive[age];
                        what[slot++] = stops ? (ushort)(act | StopNow) : act;
                        if (kept[age] + filled < best[age]) (best[age], to[age]) = (kept[age] + filled, (ushort)range);
                    }
                }
            }
        }
    }

    /// <summary>For every level of the tank: the best stop with a new set, how much to fill and which kind.</summary>
    private void NewTyres(int after, Span<float> cost, Span<ushort> how)
    {
        cost.Fill(float.PositiveInfinity);
        how.Clear();
        for (var kind = 0; kind < _kinds; kind++)
        {
            if (!(kind == 0 ? _problem.Sets.Mine : _problem.Sets.Other)) continue;
            for (var range = 0; range <= _full; range++)
            {
                for (var filled = Math.Max(1, range); filled <= _full; filled++)
                {
                    var one = _problem.StopCost(filled - range, true) + _drive[At(after, kind, filled)];
                    if (one < cost[range]) (cost[range], how[range]) = (one, (ushort)(filled | ((kind + 1) << 10)));
                }
            }
        }
    }

    /// <summary>
    /// The best stops, exactly so many of them (when they were counted). Gives back how many it has written, -1 when it cannot be done.
    /// </summary>
    /// <param name="first">Laps before the first stop, -1 = where it fits best.</param>
    /// <param name="laps">Laps of the race, at most <c>shorter</c> fewer than were solved.</param>
    /// <param name="exact">What to do at the first stop, null = the best.</param>
    public int Best(int count, int first, int laps, Span<Stop> stops, (int Range, int Tyres)? exact = null)
    {
        var all = laps;
        laps = Math.Min(laps, _laps);
        var (kind, range, age, written) = (0, Math.Min(_problem.Range, _full), Math.Min(_problem.Age, _ages - 1), 0);
        if (!Counted) count = 0;
        else if (count >= _counts) return -1;
        for (var lap = 0; lap < laps; lap++)
        {
            var solved = _laps - laps + lap;
            var (young, from, _, width) = AgesAt(solved);
            var what = _what[_starts[solved] + (Row(count, kind, range) * width) + (age < young ? age : young + age - from)];
            if (first < 0 || written > 0 ? (what & StopNow) != 0 : lap == first)
            {
                var (filled, tyres) = (what & 1023, (what >> 10 & 3) - 1);
                if (exact is { } wanted && written == 0) (filled, tyres) = (Math.Clamp(wanted.Range, Math.Max(1, range), _full), Math.Min(wanted.Tyres, _kinds - 1));
                if (filled == 0 || written == stops.Length || (Counted && --count < 0)) return -1;
                stops[written++] = new Stop(lap, filled, tyres);
                range = filled;
                if (tyres >= 0) (age, kind) = (0, tyres);
            }
            if (range == 0) return -1;
            (range, age) = (range - 1, Math.Min(age + 1, _ages - 1));
        }
        for (var lap = laps + _problem.AtTheHorizon(range, age, all - laps, _stint.PerLap).Laps; lap < all; lap += _stint.Laps)
        {
            if (written == stops.Length) return -1;
            stops[written++] = new Stop(lap, Math.Min(_stint.Laps, all - lap), 0);
        }
        return (first >= 0 && written == 0) || (Counted && count > 0) ? -1 : written;
    }
}
