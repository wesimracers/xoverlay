using System.Collections.Concurrent;
using System.Collections.Frozen;
using Wsr.Core.Doctor;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Facts;

/// <summary>The facts of the fixed calls: those of the picture, but about the one car, place or event the call is about.</summary>
internal sealed partial class Blocks
{
    /// <summary>The blocks each call speaks of. The sentences in Words/Data decide it, so a new sentence gets its facts by itself.</summary>
    private static readonly ConcurrentDictionary<string, string[]> Needs = new();

    private static string[] NeedsOf(string call) => Needs.GetOrAdd(call, static call => Phrases.Find(call).Parts is { Count: > 0 } parts ? [.. parts.SelectMany(NeedsOf).Distinct()] :
        [.. Phrases.Find(call).Cases.SelectMany(part => part.Conditions.Select(condition => condition.TrimStart('!'))
                .Concat(part.Wordings.SelectMany(wording => SampleFacts.Paths(wording.Short).Concat(SampleFacts.Paths(wording.Long)))))
            .Select(path => path[..path.IndexOf('.', StringComparison.Ordinal)]).Distinct()]);

    public void For(string call, in CallSubject subject)
    {
        _told = subject.Told;
        foreach (var block in NeedsOf(call)) Write(block, call, subject);
    }

    private delegate void Writer(Blocks blocks, string block, string call, in CallSubject subject);

    /// <summary>
    /// Who writes which block for a call. "test" and "trial" are the setup lab's, "stint" is for the check on the grid, which knows it itself, and
    /// nobody can tell yet how many degrees of steering are too many ("wheel").
    /// </summary>
    private static readonly FrozenDictionary<string, Writer> Writers = new Dictionary<string, Writer>
    {
        ["session"] = static (blocks, _, call, in subject) => blocks.Session(blocks.FlagOf(call, subject)),
        ["me"] = static (blocks, _, call, in _) => blocks.MeFor(call),
        ["ahead"] = static (blocks, _, _, in _) => blocks.Ahead(),
        ["behind"] = static (blocks, _, _, in _) => blocks.Behind(),
        ["leader"] = static (blocks, _, call, in _) => blocks.LeaderFor(call),
        ["road_behind"] = static (blocks, _, _, in subject) => blocks.RoadBehind(subject),
        ["hazard"] = static (blocks, _, _, in subject) => blocks.Hazard(subject),
        ["fuel"] = static (blocks, _, call, in _) => blocks.FuelFor(call),
        ["energy"] = static (blocks, _, call, in _) => blocks.EnergyFor(call),
        ["hybrid"] = static (blocks, _, _, in _) => blocks.Hybrid(),
        ["tyres"] = static (blocks, _, _, in _) => blocks.Tyres(),
        ["stall"] = static (blocks, _, _, in _) => blocks.Stall(),
        ["stop"] = static (blocks, _, call, in _) => blocks.StopFor(call),
        ["weather"] = static (blocks, _, call, in subject) => blocks.WeatherFor(call, subject),
        ["limits"] = static (blocks, _, _, in _) => blocks.Limits(),
        ["penalty"] = static (blocks, _, call, in subject) => blocks.PenaltyFor(call, subject),
        ["damage"] = static (blocks, _, _, in _) => blocks.Damage(),
        ["health"] = static (blocks, _, _, in _) => blocks.Health(),
        ["event"] = static (blocks, _, _, in subject) => blocks.Event(subject.Event),
        ["missed"] = static (blocks, _, _, in subject) => blocks.Missed(subject.Event),
        ["goal"] = static (blocks, _, call, in _) => blocks.Goal(call),
        ["fight"] = static (blocks, _, call, in subject) => blocks.Fight(call, subject),
        ["rival"] = static (blocks, _, _, in subject) => blocks.Rival(subject.Car),
        ["saving"] = static (blocks, _, _, in _) => blocks.Saving(),
        ["door"] = static (blocks, _, call, in _) => blocks.Door(call),
        ["review"] = static (blocks, _, _, in _) => blocks.Review(),
        ["bill"] = static (blocks, _, _, in subject) => blocks.BillAfterTheFlag(subject.Car),
        ["repair"] = static (blocks, _, _, in _) => blocks.Repair(),
        ["corner"] = static (blocks, _, _, in subject) => blocks.CornerFor(subject),
        ["leaders"] = static (blocks, _, _, in _) =>
        {
            if (blocks.IsOn || (blocks.HasMe && !blocks.IsRace)) blocks.Leaders();
        },
        // They come with the block of the same name.
        ["leaders_1"] = static (_, _, _, in _) => { },
        ["leaders_2"] = static (_, _, _, in _) => { },
        ["stand"] = static (blocks, _, _, in _) => blocks.Stand(),
        ["split"] = static (blocks, _, _, in _) => blocks.Split(),
        ["switched"] = static (blocks, _, _, in _) => blocks.Switched(),
        ["switched_1"] = static (_, _, _, in _) => { },
        ["switched_2"] = static (_, _, _, in _) => { },
        [AgainstTarget] = static (blocks, _, _, in _) => blocks.WholeLap(),
        [InCorner] = static (blocks, block, _, in subject) => blocks.CornerAgainstTarget(subject, block, next: 0),
        [InCorner + "_2"] = static (blocks, block, _, in subject) => blocks.CornerAgainstTarget(subject, block, next: 1),
        ["grip"] = static (blocks, _, _, in _) => blocks.Grip(),
        ["trap"] = static (blocks, block, _, in subject) => blocks.PlaceOr(block, subject, blocks.Trap),
        ["sun"] = static (blocks, block, _, in subject) => blocks.PlaceOr(block, subject, blocks.Sun),
        ["wind"] = static (blocks, block, _, in subject) => blocks.PlaceOr(block, subject, blocks.Wind),
        ["spot"] = static (blocks, _, _, in subject) => blocks.Spot(subject),
        ["cheap"] = static (blocks, block, _, in subject) => blocks.PlaceOr(block, subject, blocks.Cheap),
        ["rule"] = static (blocks, _, _, in subject) => blocks.Rule(subject.Rule),
        ["order"] = static (blocks, _, _, in subject) => blocks.Order(subject.Order),
        ["cockpit"] = static (blocks, _, _, in _) => blocks.Cockpit(),
        ["setup"] = static (blocks, _, _, in _) => blocks.WrongSetup(),
        ["rules"] = static (blocks, _, _, in _) => blocks.PitRules(),
        ["last_race"] = static (blocks, _, _, in _) => blocks.LastRace(),
        ["habit"] = static (blocks, _, _, in _) => blocks.FirstLaps(),
        ["pit"] = static (blocks, _, call, in _) => blocks.PitOrder(call),
        ["plan"] = static (blocks, _, _, in _) => blocks.Letter(),
        ["need"] = static (blocks, _, _, in _) => blocks.StillToLearn(),
        ["lap"] = static (blocks, _, _, in subject) => blocks.LapJustEnded(subject.Lap),
        ["tip"] = static (blocks, _, _, in subject) => blocks.TipFor(subject.Lap),
        ["rhythm"] = static (blocks, _, _, in subject) => blocks.Rhythm(subject.Lap),
    }.ToFrozenDictionary();

    /// <summary>The blocks of a call that nobody here can write.</summary>
    internal static IEnumerable<string> UnknownIn(string call) => NeedsOf(call).Where(block => !Writers.ContainsKey(block));

    private void Write(string block, string call, in CallSubject subject)
    {
        // Whoever has given up is not the next car any more. "The car behind is out" is right where nobody else is there who could be meant: else he hears the number.
        if (call == "rival.retired" && block is "ahead" or "behind")
        {
            var (step, side) = block == "ahead" ? (-1, Side.Ahead) : (1, Side.Behind);
            if (subject.Event.Value == (float)side && !(SecondsToNext(step) < Alone)) Sheet.Block(block).Word("status", "out_of_the_race");
            return;
        }
        // A call about one car never speaks of another one.
        if (block is "ahead" or "behind" or "leader" && subject.Car >= 0 && HasMe && subject.Car != race.Me && !IsAt(block, subject.Car)) return;
        if (Writers.TryGetValue(block, out var write)) write(this, block, call, subject);
        // "He is in the pits" holds for the whole visit.
        if ((call is "rival.pits" or "answer.gap-ahead" or "answer.gap-behind" or "answer.gap-leader" or "answer.gaps" || call.StartsWith("answer.stops-", StringComparison.Ordinal)) && Sheet.Facts.Any(fact => fact.Path == block + ".pits" && fact.Text == "box"))
            Sheet.Drop(block + ".pits").Word("pits", "lane");
    }

    private void PenaltyFor(string call, in CallSubject subject)
    {
        // "What was that" asks for the last thing that happened, not for a penalty of an hour ago.
        if (call == "answer.what-was-that" && subject.Event.Kind != RaceEventKind.PenaltyGiven && (subject.Event.Kind != RaceEventKind.None || !HasMe || race.Status.OpenPenalties(race.Me) <= 0)) return;
        Penalty();
        if (subject.Event.Kind == RaceEventKind.PenaltyServed) Sheet.Drop("penalty.served").Word("served", "yes");
    }

    private void CornerFor(in CallSubject subject) =>
        Corner(subject.Place.Kind != PlaceKind.Unknown && race.Track.CornerAt(subject.Place.Fraction) is { } corner ? corner.Number : 0);

    /// <summary>What a few laps of practice would teach the app, the most useful first.</summary>
    public void StillToLearn()
    {
        Sheet.Block("need");
        if (!HasMe || Readiness.Of(race) is not [{ IsOpen: true } first, ..]) return;
        Sheet.Word("first", first.Word).Word("would_help_the_app_most", first.Kind switch
        {
            NeedKind.PitLane => "one drive through the pit lane, for the price of a stop", NeedKind.Fuel => "a few laps, for the fuel numbers", NeedKind.Pace => "a few clean laps, for his pace",
            NeedKind.Map => "a clean lap, for the map of the track", _ => "a practice stop at his box",
        });
    }

    private bool IsAt(string block, int car) => car == (block switch { "ahead" => Next(-1), "behind" => Next(1), _ => Leader });

    /// <summary>Seconds: farther away nobody takes a car for the one that was next to him a moment ago.</summary>
    private const float Alone = 10;

    /// <summary>Seconds to the next car of his class on this side, NaN when there is none on his lap.</summary>
    private float SecondsToNext(int step) => Next(step) is not (>= 0 and var other) ? float.NaN : (step < 0 ? _order.Gap(other, race.Me) : _order.Gap(race.Me, other)).Seconds;

    private void PlaceOr(string block, in CallSubject subject, Action find)
    {
        if (subject.Place.Kind == PlaceKind.Unknown) find();
        else Sheet.Block(block).Where("where", subject.Place);
    }

    /// <summary>Several flags can be out at once: a call is about its own, and only while that one is shown.</summary>
    private string? FlagOf(string call, in CallSubject subject)
    {
        if (call == "flag.green") return InRace && !race.Session.Neutralised && (IsNews(RaceEventKind.GreenFlag, subject) || IsNews(RaceEventKind.CautionEnded, subject)) ? "green" : null;
        if (call.StartsWith("flag.", StringComparison.Ordinal) && call[5..].Replace('-', '_') is var flag && IsShown(flag, Frame.Flags)) return flag;
        // The blue flag he asks about may be gone by now.
        return subject.Event.Kind == RaceEventKind.BlueFlag ? "blue" : null;
    }

    /// <summary>The call is about something that has just happened, so it must have.</summary>
    private bool IsNews(RaceEventKind kind, in CallSubject subject)
    {
        const double fresh = 60;
        return subject.Event.Kind == kind || (LastOf(kind, -1) is { } last && race.Now - last.Clock < fresh);
    }

    // ---- cars in the way ----

    /// <summary>One car or a group that comes from behind. Whoever does not come nearer is not on his way.</summary>
    private void RoadBehind(in CallSubject subject)
    {
        Sheet.Block("road_behind");
        foreach (ref readonly var item in race.Traffic.FasterBehind)
        {
            if (float.IsNaN(item.MeetsIn) || (subject.Car >= 0 && item.Car != subject.Car)) continue;
            Traffic(item);
            return;
        }
    }

    private void Hazard(in CallSubject subject)
    {
        Sheet.Block("hazard");
        if (subject.Place.Kind != PlaceKind.Unknown)
        {
            Sheet.Where("where", subject.Place);
            return;
        }
        foreach (ref readonly var item in race.Traffic.Hazards)
        {
            if (subject.Car >= 0 && item.Car != subject.Car) continue;
            At("where", Frame.Cars[item.Car].LapFraction);
            return;
        }
    }

    // ---- something has happened ----

    private void Event(in RaceEvent happened)
    {
        Sheet.Block("event");
        Word("what", happened.Kind == RaceEventKind.Retired ? "retired" : null);
        if (happened.Car >= 0 && happened.Car != race.Me) Identity(happened.Car, withClass: false);
        // Places and points without a name are the driver's.
        if (happened.Car != race.Me) return;
        // He counts from the place that he has heard last. When it was another way since, there is no number that he would understand.
        var gained = (int)(_told is { } told ? told - _order.PlaceOf(race.Me) : happened.Before - happened.Value);
        if (happened.Kind == RaceEventKind.PositionGained && gained > 0) Sheet.Add("gained", gained, FactKind.Places);
        if (happened.Kind == RaceEventKind.PositionLost && gained < 0) Sheet.Add("lost", -gained, FactKind.Places);
        if (happened.Kind != RaceEventKind.IncidentPoints) return;
        Put("points", happened.Value, FactKind.Points);
        At("where", happened.Fraction);
    }

    /// <summary>What went on while the driver had no time to look: since he came into the pits, or since the given event of his.</summary>
    private void Missed(in RaceEvent since)
    {
        Sheet.Block("missed");
        if (!HasMe || (since.Kind == RaceEventKind.None ? LastOf(RaceEventKind.PitEntered, race.Me) : since) is not { } from) return;
        var place = from.Kind == RaceEventKind.PitEntered || from.Car != race.Me ? float.NaN : from.Before;
        var (ahead, behind) = (Next(-1), Next(1));
        var number = BeforeOldest;
        while (race.Events.TryNext(ref number, out var next))
        {
            if (next.Clock < from.Clock) continue;
            if (float.IsNaN(place) && next.Car == race.Me && next.Kind is RaceEventKind.PositionGained or RaceEventKind.PositionLost) place = next.Before;
            if (next.Kind != RaceEventKind.PitExited || next.Before < 2) continue;
            if (next.Car == Leader && Leader != race.Me) Stopped("leader");
            else if (next.Car == ahead) Stopped("ahead");
            else if (next.Car == behind) Stopped("behind");
        }
        if (place > 0 && _order.PlaceOf(race.Me) is > 0 and var now && now != (int)place) Sheet.Add("from_place", place, FactKind.Place);

        void Stopped(string who)
        {
            foreach (var fact in Sheet.Facts) if (fact.Path == "missed." + who) return;
            Sheet.Word(who, "stopped");
        }
    }

    /// <summary>The log keeps the newest 1024 events. Its numbers go on from session to session.</summary>
    private long BeforeOldest => Math.Max(0, race.Events.LastNumber - 1024);

    /// <summary>The newest event of a kind in this session.</summary>
    private RaceEvent? LastOf(RaceEventKind kind, int car)
    {
        RaceEvent? last = null;
        var number = BeforeOldest;
        while (race.Events.TryNext(ref number, out var next))
        {
            if (next.Kind == RaceEventKind.SessionStarted) last = null;
            else if (next.Kind == kind && next.Car == car) last = next;
        }
        return last;
    }

    // ---- lap times, fuel, stops, weather for one call ----

    /// <summary>"One lap in a row" is no praise, and "last lap 1:35.2, your best is 1:35.2" says the same thing twice.</summary>
    private void MeFor(string call)
    {
        Me();
        if (!HasMe) return;
        if (call is "answer.position" or "stop.out")
        {
            // "P six in class, P six overall" says the same thing twice.
            var place = _order.PlaceOf(race.Me);
            if (race.Strategy.NetPosition == place) Sheet.Drop("me.net_place");
            if (race.Standings.PlaceInAll(race.Me) == place) Sheet.Drop("me.place_all");
        }
        const int aSeries = 3;
        if (call == "praise.clean" && CleanLaps(race.Laps[race.Me].All) < aSeries) Sheet.Drop("me.clean_laps");
        if (call == "answer.last-lap" && race.Laps[race.Me].Last <= race.Laps.BestOf(race.Me) + SameTime) Sheet.Drop("me.best_lap_time");
    }

    /// <summary>"We need a stop soon" is only true when it is.</summary>
    private const float SoonEmpty = 5;

    private void EnergyFor(string call)
    {
        Energy();
        if (call == "energy.low" && !(race.Energy.LapsLeft < SoonEmpty)) Sheet.Drop("energy.left_laps");
    }

    private void FuelFor(string call)
    {
        Fuel();
        if (call == "fuel.low" && !(race.Fuel.LapsLeft < SoonEmpty)) Sheet.Drop("fuel.left_laps");
        // "Enough fuel, go": for the last lap that is possible, and enough energy too.
        if (call == "stop.enough" && race.Fuel is { Available: true, Margin: >= 0 } && !(race.Energy.Available && !(race.Energy.Margin >= 0))) Sheet.Word("enough", "yes");
    }

    private void StopFor(string call)
    {
        // What it rests on, for "prove it".
        if (call == "box.empty" && RunsDry() is { } dry)
        {
            Sheet.Block(dry);
            Put("left", race.Scarcer.LapsLeft, FactKind.Laps, 1);
        }
        Stop();
        if (!HasRace) return;
        // "Any time" is more than one lap.
        if (call == "window.any" && race.Strategy.Window is var (first, last) && last <= first) Sheet.Drop("stop.to_lap");
    }

    private void WeatherFor(string call, in CallSubject subject)
    {
        Weather();
        if (call == "weather.declared" && (Frame.Known & KnownFacts.WetDeclared) != 0 && !Frame.Weather.DeclaredWet) Sheet.Word("declared", "dry");
        // "Slicks are faster now" is no news to whoever is on slicks.
        if (call == "tyres.switch" && HasMe && race.Weather.Crossover.Better == race.Tyres.Kind(race.Me)) Sheet.Drop("weather.faster_tyre");
        if (call == "tyres.maybe" && HasMe && race.Weather.Crossover.Better == race.Tyres.Kind(race.Me)) Sheet.Drop("weather.maybe_tyre");
        if (call == "answer.forecast" && HasSwitchForForecast && race.Weather.Forecast.Count == 0) Sheet.Word("forecast", "off");
        // Dry weather is not the end of a shower.
        if (call == "rain.stop" && !IsNews(RaceEventKind.RainStopped, subject)) Sheet.Drop("weather.rain");
        if (call == "weather.declared" && !IsNews(Frame.Weather.DeclaredWet ? RaceEventKind.DeclaredWet : RaceEventKind.DeclaredDry, subject)) Sheet.Drop("weather.declared");
    }

    // ---- rivals ----

    private void Fight(string call, in CallSubject subject)
    {
        Sheet.Block("fight");
        if (!IsOn || _order.PlaceOf(subject.Car) is not (> 0 and var his) || _order.PlaceOf(race.Me) is not (> 0 and var mine)) return;
        Yes("he_stops", race.Strategy.Plan is { Stops.Count: 0 } && race.Pits[subject.Car].Complete && race.Strategy.PlanOf(subject.Car).MustStopIn >= 0);
        Sheet.Word("he_is", Frame.Cars[subject.Car].RaceDistance < Mine.RaceDistance ? "behind" : "ahead");
        if (call is "race.yours" or "race.close")
        {
            Sheet.Add("place", Math.Min(his, mine), FactKind.Place);
            At("where", subject.Place);
            return;
        }
        if (!race.Relative.TryRow(subject.Car, out var road) || road.LapsApart == 0) return;
        Sheet.Word("laps", road.LapsApart < 0 ? "down" : "up");
        Sheet.Add("place", his, FactKind.Place);
    }

    private void Rival(int car)
    {
        Sheet.Block("rival");
        if (!IsOn || _order.PlaceOf(car) is not (> 0 and var place)) return;
        var plan = race.Strategy.PlanOf(car);
        Sheet.Add("place", place, FactKind.Place);
        Identity(car, withClass: false);
        if (plan.MustStopIn >= 0) Put("left", MathF.Max(1, MathF.Round(plan.MustStopIn)), FactKind.Laps, 0, plan.Trust);
    }

    /// <summary>The cars of his class that drive on the other kind of tyres now, the best placed first.</summary>
    internal static List<int> OnOtherTyres(RaceState race)
    {
        var cars = new List<int>();
        if (race.Standings.Mine is not { } table || race.Tyres.Kind(race.Me) is TyreKind.Unknown) return cars;
        foreach (ref readonly var row in table.Rows)
            if (race.Frame.Cars[row.Car].InWorld && race.Tyres.Kind(row.Car) is not TyreKind.Unknown and var his && his != race.Tyres.Kind(race.Me)) cars.Add(row.Car);
        return cars;
    }

    /// <summary>One or two of them by name, more as a number. Nobody is an answer too, when the game shows at least one other car's.</summary>
    private void Switched()
    {
        if (!HasMe) return;
        var cars = OnOtherTyres(race);
        if (cars.Count == 0)
        {
            foreach (ref readonly var row in race.Standings.Mine is { } table ? table.Rows : [])
                if (row.Car != race.Me && race.Tyres.Kind(row.Car) != TyreKind.Unknown && race.Tyres.Kind(row.Car) == race.Tyres.Kind(race.Me))
                {
                    Sheet.Block("switched").Word("nobody", "yes");
                    return;
                }
            return;
        }
        var tyre = TyreWord(race.Tyres.Kind(cars[0]));
        if (cars.Count > 2)
        {
            Sheet.Block("switched").Add("cars", cars.Count, FactKind.Count);
            Word("tyre", tyre);
        }
        else
            for (var i = 0; i < cars.Count; i++)
            {
                Sheet.Block($"switched_{i + 1}");
                Identity(cars[i], withClass: false);
                Word("tyre", tyre);
            }
    }

    private void Door(string call)
    {
        var kind = call == "door.skip-stop" ? DoorKind.SkipAStop : DoorKind.OtherTyres;
        foreach (var door in race.Strategy.Doors)
        {
            if (door.Kind != kind) continue;
            DoorOf(door);
            return;
        }
    }

    // ---- the last stop, repairs ----

    /// <summary>Where the newest stop has lost time, against the best quarter of the class today.</summary>
    private void Review()
    {
        Sheet.Block("review");
        if (!HasMe || race.Pits[race.Me].Stops is not [.., { DriveThrough: false } stop] || race.Info.Driver(race.Me) is not { } me) return;
        var best = race.Pits.BestDriven(me.ClassId);
        var driven = stop.LaneSeconds - stop.StandSeconds;
        if (!best.IsKnown || float.IsNaN(driven)) return;
        var waited = float.IsNaN(stop.WaitSeconds) ? 0 : stop.WaitSeconds;
        var lost = driven - best.Value + waited;
        Put("lost", Math.Max(0, lost), FactKind.Seconds, 0, best.Trust);
        // What the way to the box takes at the speed limit: the rest of what was lost was lost on the way out.
        var track = race.Info.Track;
        var needed = LapPlace.Ahead(race.Track.PitEntry, track.PitStallFraction) * track.LengthMetres / track.PitSpeedLimit;
        var (approach, exit) = (stop.ApproachSeconds - needed, driven - stop.ApproachSeconds - (best.Value - needed));
        var (part, seconds) = waited >= Math.Max(OrZero(approach), OrZero(exit)) ? ("waiting", waited) : approach >= exit ? ("approach", approach) : ("exit", exit);
        if (!(seconds >= 1) || (part != "waiting" && float.IsNaN(approach))) return;
        Sheet.Word("part", part);
        Put("part", seconds, FactKind.Seconds, 0, part == "waiting" ? Trust.Measured : best.Trust);
    }

    private void Repair()
    {
        Sheet.Block("repair");
        var player = Frame.Player;
        var seconds = player.OptionalRepairSeconds > 0 ? player.OptionalRepairSeconds : player.RepairSeconds;
        if (!(seconds > 0)) return;
        Put("time", seconds, FactKind.Seconds);
        if (race.Driving.Health.SecondsPerLap > 0) Put("pays_after", MathF.Ceiling(seconds / race.Driving.Health.SecondsPerLap), FactKind.Laps, 0, Trust.Estimated);
    }

    // ---- places ----

    /// <param name="subject">In Number how often it has gone wrong there today, when that is the news.</param>
    private void Spot(in CallSubject subject)
    {
        Sheet.Block("spot");
        if (subject.Place.Kind != PlaceKind.Unknown) At("where", subject.Place);
        else if (race.Incidents.Approaching is { } spot) At("where", spot.Fraction);
        if (subject.Event.Number > 0) Sheet.Add("times", subject.Event.Number, FactKind.Count);
    }

    /// <summary>Where a faster car goes by without costing anything.</summary>
    private void Cheap()
    {
        Sheet.Block("cheap");
        At("where", race.Prices.CheapestToBePassed());
    }

    // ---- what the driver has asked for himself ----

    private void Rule(OwnRule? rule)
    {
        Sheet.Block("rule");
        switch (rule?.Kind)
        {
            case OwnRuleKind.CalmUntilLap: Sheet.Word("kind", "calm").Add("until_lap", rule.Value, FactKind.LapNumber); break;
            case OwnRuleKind.CarefulFromPoints: Sheet.Word("kind", "careful").Add("from_points", rule.Value, FactKind.Points); break;
            case OwnRuleKind.LeaveRoomAtTurn: Sheet.Word("kind", "room").Where("where", race.Track.PlaceOf(rule.Value)); break;
            case OwnRuleKind.StopNoLaterThanLap: Sheet.Word("kind", "stop").Add("until_lap", rule.Value, FactKind.LapNumber); break;
        }
    }

    private void Order(Order? order, string block = "order")
    {
        Sheet.Block(block);
        if (order is null) return;
        Word("side", order.Side switch { Side.Ahead => "ahead", Side.Behind => "behind", Side.Leader => "leader", _ => null });
        switch (order.When)
        {
            case OrderWhen.EveryLaps:
                Sheet.Add("every", order.Value, FactKind.Laps);
                if (order.ForLaps is > 0 and < OrderBook.WholeRace) Sheet.Add("for", order.ForLaps, FactKind.Laps);
                break;
            case OrderWhen.OnLap: Sheet.Add("on_lap", order.Value, FactKind.LapNumber); break;
            case OrderWhen.InLaps: Sheet.Add("in", order.Value, FactKind.Laps); break;
            case OrderWhen.InMinutes: Sheet.Add("in", order.Value * 60, FactKind.Minutes); break;
            case OrderWhen.LapsLeft: Sheet.Add("left", order.Value, FactKind.Laps); break;
            case OrderWhen.MinutesLeft: Sheet.Add("left", order.Value * 60, FactKind.Minutes); break;
            case OrderWhen.GapUnder: Sheet.Add("under", order.Value, FactKind.Seconds, 1); break;
            case OrderWhen.GapOver: Sheet.Add("over", order.Value, FactKind.Seconds, 1); break;
            case OrderWhen.FuelUnder: Sheet.Add("fuel", order.Value, FactKind.Laps); break;
            case OrderWhen.AtTurn: Sheet.Where("where", race.Track.PlaceOf(order)); break;
            default: Sheet.Word("when", order.When switch { OrderWhen.RainStarts => "rain_starts", OrderWhen.RivalPits => "rival_pits", OrderWhen.LastLap => "last_lap", _ => "can_drink" }); break;
        }
    }

    // ---- before the race, and small things ----

    /// <summary>What the setup on the car is made for, when that is something else. Its name says so, and nobody hears that name; of a bought one not even this leaves the PC.</summary>
    private void WrongSetup()
    {
        Sheet.Block("setup");
        if (!MayTellSetup) Sheet.KeepHere();
        if (GridCheck.WrongSetup(race) is { Length: > 0 } what) Sheet.Word("for", what);
    }

    private void Cockpit()
    {
        Sheet.Block("cockpit");
        var control = race.Cockpit.Forgotten;
        if (!HasMe || !MayTellSetup) return;
        var name = control switch
        {
            InCarControl.TractionControl => "tc", InCarControl.Abs => "abs", InCarControl.BrakeBias => "bias", InCarControl.EngineMap => "map", InCarControl.FuelMixture => "mix", InCarControl.HybridMode => "hybrid", _ => null,
        };
        var usual = name is null ? Reading.Unknown : race.Cockpit.Usual(control, race.Tyres.Kind(race.Me));
        var set = name is null ? float.NaN : Frame.Player.Control(control);
        if (!usual.IsKnown || float.IsNaN(set)) return;
        Sheet.Word("control", name!).Setting("set", set.ToString("0.##")).Setting("usual", usual.Value.ToString("0.##"));
    }

    /// <summary>Values that come from a bought setup stay on this PC. As long as nobody has said where a setup is from, it counts as one.</summary>
    private bool MayTellSetup => rules.BoughtSetups || race.Info.Rules.FixedSetup
        || (race.Info.Setup is { } setup && rules.Shelf?.OriginOf(setup) is not (null or Core.Setup.SetupOrigin.Unknown or Core.Setup.SetupOrigin.Bought));

    private void PitRules()
    {
        Sheet.Block("rules");
        if (race.Info.PitTimes is { } times) Sheet.Word("pit", times.TyresBesideFuel ? "together" : "fuel_first");
        else if (Frame.Sim == Sim.IRacing && race.Info.Rules.SeriesTag is { Length: > 0 } tag) Sheet.Word("pit", EventRules.BothAtOnce(tag) ? "together" : "fuel_first");
        Put("pit_speed", race.Info.Track.PitSpeedLimit, FactKind.Speed);
    }

    private void FirstLaps()
    {
        var (trouble, races) = race.Incidents.FirstLaps;
        if (races > 0) Sheet.Block("habit").Add("trouble", trouble, FactKind.Count).Add("races", races, FactKind.Count);
    }

    private void LastRace()
    {
        Sheet.Block("last_race");
        var against = race.Delta.AgainstLastRace;
        if (against.IsKnown) Put(against.Value > 0 ? "ahead" : "behind", MathF.Abs(against.Value), FactKind.Seconds, 0, against.Trust, against.AgeSeconds);
    }

    /// <summary>What to set for the next stop: the strategist's stop, without one what it takes to the finish.</summary>
    private void PitOrder(string call)
    {
        Sheet.Block("pit");
        var stop = race.Strategy.Plan?.Stops is [var next, ..] ? next : new PlannedStop(0, race.Fuel.ToAdd, race.Energy.ToAdd, TyreMark.Unknown) { FuelAfter = race.Fuel.ToSet, EnergyAfter = race.Energy.ToSet };
        ToSet(stop);
        // The ratio stays as he has set it once. He hears of it when the fuel ends clearly before the energy, or when he carries litres that he never burns.
        const float laps = 0.5f, litres = 5;
        if (race.Fuel.Level - (race.Energy.Level * race.FuelRatio) is var spare && (spare > litres || spare < -laps * race.Fuel.PerLap)) Ratio();
        if (race.Strategy.Plan?.Stops.Count > 0) Sheet.Word("tyres", TyresOf(stop));
        if (call is "pit.short" or "pit.short-tell") Sheet.Word("enough", "no");
        if ((Frame.Player.PitRequest & PitService.AutoFuel) != 0) Sheet.Word("auto", "on");
    }

    /// <summary>The letter of the plan we follow. Its laps have moved since the race began, its idea has not.</summary>
    public void Letter()
    {
        Sheet.Block("plan");
        if (HasRace && race.Strategy.Plan is { } plan && StrategyDesk.LetterOf(plan, race.Strategy.Letters, race.Pits[race.Me].Count) is not '\0' and var letter) Sheet.Word("letter", char.ToLowerInvariant(letter).ToString());
    }
}
