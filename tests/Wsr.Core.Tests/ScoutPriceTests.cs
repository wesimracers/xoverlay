using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class ScoutPriceTests
{
    private const int Gtp = 1, Gt3 = 3, Slow = 4, Places = TrafficPrices.Places;
    /// <summary>A class so slow that the prototypes meet it on every other lap: many passes in a short race.</summary>
    private static readonly DemoClass Slower = DemoScript.Gt3 with { Name = "SLOW", CarPath = "demoslow", Id = Slow, TopSpeed = 58, Grip = 11, Power = 210 };
    /// <summary>Four dear places, everywhere else nothing.</summary>
    private static readonly float[] Cost = [.. Enumerable.Range(0, Places).Select(place => place switch { 2 => 0.5f, 7 => 0.3f, 12 => 0.6f, 16 => 0.4f, _ => 0f })];
    private static readonly DemoScript Race = DemoScript.Dry with { Field = [(DemoScript.Gtp, 14), (DemoScript.Gt3, 14)], Player = 20, PassCost = Cost, Seed = 3 };
    private static readonly DemoScript Short = Race with { Field = [(DemoScript.Gtp, 12), (Slower, 12)], Player = 15 };

    private static (RaceState Race, RaceSimulator Truth) Play(DemoScript script, double until, double step = 0.5, IKnowledge? knowledge = null, Func<RaceInfo, RaceInfo>? facts = null,
        Action<RaceState, RaceSimulator, Frame>? each = null, Action<Frame>? spoil = null)
    {
        var race = new RaceState(knowledge ?? NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var info = simulator.Info with { GameBuild = "2026.12.16.02" };
        if (facts is not null) info = facts(info);
        simulator.RunUntil(until, step, new Frame(), frame =>
        {
            spoil?.Invoke(frame);
            race.Update(frame, info);
            each?.Invoke(race, simulator, frame);
        });
        return (race, simulator);
    }

    private static float At(RaceState race, int mine, int other, int place) => race.Prices.Price(mine, other, (place + 0.5f) / Places).Value;

    /// <summary>Forty minutes, for all tests that only look at the result.</summary>
    private static readonly Lazy<(RaceState Race, RaceSimulator Truth, ScoutTests.Shelf Shelf)> FortyMinutes = new(() =>
    {
        var shelf = new ScoutTests.Shelf();
        var (race, truth) = Play(Race, 2460, knowledge: shelf);
        race.Keep();
        race.Keep();        // the game closed, then the app: nothing counts twice
        return (race, truth, shelf);
    });

    [Fact]
    public void Planted_prices_are_found_within_a_tenth_after_forty_minutes()
    {
        var (race, truth, _) = FortyMinutes.Value;
        Assert.InRange(race.Prices.Known, truth.Passes.Count - 15, truth.Passes.Count);
        for (var place = 0; place < Places; place++)
        {
            Assert.Equal(Trust.Estimated, race.Prices.Price(Gt3, Gtp, (place + 0.5f) / Places).Trust);
            Assert.InRange(At(race, Gt3, Gtp, place), Cost[place] - 0.1f, Cost[place] + 0.1f);
            Assert.InRange(At(race, Gtp, Gt3, place), (Cost[place] * RaceSimulator.PassingShare) - 0.1f, (Cost[place] * RaceSimulator.PassingShare) + 0.1f);
        }
    }

    private static readonly Lazy<RaceState> TenReadingsPerSecond = new(() => Play(Short, 1000, 0.1).Race);

    /// <summary>LMU and rFactor 2 measure cars five times per second, our old recordings have two readings per second.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate, 0.2)]
    [InlineData(Sim.RFactor2, 0.2)]
    [InlineData(Sim.IRacing, 0.5)]
    public void The_same_race_gives_the_same_prices_at_any_rate(Sim sim, double step)
    {
        var race = Play(Short with { Sim = sim }, 1000, step).Race;
        for (var place = 0; place < Places; place++)
        {
            Assert.Equal(At(TenReadingsPerSecond.Value, Slow, Gtp, place), At(race, Slow, Gtp, place), 0.03f);
            Assert.Equal(At(TenReadingsPerSecond.Value, Gtp, Slow, place), At(race, Gtp, Slow, place), 0.03f);
        }
    }

    /// <summary>
    /// In LMU and rFactor 2 we see the own car as it is now, and the others as they were up to 0.2 s ago. Here the two change
    /// places every five seconds and are never more than 0.15 s apart: no pass is missed, and none is seen that was not there.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void An_own_car_that_is_measured_more_often_than_the_other_one_meets_it_as_often_as_it_really_does(int own)
    {
        var script = Race with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 1)], Player = own, Sim = Sim.LeMansUltimate };
        var (at, laps) = (double.NegativeInfinity, 0.0);
        var (race, _) = Play(script, 161, 0.06, spoil: frame =>
        {
            // One lap in 100 s, one part in 2.5 s, and every change of places in the middle of a part.
            var now = frame.SessionTime;
            if (now - at > 0.17) (at, laps) = (now, (now + (0.15 * Math.Sin((now - 3.75) * Math.Tau / 10))) / 100);
            Put(own, now, now / 100);
            Put(1 - own, at, laps);

            void Put(int car, double seenAt, double driven) =>
                frame.Cars[car] = frame.Cars[car] with { SeenAt = seenAt, LapFraction = (float)(driven % 1), LapsCompleted = (int)driven, Spot = TrackSpot.OnTrack, OnPitRoad = false };
        });
        Assert.Equal(10, race.Prices.Known);
    }

    /// <summary>The lap book takes the cost of a lap when the car crosses the line.</summary>
    [Fact]
    public void What_the_laps_in_the_lap_book_have_lost_adds_up_to_the_truth()
    {
        var (race, truth, _) = FortyMinutes.Value;
        var real = truth.Passes.GroupBy(pass => pass.Slower).ToDictionary(car => car.Key, car => car.Sum(pass => pass.CostSlower));
        var told = Enumerable.Range(0, 28).Select(car => race.Laps[car].All.ToArray().Sum(lap => lap.TrafficCost)).ToArray();
        for (var car = 14; car < 28; car++) Assert.InRange(told[car], (real[car] * 0.75) - 0.5, (real[car] * 1.25) + 0.7);
        Assert.InRange(told.Skip(14).Sum(), real.Values.Sum() * 0.85, real.Values.Sum() * 1.15);
        // Nobody has met anybody on the first lap.
        Assert.All(Enumerable.Range(0, 28), car => Assert.Equal(0, race.Laps[car].All[0].TrafficCost));
    }

    /// <summary>
    /// A GT3 drives laps of exactly 100 s. A prototype, twice as quick, goes by at 96% of every lap, and from the fifth lap on
    /// that costs 0.3 s in each of the last two parts of the lap and in the first one of the next.
    /// </summary>
    [Fact]
    public void A_pass_at_the_line_is_shared_by_two_laps_and_nothing_is_lost_in_between()
    {
        var script = Race with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 1)], Player = 1 };
        var (driven, before) = (0.6, 0.0);
        var race = Play(script, 860, 0.1, spoil: frame =>
        {
            var hindered = driven > 4.9 && (driven + 0.05) % 1 < 0.075;
            driven += (frame.SessionTime - before) / 100 * (hindered ? 2.5 / 2.8 : 1);
            before = frame.SessionTime;
            Put(0, (2 * driven) - 0.96);
            Put(1, driven);

            void Put(int car, double laps) =>
                frame.Cars[car] = frame.Cars[car] with { LapFraction = (float)(laps % 1), LapsCompleted = (int)laps, LastLap = float.NaN, Spot = TrackSpot.OnTrack, OnPitRoad = false };
        }).Race;
        var cost = race.Laps[1].All.ToArray().ToDictionary(lap => lap.Number, lap => lap.TrafficCost);
        Assert.Equal(0.3f, cost[5], 0.05f);         // the last part is timed at the line itself, too late for the lap that ends there
        Assert.Equal(0.9f, cost[6], 0.05f);
        Assert.Equal(0.9f, cost[7], 0.05f);
    }

    /// <summary>The slow class needs seven minutes for three laps: before that nobody knows its usual times, and the first of them are passed after four.</summary>
    [Fact]
    public void Where_nobody_can_measure_a_pass_it_costs_the_usual_price()
    {
        var (race, truth) = Play(Short, 390);
        // A pass counts when both are through that part of the lap, some seconds later.
        int Met(int car, double until) => truth.Passes.Count(pass => pass.Slower == car && pass.At > truth.LineCrossings(car)[^1] && pass.At < until);
        Assert.True(Enumerable.Range(12, 12).Sum(car => Met(car, 385)) > 5);
        for (var car = 12; car < 24; car++) Assert.InRange(race.Prices.OnThisLap(car), (Met(car, 385) * 0.2f) - 0.001f, (Met(car, 390) * 0.2f) + 0.001f);
    }

    [Fact]
    public void A_car_that_crosses_the_line_out_of_sight_begins_a_new_lap()
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(Short with { PassCost = [0.5f] }), new Frame());
        var (car, before) = (-1, 0f);
        while (car < 0 || simulator.Distance(car) % 1 is > 0.9 or < 0.06)
        {
            simulator.Step(0.5, frame);
            for (var i = 12; i < 24 && car < 0; i++)
                if (simulator.Time > 400 && simulator.Distance(i) % 1 is > 0.9 and < 0.92 && race.Prices.OnThisLap(i) > 0.3f) (car, before) = (i, race.Prices.OnThisLap(i));
            // Gone from here until it is well over the line.
            if (car >= 0 && simulator.Distance(car) % 1 is > 0.9 or < 0.02) frame.Cars[car] = CarSample.Unknown;
            race.Update(frame, simulator.Info);
        }
        Assert.InRange(race.Prices.OnThisLap(car), 0, before - 0.25f);
    }

    [Fact]
    public void Wet_and_dry_prices_are_two_lists()
    {
        var shelf = new ScoutTests.Shelf();
        var dry = Short with { PassCost = [0.6f] };
        Play(dry, 1300, knowledge: shelf).Race.Keep();
        float Mean(RaceState race) => Enumerable.Range(0, Places).Select(place => At(race, Slow, Gtp, place)).Where(price => !float.IsNaN(price)).Average();
        // In the rain a pass costs nothing here. As long as nobody knows that, the dry price is better than none.
        var wet = dry with { PassCost = [0f], Weather = [new(0, 5, 0.3f)], Seed = 8 };
        Assert.InRange(Mean(Play(wet, 70, knowledge: shelf).Race), 0.35f, 0.65f);
        var race = Play(wet, 1300, knowledge: shelf).Race;
        Assert.InRange(Mean(race), -0.05f, 0.15f);
        race.Keep();
        Assert.InRange(Mean(Play(dry, 70, knowledge: shelf).Race), 0.35f, 0.65f);
    }

    [Fact]
    public void Cars_of_the_own_class_are_no_traffic()
    {
        // Two car models, each with its own reference lap, and the first five fall back through the field.
        Plant[] slower = [.. Enumerable.Range(0, 5).Select(car => new Plant(PlantKind.SlowPlace, 150, 9999, car, 0, 1, 0.1f))];
        var (race, truth) = Play(Race with { Field = [(DemoScript.Gt3, 21)], Plants = slower }, 500,
            facts: info => info with { Drivers = [.. info.Drivers.Select(driver => driver is null ? null : driver with { ReferenceLap = driver.ReferenceLap + (driver.CarIndex % 2) })] });
        Assert.True(truth.Distance(0) < truth.Distance(20));
        Assert.Equal(0, race.Prices.Known);
        Assert.All(Enumerable.Range(0, 21), car => Assert.Equal(0, race.Prices.OnThisLap(car)));
    }

    [Fact]
    public void The_cheapest_place_is_a_whole_cheap_stretch_and_not_one_lucky_place()
    {
        // Everywhere dear but between 40% and 55% of the lap, and at one lonely place.
        var (race, _) = Play(Short with { PassCost = [.. Enumerable.Range(0, Places).Select(place => place is 8 or 9 or 10 or 17 ? 0f : 0.45f)] }, 1200);
        Assert.Equal(9.5f / Places, race.Prices.Cheapest(Slow, Gtp), 0.001f);
        Assert.True(float.IsNaN(race.Prices.Cheapest(Slow, Gt3)));
    }

    [Fact]
    public void With_fewer_than_ten_passes_there_is_no_price()
    {
        var (race, truth) = Play(Short with { Field = [(DemoScript.Gtp, 1), (Slower, 2)], Player = 0 }, 1200);
        Assert.InRange(race.Prices.Known, 5, 9);
        Assert.Equal(truth.Passes.Count, race.Prices.Known);
        for (var place = 0; place < Places; place++) Assert.False(race.Prices.Price(Slow, Gtp, (place + 0.5f) / Places).IsKnown);
        Assert.False(race.Prices.Price(Slow, Gtp, float.NaN).IsKnown);
        Assert.True(float.IsNaN(race.Prices.Cheapest(Slow, Gtp)));
    }

    [Fact]
    public void Rain_is_not_traffic()
    {
        // Within a minute the whole track becomes 17% slower. Without a look at the field a lap would seem to lose five seconds and more.
        var free = Short with { PassCost = [0f], Weather = [new(0, 1, 0), new(700, 2, 0.1f), new(730, 3, 0.2f), new(760, 4, 0.3f)], Plants = [new(PlantKind.ChangesTyres, 0, 9999, -1)] };
        var worst = 0f;
        Play(free, 1000, each: (race, _, frame) =>
        {
            for (var car = 0; car < 24 && frame.SessionTime > 700; car++) worst = Math.Max(worst, race.Prices.OnThisLap(car));
        });
        Assert.InRange(worst, 0, 1.5f);
    }

    /// <summary>In practice many cars are passed while they cool their tyres down: here on every fourth lap.</summary>
    [Fact]
    public void Laps_that_are_slow_anyway_do_not_raise_the_price()
    {
        Plant[] cooling = [.. Enumerable.Range(0, 48).Select(n => new Plant(PlantKind.SlowPlace, 450 + (n * 15), 560 + (n * 15), n % 24, 0, 1, 0.2f))];
        var race = Play(Short with { PassCost = [0f], Plants = cooling }, 1600).Race;
        var prices = Enumerable.Range(0, Places).Select(place => At(race, Slow, Gtp, place)).Where(price => !float.IsNaN(price)).ToList();
        Assert.True(prices.Count >= 5, $"only {prices.Count} places known");
        Assert.InRange(prices.Average(), -0.05f, 0.05f);        // half a second when such laps count
    }

    /// <summary>Twelve prototypes go by one after the other. For a while the car is slow everywhere, but not for another reason.</summary>
    [Fact]
    public void The_passes_of_a_whole_pack_are_measured_too()
    {
        var race = Play(Short with { PassCost = [0.6f] }, 1000).Race;
        Assert.True(Enumerable.Range(0, Places).Count(place => At(race, Slow, Gtp, place) > 0.25f) >= 5);
    }

    [Fact]
    public void Cars_in_the_pits_and_cars_that_stand_are_no_traffic()
    {
        var (race, _) = Play(Short with { PassCost = [] }, 500, spoil: frame =>
        {
            for (var car = 12; car < 24; car++)
                frame.Cars[car] = car % 2 == 0 ? frame.Cars[car] with { Spot = TrackSpot.PitLane, OnPitRoad = true } : frame.Cars[car] with { LapFraction = car / 30f, Speed = 0 };
        });
        Assert.Equal(0, race.Prices.Known);
    }

    [Fact]
    public void Prices_are_known_on_the_first_lap_of_the_next_race_here_until_the_game_changes()
    {
        var (first, _, shelf) = FortyMinutes.Value;
        RaceState Next(string build = "2026.12.16.02", string track = "demo-park", DemoScript? script = null, double until = 70) =>
            Play(script ?? Race with { Seed = 9 }, until, knowledge: shelf, facts: info => info with { GameBuild = build, Track = info.Track with { Key = track } }).Race;
        var second = Next();
        Assert.Equal(first.Prices.Known, second.Prices.Known);
        for (var place = 0; place < Places; place++) Assert.Equal(At(first, Gt3, Gtp, place), At(second, Gt3, Gtp, place), 0.002f);
        Assert.InRange(second.Prices.Price(Gt3, Gtp, second.Prices.Cheapest(Gt3, Gtp)).Value, -0.05f, 0.05f);
        Assert.Equal(0, Next(track: "elsewhere").Prices.Known);
        Assert.Equal(0, Next(build: "2027.03.09.01").Prices.Known);
        // A race without prototypes learns its own prices and leaves theirs alone.
        var others = Next(script: Race with { Field = [(DemoScript.Lmp2, 4), (Slower, 8)], Player = 0 }, until: 500);
        Assert.True(others.Prices.Known > first.Prices.Known);
        others.Keep();
        Assert.Equal(others.Prices.Known, Next().Prices.Known);
        Assert.Equal(At(first, Gt3, Gtp, 12), At(Next(), Gt3, Gtp, 12), 0.002f);
    }

    [Fact]
    public void Somebody_who_comes_in_the_place_of_another_starts_without_a_loss()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Short with { PassCost = [0.5f] });
        var (frame, car) = (new Frame(), -1);
        while (car < 0)
        {
            simulator.Step(0.5, frame);
            race.Update(frame, simulator.Info);
            for (var i = 12; i < 24; i++)
                if (race.Prices.OnThisLap(i) > 0.3f) car = i;
        }
        var drivers = simulator.Info.Drivers.ToArray();
        drivers[car] = drivers[car]! with { EntryId = 999 };
        race.Update(frame, simulator.Info with { Version = 2, Drivers = drivers });
        Assert.Equal(0, race.Prices.OnThisLap(car));
    }
}
