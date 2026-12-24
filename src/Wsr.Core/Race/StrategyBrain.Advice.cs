using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>From plans in laps to what the driver gets to know: litres, windows, choices that close, what would change the plan.</summary>
internal sealed partial class StrategyBrain
{
    /// <summary>Doors are shown so many laps before they close, and only when they are worth so many seconds.</summary>
    private const int DoorsFrom = 15;
    private const float DoorsWorth = 5;
    /// <summary>Seconds a second plan may cost to be agreed on before the race.</summary>
    private const float WorthAgreeing = 15;

    /// <param name="own">What the driver has named himself for the first stop.</param>
    private StopOption OptionOf(Idea idea, PlanQuestion? own = null)
    {
        var stops = new PlannedStop[idea.Likely.Length];
        var (fuel, energy) = (new Tank(_in.Fuel, idea.Save, _in.Share), new Tank(_in.Energy, idea.Save, _in.Share));
        var laps = _in.Lengths.Max(length => length.Laps) - _in.Lap;
        for (var i = 0; i < stops.Length; i++)
        {
            var (stop, isLast) = (idea.Likely[i], i == stops.Length - 1);
            var litres = fuel.Fill(stop, isLast, laps, i == 0 ? own?.Fuel : null);
            var percent = _in.HasEnergy ? energy.Fill(stop, isLast, laps, i == 0 ? own?.Energy : null) : float.NaN;
            var until = isLast ? _worlds[0].Laps : idea.Likely[i + 1].After;
            stops[i] = new PlannedStop(_in.Lap + stop.After, litres, percent, stop.Tyres == 0 && WillBeDry(stop.After, until) ? _in.Dry : MarkOf(stop.Tyres));
        }
        return new StopOption { Stops = stops, Save = idea.Save * (EnergyIsScarcer ? _in.Energy.PerLap : _in.Fuel.PerLap) };
    }

    /// <summary>Laps the car can do after a stop with the amount the driver has named, null when he leaves it to us.</summary>
    private int? RangeAfter(PlanQuestion question, int first)
    {
        var range = float.PositiveInfinity;
        if (question.Fuel is { } litres) range = After(_in.Fuel, litres);
        if (_in.HasEnergy && question.Energy is { } percent) range = Math.Min(range, After(_in.Energy, percent));
        return float.IsFinite(range) ? (int)(range + Hair) : null;

        float After(in Supply supply, float added) => Math.Min(supply.Capacity - supply.Reserve, Math.Max(0, AtTheLine(supply, supply.Reserve) - (first * supply.PerLap)) + added) / supply.PerLap;
    }

    private bool EnergyIsScarcer => _in.HasEnergy && _in.Energy.Level / _in.Energy.PerLap < _in.Fuel.Level / _in.Fuel.PerLap;

    private char MarkOf(int tyres) => tyres < 0 ? TyreMark.Unknown : (TyreMark.KindOf(_in.Tyre) == TyreKind.Wet) == (tyres == 0) ? _in.Wet : _in.Dry;

    /// <summary>
    /// A stop has to be made anyway, the track dries, and nobody has tried dry tyres yet. Will they be the quicker ones over the stint that
    /// begins there? At half wet both are the same; a step of the game takes about ten minutes.
    /// </summary>
    private bool WillBeDry(int from, int until)
    {
        const float step = 600, halfWet = 3, perStep = 0.07f, most = 0.11f, worthIt = 5;
        if (!_in.IsDrying || _in.Wetness == 0 || !float.IsNaN(_in.Gain) || TyreMark.KindOf(_in.Tyre) != TyreKind.Wet) return false;
        var won = 0f;
        for (var lap = from + 1; lap <= until; lap++) won += Math.Min(most, (halfWet - _in.Wetness + (lap * _in.Pace / step)) * perStep) * _in.Pace;
        return won > worthIt;
    }

    /// <summary>Follows fuel or energy through the plan.</summary>
    private struct Tank(Supply supply, float save, float share)
    {
        private readonly float _use = supply.PerLap * (1 - save);
        private float _level = supply.Level + (supply.PerLap * (1 - save) * share), _filled;
        private int _driven = -1;

        /// <summary>
        /// What to add at this stop: up to the brim when not even one lap more would fit, else what the stint takes. Beside energy that ends
        /// first a full tank would only be weight. At the last stop it is what the longest race that is still likely may need.
        /// </summary>
        public float Fill(in Stop stop, bool isLast, int laps, float? named)
        {
            _level = Math.Max(0, _level - (_use * (stop.After - _driven)));
            _driven = stop.After;
            var room = Math.Max(0, supply.Capacity - _level);
            var wanted = ((stop.Range + 1) * _use) + supply.Reserve > supply.Capacity ? room : (stop.Range * _use) + supply.Reserve - _level;
            if (isLast && supply.Need > 0) wanted = Math.Max(wanted, supply.Need - _filled - ((supply.PerLap - _use) * laps));
            var add = Math.Clamp(named is >= 0 and var his ? his : wanted, 0, room);
            (_level, _filled) = (_level + add, _filled + add);
            return add;
        }
    }

    /// <summary>All laps on which the first stop costs nearly the same, traffic aside, and the one of the plan.</summary>
    private (int First, int Last) WindowOf(Idea plan, List<Idea> normal)
    {
        if (plan.First < 0) return (0, 0);
        var same = (plan.Save > 0 ? _saved : normal).FindAll(idea => HasAsMany(idea, plan.Likely.Length));
        var best = same.MinBy(idea => idea.Bare) ?? plan;
        var (first, last) = (best.First, best.First);
        while (IsAsGood(first - 1)) first--;
        while (IsAsGood(last + 1)) last++;
        return (_in.Lap + Math.Min(first, plan.First), _in.Lap + Math.Max(last, plan.First));

        bool IsAsGood(int after) => same.Exists(idea => idea.First == after && idea.Bare < best.Bare + AsGood);
    }

    /// <summary>What every stop costs.</summary>
    private static float[] SecondsOf(Idea plan)
    {
        var (seconds, range, driven) = (new float[plan.Likely.Length], plan.Worlds[0].Problem.Range, 0);
        for (var i = 0; i < seconds.Length; i++)
        {
            var stop = plan.Likely[i];
            range -= stop.After - driven;
            seconds[i] = plan.Worlds[0].Problem.StopCost(Math.Max(0, stop.Range - range), stop.Tyres >= 0);
            (range, driven) = (stop.Range, stop.After);
        }
        return seconds;
    }

    private float FillSeconds(in PlannedStop stop) =>
        Math.Max(stop.Fuel > 0 ? _in.Crew.FuelHose + (stop.Fuel / _in.Crew.LitresPerSecond) : 0, stop.Energy > 0 ? _in.Crew.EnergyHose + (stop.Energy / 100 / _in.Crew.EnergyPerSecond) : 0);

    private int FreeTyresAt(StopOption plan)
    {
        if (plan.Stops.Count == 0 || !_in.Crew.TyresBesideFuel) return 0;
        var filling = FillSeconds(plan.Stops[0]);
        return filling >= _in.Crew.FourTyres ? 4 : filling >= _in.Crew.TwoTyres ? 2 : 0;
    }

    /// <summary>The price of a litre: a whole stop when saving can avoid one, else the time it takes to fill it, and nothing when the tyres take longer anyway.</summary>
    /// <param name="share">What would have to be saved per lap for one stop less.</param>
    private float LitreWorthOf(Idea plan, float share)
    {
        var (problem, laps) = (_worlds[0].Problem, _worlds[0].Laps);
        var saved = plan.Save > 0 ? plan.Save : share;
        if (saved is > 0 and <= MostSaving) return problem.StopCost(1, false) / Math.Max(1, saved * _in.Fuel.PerLap * laps);
        if (plan.First < 0) return 0;
        var filling = problem.FillLap * Math.Max(0, plan.Likely[0].Range - problem.Range + plan.First);
        return problem.Together && plan.Likely[0].Tyres >= 0 && filling < problem.FourTyres ? 0 : problem.FillLap / _in.Fuel.PerLap;
    }

    // ---- what would change it ----

    private Hinge HingeOf(Idea other, Idea plan)
    {
        var waits = other.First < 0 || other.First > plan.First;
        if (waits && _in.Yellows > 0 && plan.First >= 0) return new Hinge(HingeKind.CautionWithinLaps, (other.First < 0 ? _worlds[0].Laps : other.First) + 1);
        if (waits && _in.Rain.Chance > 0.1f && plan.First >= 0) return new Hinge(HingeKind.RainWithinMinutes, MathF.Ceiling(((other.First < 0 ? _worlds[0].Laps : other.First) + 1) * _in.Pace / 60));
        if (other.Save > 0) return new Hinge(HingeKind.SaveLitresPerLap, other.Save * _in.Fuel.PerLap);
        if (!float.IsNaN(_in.Gain) && _in.GainTrend > 0 && TyreMark.KindOf(_in.Tyre) == TyreKind.Wet && _in.Gain < 0) return new Hinge(HingeKind.DryWithinMinutes, MathF.Ceiling(-_in.Gain / _in.GainTrend * _in.Pace / 60));
        // Both costs are straight lines over the fade of the tyres: where do they cross?
        var (problem, laps) = (_worlds[0].Problem, _worlds[0].Laps);
        const float step = 0.01f;
        float Slope(Idea idea) => ((problem with { Fade = problem.Fade + step }).CostOf(idea.Likely, laps) - problem.CostOf(idea.Likely, laps)) / step;
        if (plan.Save > 0) return default;
        var fade = problem.Fade + ((other.Cost - plan.Cost) / (Slope(plan) - Slope(other)));
        var lost = fade * Math.Min(problem.Full, laps);
        return fade > problem.Fade && lost < 5 ? new Hinge(HingeKind.SlowerThanSecondsPerLap, lost) : default;
    }

    private List<Door> DoorsOf(Idea plan, Idea best, Idea? saving, float share)
    {
        var doors = new List<Door>();
        var laps = _worlds[0].Laps;
        if (saving is not null && share is > 0 and <= MostSaving)
        {
            // Every lap driven as now leaves more to save on the others.
            var last = _in.Lap + (int)Math.Max(0, laps - (share * laps / MostSaving));
            doors.Add(new Door(DoorKind.SkipAStop, last, best.Cost - saving.Cost, share, -1));
        }
        if (plan.First >= 0 && plan.Likely[0].Tyres == 1 && Make(plan.Worlds, plan.Likely.Length, plan.First, plan.Save, (plan.Likely[0].Range, 0)) is { } same && same.Cost - plan.Cost > DoorsWorth && same.Cost < 1e6f)
            doors.Add(new Door(DoorKind.OtherTyres, _in.Lap + plan.First, same.Cost - plan.Cost, float.NaN, -1));
        // A stop just before the rain would have to be made twice.
        if (_in.Rain.Chance >= 0.4f && best.First >= 0 && _in.Rain.Earliest < _worlds[0].Problem.Range + 1 && best.First + 1 >= _in.Rain.Earliest - 1)
            doors.Add(new Door(DoorKind.LongerStint, _in.Lap + _worlds[0].Problem.Range, _in.Rain.Chance * _worlds[0].Problem.StopCost(1, true), float.NaN, -1));
        doors.RemoveAll(door => door.LastLap - _in.Lap > DoorsFrom || door.Worth <= DoorsWorth);
        doors.Sort(static (a, b) => a.LastLap.CompareTo(b.LastLap));
        return doors;
    }

    // ---- plan A, B and C ----

    /// <summary>
    /// Before the race: A the best, B the best with another number of stops, C with other tyres. In the race the letter stays with its
    /// idea: as many stops as agreed, those made already with the laps on which they were made. Nobody agrees on thirty stops.
    /// </summary>
    private List<(char, StopOption)> LettersOf(List<Idea> normal, Idea plan, StopOption chosen, List<StopOption> options)
    {
        var letters = new List<(char, StopOption)>();
        if (!_worlds[0].Planner.Counted) return letters;
        if (_in.IsAhead)
        {
            letters.Add(('A', chosen));
            if (options.Find(option => option.Stops.Count != chosen.Stops.Count && Math.Abs(option.Cost - chosen.Cost) <= WorthAgreeing) is { } other) letters.Add(('B', other));
            var tyres = _worlds[0].Problem.OnOther is null ? null : options.Find(option => option.Stops.Count == chosen.Stops.Count && KindsOf(option) != KindsOf(chosen));
            if (tyres is not null) letters.Add((letters.Count == 1 ? 'B' : 'C', tyres));
            return letters;
        }
        var cheapest = Math.Min(plan.Cost, options.Count > 0 ? plan.Cost - chosen.Cost : plan.Cost);
        foreach (var agreed in _in.Agreed)
        {
            var left = agreed.Kinds.Length - _in.Made.Length;
            var idea = plan.Likely.Length == left ? plan : Cheapest(normal.Concat(_saved).Where(one => one.Likely.Length == left && one.Cost < 1e6f));
            if (idea is null) continue;
            var option = idea == plan ? chosen : OptionOf(idea) with { Cost = idea.Cost - cheapest };
            letters.Add((agreed.Letter, option with { Stops = [.. _in.Made, .. option.Stops] }));
        }
        return letters;
    }

    internal static string KindsOf(StopOption option) => string.Concat(option.Stops.Select(stop => TyreMark.KindOf(stop.Tyres) switch { TyreKind.Dry => 'D', TyreKind.Wet => 'W', _ => '-' }));
}
